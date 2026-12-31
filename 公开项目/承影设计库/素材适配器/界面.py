"""六个界面源的只读适配器。仅解析数据，不导入、编译或执行仓库中的代码。"""
from __future__ import annotations

from html import unescape
import json
from pathlib import Path, PurePosixPath
import posixpath
import re


# 保留上游名与关键词，用中文标签补足中英文检索。
_WORDS = """
按钮 button buttons ctas
卡片 card cards
输入框 input inputs textarea otp
开关 switch switches toggle toggles
复选框 checkbox checkboxes
单选框 radio
表单 form forms field fieldset
背景 background wallpaper pattern patterns
粒子 particle particles
加载 loader loaders loading spinner skeleton
进度 progress meter
仪表盘 dashboard analytics
图表 chart charts bar radar pie
日历 calendar
日期 date
时间 time clock timeline timelines
头像 avatar avatars
表格 table tables
标签页 tabs tab
标签 badge badges label tag tags
列表 list lists item
折叠面板 accordion accordions collapsible
提示 tooltip tooltips hint
通知 toast toasts notification notifications alert alerts
弹窗 dialog modal modals popover
菜单 menu dropdown
选择器 select selects combobox autocomplete picker
搜索 search command
滑块 slider sliders range
分页 pagination
导航 navigation breadcrumb breadcrumbs
侧边栏 sidebar drawer sheet
分隔线 separator divider dividers
轮播 carousel
布局 layout layouts grids shell shells
页头 header headers
页脚 footer footers
登录 login auth signin
注册 signup
上传 uploader uploaders upload
图像 image media photo
文字 text typewriter typography headline
聊天 chat composer conversation
动效 animated animation motion transition
悬停 hover
渐变 gradient
发光 glow glowing neon
玻璃 glass glassmorphism
暗色 dark
亮色 light
步骤 step steps
统计 stat stats
筛选 filter filters
空状态 empty
代码 code
定价 pricing
电商 product carts checkout shop storefront
营销 marketing banners announcements
团队 team members
账号 account profile
设置 settings
评价 testimonials rating
常见问题 faq faqs
文章 blog article
模板 templates
作品集 portfolio
预约 booking
人工智能 ai
"""
_CN = {word: row.split()[0] for row in _WORDS.strip().splitlines() for word in row.split()[1:]}
_IMPORT = re.compile(r"""(?:\bfrom\s*|\bimport\s*(?:\(\s*)?)["']([@./\w-]+)["']""")
_SIMPLIFY = {'ai': 'AI', 'ui': 'UI', 'api': 'API', 'rtl': 'RTL', 'otp': 'OTP', 'css': 'CSS'}
_LAYOUT = {'app-shells', 'auth-pages', 'form-layouts', 'sections', 'feature-grids', 'page-headers'}


def _unique(xs):
    return list(dict.fromkeys(x.strip() for x in xs if isinstance(x, str) and x.strip()))


def _tags(name, *extra):
    names = re.split(r'[\s/_,.-]+', name.lower())
    for tag in extra:
        names.extend(re.split(r'[\s/_,.-]+', tag.lower()))
    return _unique([*(_CN.get(n) for n in names), *extra])[:18]


def _title(name):
    return ' '.join(_SIMPLIFY.get(w, w.capitalize()) for w in re.split(r'[-_/]+', name))


def _read(path):
    return path.read_text(encoding='utf-8-sig')


def _manifest(root, path):
    return json.loads(_read(root / path))


def _safe(path):
    # 上游清单不具有文件访问授权。仅允许 Git 版本根内的普通相对路径。
    if not path or re.search(r'[\x00-\x1f\\:]', path) or path.startswith('/') or '..' in path.split('/'):
        raise ValueError(f'越界或无效路径 {path!r}')
    return path


def _record(key, label, title, description, category, tags, entry, files=(), deps=(), **extra):
    return dict(key=key, label=label, title=title, description=description, category=category,
                tags=_unique(tags), entry=_safe(entry), files=_unique([entry, *files]),
                dependencies=_unique(deps), **extra)


