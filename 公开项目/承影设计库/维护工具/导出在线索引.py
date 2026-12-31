"""从只读快照生成 Pages 的首屏、检索分片和详情。只导出列明的元数据字段。"""
from __future__ import annotations

from collections import Counter, defaultdict
from contextlib import closing
from datetime import datetime, timezone
import json
from pathlib import Path
import re
import sqlite3

OPEN = '宽松开源'
SECTIONS = ('组件', '应用', '创意')
ORDER = {'交互': 0, '播放': 0, '静态': 1, '源码': 2}
BATCH = 900


def load(path):
    return json.loads(path.read_text('utf-8-sig'))


def write(path, data):
    path.parent.mkdir(parents=True, exist_ok=True)
    payload = json.dumps(data, ensure_ascii=False, allow_nan=False, separators=(',', ':'))
    path.write_bytes(payload.replace('<', r'\u003c').encode('utf8'))


def counted(values):
    return [dict(name=name, count=count)
            for name, count in sorted(Counter(values).items(), key=lambda p: (-p[1], p[0]))]


def licenses(root, sources):
    result = {}
    keys = ('name', 'group', 'path', 'attribution', 'commercial', 'redistribution', 'notes')
    for name, meta in sources.items():
        commit = meta['commit']
        if not re.fullmatch(r'[\w.-]+/[\w.-]+', name) or '..' in name or not re.fullmatch('[a-f0-9]{40}', commit):
            raise ValueError('非法来源或版本号')
        law = {k: meta['license'].get(k, '') for k in keys}
        if law['group'] == OPEN and law['path']:
            folder = (root / '原始仓库' / name.replace('/', '__') / '版本' / commit).resolve()
            original = (folder / law['path']).resolve()
            if not original.is_relative_to(folder) or original.stat().st_size > 256 * 1024:
                raise ValueError('许可文件路径或大小异常 ' + name)
            law['text'] = original.read_text('utf-8-sig')
        result[name] = law
    return result


def implementations(db, sources, previews, covers, poster_only):
    choices = defaultdict(list)
    keywords = defaultdict(set)
    keys = ('id', 'label', 'repo', 'commit', 'entry', 'group', 'files',
            'dependencies', 'hash', 'evidence', 'rule')
    for asset, data in db.execute('SELECT asset,data FROM variants ORDER BY asset, id'):
        row = json.loads(data)
        impl = {k: row[k] for k in keys}
        vid = impl['id']
        if not re.fullmatch('[a-f0-9]{24}', vid) or sources[impl['repo']]['commit'] != impl['commit']:
            raise ValueError('变体或来源版本不一致')
        preview = previews.get(vid, '源码')
        if vid in poster_only:
            reason = '在线版提供静态预览，可打开上游实现查看完整效果。'
        elif preview != '源码':
            reason = ''
        elif impl['group'] != OPEN:
            reason = '此来源保留原仓库入口，请在 GitHub 查看原文和许可。'
        else:
            reason = '当前版本暂未提供在线预览，可查看源码或前往原仓库。'
        impl.update(preview=preview, reason=reason, cover=vid in covers, posterOnly=vid in poster_only)
        choices[asset].append(impl)
        keywords[asset].update([row['key'], impl['label']])
    return choices, keywords