def _galaxy(root):
    hint = {'Toggle-switches': '开关', 'Radio-buttons': '单选框', 'Patterns': '背景',
            'loaders': '加载动画', 'Inputs': '输入框', 'Cards': '卡片', 'Buttons': '按钮',
            'Checkboxes': '复选框', 'Forms': '表单', 'Tooltips': '提示', 'Notifications': '通知'}
    for path in sorted(root.glob('*/*.html')):
        group = path.parent.name
        entry = path.relative_to(root).as_posix()
        raw = _read(path)
        meta = re.search(r'From Uiverse\.io by (.*?)\s+- Tags:\s*(.*?)(?:\*/|-->)', raw, re.S)
        user, _, slug = path.stem.rpartition('_')
        if meta:
            user = meta[1].strip()
        kinds = [x.strip().lower() for x in meta[2].split(',') if len(x.strip()) <= 45] if meta else []
        css = '\n'.join(re.findall(r'<style\b[^>]*>(.*?)</style\s*>', raw, re.I | re.S))
        html = re.sub(r'<style\b[^>]*>.*?</style\s*>', '', raw, flags=re.I | re.S).strip()
        tw = not bool(css)
        kind = hint.get(group, group)
        label = 'Tailwind CSS' if tw else 'HTML + CSS'
        cat = {'Patterns': '视觉特效', 'loaders': '交互动效'}.get(group, 'UI组件')
        tags = _tags(group, kind, group, *kinds, 'Tailwind' if tw else 'CSS')
        title = f'{kind} · {_title(slug)}'
        desc = f'Uiverse 历史快照 · {user} · {", ".join(kinds)}'
        # 作者与 slug 来自文件名和嵌入归属注释，避免按样式名称合并不同作者的作品。
        yield _record(path.stem, label, title, desc, cat, tags, entry,
                      deps=['tailwindcss'] if tw else [], html=html, css=css, tailwind=tw)


def _hyper(root):
    docs = {}
    for path in sorted((root / 'src/content/collection').glob('*/*.mdx')):
        header = _read(path).split('---', 2)[1]
        group = path.relative_to(root / 'src/content/collection').with_suffix('').as_posix()
        heading = re.search(r'^title: (.+)$', header, re.M)
        # 只抽取已知的 frontmatter 文本标量，不执行 MDX 或 YAML 标签。
        components = header.partition('components:')[2]
        rows = re.split(r'(?m)^  - ', components)[1:]
        docs[group] = (heading[1] if heading else _title(path.stem), rows)
    for path in sorted((root / 'public/examples').glob('*/*/*.html')):
        section, family, _ = path.relative_to(root / 'public/examples').parts
        slug = f'{section}/{family}'
        number = path.stem.removesuffix('-dark')
        if not number.isdigit():
            continue
        dark = path.stem.endswith('-dark')
        heading, rows = docs.get(slug, (_title(family), []))
        row = rows[int(number)-1] if 0 < int(number) <= len(rows) else ''
        # MDX 同时包含 YAML 块与单行 flow mapping，字段内逗号不能作为分隔符。
        title = re.search(r'\btitle:\s*([^\n]+?)(?=,\s*description:|\n|$)', row)
        description = re.search(r'\bdescription:\s*([^\n]+?)(?=,\s*dark:|\n|$)', row)
        raw = _read(path)
        subtitle = title[1].strip().rstrip(',').strip('\'"') if title else number
        desc = description[1].strip().rstrip(',').strip('\'"') if description else subtitle
        tags = _tags(family, section, family, 'Tailwind')
        label = '深色' if dark else '浅色'
        cat = '页面布局' if section == 'templates' or family in _LAYOUT else (
            '交互动效' if family == 'loaders' else 'UI组件')
        deps = ['tailwindcss@4.3.5', '@tailwindcss/forms@0.5.11', '@tailwindcss/typography@0.5.20']
        if 'chart.js@' in raw:
            deps.append('chart.js@4.5.1')
        body = re.search(r'<body([^>]*)>(.*?)</body>', raw, re.I | re.S)
        top = re.search(r'<html[^>]*\bclass="([^"]*)"', raw)
        data = {}
        if body and top:
            # 浅色文件只含基础 class。深色文件在同一外层 .dark 下启用变体。
            data['html'] = f'<div class="{top[1]}"><div{body[1]}>{body[2]}</div></div>'
            data['tailwind'] = True
        yield _record(f'{slug}/{number}', label, f'{heading} · {unescape(subtitle)}',
                      unescape(desc), cat, tags, path.relative_to(root).as_posix(), deps=deps, **data)


def _dawn(root):
    m = _manifest(root, 'registry/index.json')
    collection = {x['number']: x for x in m['collections']}
    for item in m['components']:
        name = item['id']
        file = _safe(item['source'].removeprefix('/'))
        if not (root / file).is_file():
            continue  # 采集器记录被排除的嵌入媒体，不能展示空入口。
        group = collection[item['collection']]
        note = item.get('how') or []
        desc = ' '.join(_unique([item['description']['zh'], note[-1] if note else '',
                                 item['description']['en']]))
        keywords = item.get('keywords', '')
        # 新合集把中英整段描述和操作说明拼进 keywords，避免把句子当作可点击分类。
        for phrase in (name, item['en'], item['zh'], *item['description'].values(), *note):
            keywords = keywords.lower().replace(phrase.lower(), ' ')
        tokens = [x for x in re.split(r'[,，;\s。！？]+', keywords) if 1 < len(x) <= 20]
        tags = _tags(name, item['typeName'], item['type'], group['zh'], group['en'],
                     '自动播放' if item['interaction'] == 'auto' else '交互', *tokens)
        yield _record(name, '原生 JS', f'{item["zh"]} · {item["en"]}', desc,
                      '交互动效', tags, file)
    for item in m['examples']:
        path = _safe(item['source'].removeprefix('/'))
        files = []
        if path.endswith('/'):
            files = sorted(p.relative_to(root).as_posix() for p in (root/path).rglob('*')
                           if p.suffix in {'.html', '.js', '.css', '.mjs'})
            path += 'index.html'
        if not (root / path).is_file():
            continue
        tags = _tags(item['id'], item['kind'], '网页', '应用' if item['kind']=='apps' else '创意网站')
        yield _record('web/' + item['id'], '网页示例', ' · '.join(_unique([item["zh"], item["en"]])),
                      'DawnUI 网页作品 · ' + item['kind'], '页面布局', tags, path, files)


def _deps(obj):
    return [*obj.get('dependencies', []), *obj.get('devDependencies', []),
            *('registry:' + s for s in obj.get('registryDependencies', []) if isinstance(s, str))]


class _React:
    """补齐本地引用、外部包与未生成样式的依赖声明，不解析 URL 或执行代码。"""
    def __init__(self, root, scope):
        self.root = root
        self.scope = scope
        self.imports = {}
        self.names = {p.relative_to(root).as_posix()
                      for p in (root / scope).rglob('*')
                      if p.suffix in ('.tsx', '.ts', '.jsx', '.js', '.css', '.json') and p.is_file()}

    def source(self, files):
        seen, missing, external = {}, [], ['react', 'tailwindcss']
        pending = list(files)
        while pending:
            f = _safe(pending.pop(0))
            if f in seen:
                continue
            if f not in self.names:
                missing.append(f)
                continue
            seen[f] = None
            if not f.endswith(('.tsx', '.ts', '.jsx', '.js')):
                continue
            if f not in self.imports:
                self.imports[f] = _IMPORT.findall(_read(self.root / f))
            for name in self.imports[f]:
                if name.startswith(('.', '@/')):
                    base = posixpath.join(self.scope, name[2:]) if name.startswith('@/') else \
                        posixpath.join(posixpath.dirname(f), name)
                    base = posixpath.normpath(base)
                    match = next((base + ext for ext in ('', '.tsx', '.ts', '.jsx', '.js', '/index.tsx', '/index.ts')
                                  if base + ext in self.names), None)
                    if match:
                        pending.append(match)
                    else:
                        missing.append(name)
                elif not name.startswith('/'):
                    external.append('/'.join(name.split('/')[:2]) if name.startswith('@') else name.split('/')[0])
        return list(seen), _unique([*external, *missing])