def export(root: Path, out: Path, previews: dict[str, str], covers: set[str],
           poster_only: set[str]) -> dict:
    """预览权限与资源由上游构建步骤确定，未包含的变体不输出可视预览地址。"""
    if not poster_only <= covers <= previews.keys() or any(previews[v] != '静态' for v in poster_only):
        raise ValueError('封面或静态预览缺少对应资源')
    if set(previews.values()) - {'播放', '交互', '静态'}:
        raise ValueError('未知的预览方式')
    idx = root / '素材索引'
    snapshot = (idx / '当前.txt').read_text('utf-8-sig').strip()
    if not re.fullmatch('[0-9a-f]{24}', snapshot):
        raise ValueError('无效快照')
    sections = load(idx / '浏览分类.json')
    file = idx / '快照' / (snapshot + '.sqlite3')
    with closing(sqlite3.connect(file.resolve().as_uri() + '?mode=ro&immutable=1', uri=True)) as db:
        sources = {name: json.loads(meta) for name, meta in db.execute('SELECT repo,meta FROM sources')}
        if set(sources) != set(load(root / '维护工具/取源清单.json')):
            raise ValueError('来源不完整')
        choices, keywords = implementations(db, sources, previews, covers, poster_only)
        cards = [json.loads(row[0]) for row in db.execute('SELECT card FROM items ORDER BY rank,id')]
        similar = defaultdict(list)
        for aid, other, title, reason in db.execute(
                'SELECT a,b,i.title,s.reason FROM similar s JOIN items i ON s.b=i.id ORDER BY a,s.reason,b'):
            if len(similar[aid]) < 24:
                similar[aid].append(dict(id=other, title=title, reason=reason))
    if not cards or set(previews) - {v['id'] for group in choices.values() for v in group}:
        raise ValueError('预览与素材快照不一致')

    # 兼顾已审核的交互预览和本地精选顺序。仅源码条目排在当前分区的可视项之后。
    for card in cards:
        aid = card['id']
        if not re.fullmatch('[0-9a-f]{24}', aid) or not choices[aid]:
            raise ValueError('非法素材编号或缺少变体')
        choices[aid].sort(key=lambda v: (ORDER[v['preview']], v['id'] != card['variant'],
                                         v['repo'], v['entry']))
    cards.sort(key=lambda c: choices[c['id']][0]['preview'] == '源码')
    folder = out / '索引'
    entries, details = [], defaultdict(dict)
    by_section = {key: [] for key in SECTIONS}
    by_repo, by_policy = Counter(), Counter()
    for row in cards:
        aid = row['id']
        section = sections.get(aid, '组件')
        variants = choices[aid]
        var = variants[0]
        card = {k: row[k] for k in ('id', 'title', 'description', 'category', 'tags')}
        card.update({k: var[k] for k in ('repo', 'group', 'entry', 'preview', 'cover', 'posterOnly')})
        card.update(variant=var['id'], variants=len(variants))
        by_section[section].append(card)
        by_repo.update({v['repo'] for v in variants})
        by_policy.update({v['group'] for v in variants})
        # 只保存每种来源与预览方式的首选变体。详情页按 ID 前缀单独读取所有实现。
        options = {}
        for v in variants:
            key = (v['repo'], v['group'], v['preview'])
            if key not in options:
                options[key] = {k: v[k] for k in ('repo', 'group', 'entry', 'preview', 'cover', 'posterOnly')}
                options[key]['variant'] = v['id']
        entries.append([card, section, ' '.join(sorted(keywords[aid])), list(options.values())[1:]])
        details[aid[:2]][aid] = dict(**card, implementations=variants, similar=similar[aid])
    updated = datetime.now(timezone.utc).isoformat(timespec='seconds')
    stats = dict(total=len(entries), variants=sum(map(len, choices.values())),
                 updated=updated, snapshot=snapshot,
                 previewable=sum(c['preview'] != '源码' for c, *_ in entries),
                 sections=[dict(name=k, count=len(v)) for k, v in by_section.items()],
                 categories=counted(c['category'] for c in cards),
                 tags=counted(tag for c in cards for tag in c['tags'])[:150],
                 previews=counted(c['preview'] for c, *_ in entries),
                 repos=counted(by_repo), groups=counted(by_policy))
    if set(by_repo) != set(sources):
        raise ValueError('部分来源未收录任何素材')

    for prefix, batch in details.items():
        write(folder / '详情' / f'{prefix}.json', batch)
    parts = 0
    for start in range(0, len(entries), BATCH):
        write(folder / f'列表{parts}.json', entries[start:start + BATCH])
        parts += 1
    write(folder / '许可.json', licenses(root, sources))
    write(folder / '更新.json', {
        'snapshot': snapshot, 'updated': updated,
        'repos': [dict(name=name, count=by_repo[name], commit=meta['commit']) for name, meta in sources.items()]
    })
    # 首屏和侧栏计数不需要下载整库。直接从前端入口中提取推荐 ID，避免维护第二份清单。
    entry = Path(__file__).resolve().parents[1] / '前端界面/源码/入口.tsx'
    featured = set(re.findall(r"""['"]([0-9a-f]{24})['"]""", entry.read_text('utf8')))
    featured.update(load(idx / '推荐顺序.json'))
    facets = {}
    for section, rows in by_section.items():
        totals = {}
        for row in rows:
            for key in ('category', 'preview'):
                bucket = totals.setdefault(key + ':' + row[key], dict(total=0, items=[row], page=1))
                bucket['total'] += 1
        facets[section] = totals
    write(folder / '首页.json', dict(
        stats=stats, parts=parts, facets=facets,
        featured=[c for c, *_ in entries if c['id'] in featured],
        sections={k: items[:24] for k, items in by_section.items()}
    ))
    return stats