def _coss_kokonut(root, coss):
    sources = (('apps/ui', 'registry.json', 'Coss UI'),
               ('apps/origin', 'registry.json', 'Origin UI')) if coss else (
               ('', 'public/r/registry.json', 'Kokonut UI'),)
    for scope, registry, label in sources:
        src = _React(root, scope)
        items = _manifest(root / scope, registry)['items']
        for item in items:
            if item['type'] not in ('registry:ui', 'registry:block', 'registry:component') or not item.get('files'):
                continue
            name = item['name']
            files = [posixpath.join(scope, _safe(f['path'])) for f in item['files']]
            files.sort(key=lambda s: (not s.endswith('/' + name + '.tsx'), not s.endswith('.tsx')))
            files, deps = src.source(files)
            if not files:
                continue
            rawtags = [*item.get('categories', []), *item.get('meta', {}).get('tags', [])]
            tags = _tags(name, *rawtags, label, 'React')
            if name.startswith('comp-'):
                title = f'Origin · {_title(rawtags[0]) if rawtags else "UI"} {name[5:]}'
            elif name.startswith('p-') and item.get('description'):
                title = item['description'].rstrip('.')
            else:
                title = item.get('title') or _title(name)
            desc = item.get('description') or ' · '.join(_unique([label, name, ', '.join(rawtags)]))
            cat = '页面布局' if name == 'chat-demo' else 'UI组件'
            if not coss and re.search(r'(-text$|^text-|loader|loading|spinner|^scroll-)', name):
                cat = '交互动效'
            if not coss and re.search(r'(-background$|^background-|^particle-|^shader-)', name):
                cat = '视觉特效'
            # 不把两个不同产品的同名基础控件当作同一实现。
            key = f'{scope}/{name}' if scope else name
            yield _record(key, label, title, desc, cat, tags, files[0], files, [*_deps(item), *deps])
    if coss:
        scope = 'apps/examples/calcom'
        src = _React(root, scope)
        for file in sorted(src.names):
            if not file.endswith('/page.tsx'):
                continue
            raw = _read(root / file)
            if 'redirect(' in raw and '<' not in raw:
                continue
            route = file.removeprefix(scope + '/app/').removesuffix('/page.tsx')
            title = re.sub(r'\([^)]+\)/|\[id\]/', '', route)
            parts = PurePosixPath(file).parents
            layouts = [(p / 'layout.tsx').as_posix() for p in parts if (p/'layout.tsx').as_posix() in src.names]
            files, deps = src.source([file, *layouts])
            yield _record('calcom/' + route, 'Cal.com 示例', 'Cal.com · ' + _title(title),
                          '预约管理应用页面 · ' + title, '页面布局',
                          _tags(title, '预约', 'Cal.com', 'Next.js'), file, files, deps)


def _registry_items(path):
    # shadcn 的手写清单按固定的顶层缩进分组。只读静态字符串，不解释 TS 表达式。
    raw = _read(path)
    chunks = re.findall(r'^    name: "([^"]+)",(.*?)^  \},', raw, re.S | re.M)
    if not chunks or len(chunks) != len(re.findall(r'^\s{4}name:', raw, re.M)):
        raise ValueError(f'清单格式需要复核 {path.name} ({path.parent.name})')
    for name, body in chunks:
        obj = {'name': name, 'paths': re.findall(r'\bpath:\s*"([^"]+)"', body)}
        for field in ('dependencies', 'registryDependencies', 'devDependencies', 'categories'):
            match = re.search(r'\b' + field + r':\s*\[(.*?)\]', body, re.S)
            obj[field] = re.findall(r'"([^"]+)"', match[1]) if match else []
        for field in ('title', 'description'):
            match = re.search(r'\b' + field + r':\s*"([^"\n]+)"', body)
            if match:
                obj[field] = match[1]
        yield obj


def _shadcn(root):
    base = 'apps/v4'
    rr = root / base / 'registry'
    src = _React(root, base)
    for folder in [*sorted((rr / 'bases').glob('*')), rr / 'new-york-v4']:
        if not folder.is_dir():
            continue
        label = {'base': 'Base UI', 'aria': 'React Aria', 'radix': 'Radix',
                 'ui-sdk': 'UI SDK', 'new-york-v4': 'New York v4'}.get(folder.name, folder.name)
        for family in ('ui', 'examples', 'blocks', 'charts'):
            registry = folder / family / '_registry.ts'
            if not registry.is_file():
                continue
            for item in _registry_items(registry):
                name = item['name']
                paths = [(folder / _safe(f)).relative_to(root).as_posix() for f in item['paths']]
                # 仅有依赖的 form 汇总条目和已移除的 toast 清单没有真实入口。
                if not paths or paths[0] not in src.names:
                    continue
                files, deps = src.source(paths)
                cat = '页面布局' if family == 'blocks' else 'UI组件'
                tags = _tags(name, *item['categories'], 'React', 'shadcn', label)
                title = _title(name)
                if item.get('title') and family != 'examples':
                    title = item['title']
                yield _record(name, label, title, item.get('description') or f'shadcn/ui · {family} · {name}',
                              cat, tags, files[0], files, [*_deps(item), *deps])
        # 官网示例清单按实际组件路径解析，过滤运行时索引、测试及辅助代码。
        demos = root / base / 'examples'
        registry = demos / '__components__' / (folder.name + '.tsx')
        if registry.is_file():
            pat = r'@/examples/' + re.escape(folder.name) + r'/([\w-]+)'
            for name in sorted(set(re.findall(pat, _read(registry)))):
                file = f'{base}/examples/{folder.name}/{name}.tsx'
                if file not in src.names:
                    continue
                files, deps = src.source([file])
                yield _record(name, label + ' 示例', _title(name),
                              'shadcn/ui 文档示例 · ' + name, 'UI组件',
                              _tags(name, '示例', 'React', 'shadcn', label), file, files, deps)
    # 旧版 default / new-york 的实现仅保存在逐项 JSON 的 files[].content。
    # 不扫描测试夹具、模板、授权受限的配置包和纯注册元数据。
    for style in ('default', 'new-york'):
        for path in sorted((root / base / 'public/r/styles' / style).glob('*.json')):
            if path.stem == 'registry':
                continue
            item = json.loads(_read(path))
            if item.get('type') not in ('registry:ui', 'registry:example', 'registry:block'):
                continue
            if not any(x.get('content') for x in item.get('files', [])):
                continue
            name = item['name']
            label = '旧版 ' + _title(style)
            cat = '页面布局' if item['type'] == 'registry:block' and not name.startswith('chart-') else 'UI组件'
            tags = _tags(name, *item.get('categories', []), 'React', 'shadcn', '旧版')
            yield _record(name, label, item.get('title') or _title(name),
                          item.get('description') or f'shadcn/ui · {style} · files[].content',
                          cat, tags, path.relative_to(root).as_posix(), deps=[*_deps(item), 'react', 'tailwindcss'])


def extract(repo: str, root: Path):
    adapters = {
        'csuyincs-creator/dawnui': _dawn,
        'shadcn-ui/ui': _shadcn,
        'uiverse-io/galaxy': _galaxy,
        'markmead/hyperui': _hyper,
        'cosscom/ui': lambda r: _coss_kokonut(r, True),
        'kokonut-labs/kokonutui': lambda r: _coss_kokonut(r, False),
    }
    yield from adapters[repo](Path(root))
