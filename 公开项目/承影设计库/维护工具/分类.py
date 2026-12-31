"""按基线快照中的真实实现入口生成互斥浏览分类，不运行上游脚本，不修改 SQLite。"""
from __future__ import annotations

import argparse
from collections import Counter
import json
from pathlib import Path
import re
import sqlite3

ROOT = Path(__file__).resolve().parents[1]
INDEX = ROOT / '素材索引'
BASELINE = 'e7942592ec73e525be8c01b9'
DAWN, COSS, SHAD, HYPER = 'csuyincs-creator/dawnui', 'cosscom/ui', 'shadcn-ui/ui', 'markmead/hyperui'
NAMES = {DAWN:'DawnUI', COSS:'Coss / Origin', SHAD:'shadcn/ui', HYPER:'HyperUI'}
KIND = {'apps':'应用', 'creative':'创意'}
TEMPLATES = {
    'analytics-dashboard':('应用', '分析后台'),
    'support-inbox':('应用', '客服工单'),
    'developer-tool':('创意', '开发工具着陆页'),
    'saas-landing-page':('创意', 'SaaS 着陆页'),
    'portfolio':('创意', '作品集与案例'),
    'storefront':('创意', '品牌商店与商品展示'),
}
# 样本顺序只决定推荐名单，不参与归类。展示端还须按最新实测状态筛选。
FEATURES = {
    '应用': [
        (DAWN, 'web/apps/workspace.html'), (DAWN, 'web/apps/subscriptions.html'),
        (DAWN, 'web/apps/finance.html'), (DAWN, 'web/apps/health.html'),
        (HYPER, 'public/examples/templates/analytics-dashboard/1.html'),
        (SHAD, 'apps/v4/registry/bases/base/blocks/dashboard-01/page.tsx'),
        (COSS, 'apps/examples/calcom/app/(dashboard)/event-types/page.tsx'),
        (HYPER, 'public/examples/templates/support-inbox/1.html'),
        (COSS, 'apps/ui/registry/default/chat-demo/chat-demo.tsx'),
        (COSS, 'apps/origin/registry/default/components/comp-542.tsx'),
        (COSS, 'apps/examples/calcom/app/(dashboard)/booking/upcoming/page.tsx'),
        (SHAD, 'apps/v4/registry/bases/base/blocks/login-02/page.tsx'),
    ],
    '创意': [
        (DAWN, 'web/thirty-three/index.html'), (DAWN, 'web/vanta/index.html'),
        (HYPER, 'public/examples/templates/developer-tool/1.html'),
        (HYPER, 'public/examples/templates/saas-landing-page/1.html'),
        (HYPER, 'public/examples/templates/portfolio/1.html'),
        (HYPER, 'public/examples/templates/storefront/1.html'),
        (HYPER, 'public/examples/templates/portfolio/2.html'),
        (HYPER, 'public/examples/templates/storefront/2.html'),
    ],
}


def read(root, relative):
    p = (root / relative).resolve(strict=True)
    if not p.is_relative_to(root) or not p.is_file():
        raise ValueError(f'来源路径不合法 {relative}')
    return p.read_text(encoding='utf-8-sig')


def dawn_rules(root):
    registry = json.loads(read(root, 'registry/index.json'))
    declared = {}
    for ex in registry['examples']:
        name = ex['source'].removeprefix('/')
        if name.endswith('/'):
            name += 'index.html'
        declared[name] = KIND[ex['kind']]
    # 两份清单和实际浏览入口相互核对。智能家居只有 registry 中的跳转记录。
    raw = read(root,'web/catalog.js')
    catalog = json.loads(raw.split('=',1)[1].strip().rstrip(';'))
    galleries = {}
    for mode in KIND:
        text=read(root,mode+'/index.html')
        if f'<body data-page="{mode}">' not in text:
            raise ValueError(f'DawnUI 的 {mode} 页面入口有变动')
        start=text.index('[',text.index('const pages='))
        entries,_=json.JSONDecoder().raw_decode(text[start:])
        for x in entries:
            if x['kind']!=mode:
                raise ValueError('DawnUI 导航类型变化')
            galleries[x['key']]=(mode,x['src'].removeprefix('../'))
    for x in catalog:
        entry='web/'+x['src']
        if galleries.get(x['key'])!=(x['kind'],entry):
            raise ValueError('DawnUI 页面与目录归类不一致 '+x['key'])
        if entry.endswith('/'):
            entry+='index.html'
        if declared.get(entry)!=KIND[x['kind']]:
            raise ValueError('DawnUI 注册表与目录归类不一致 '+entry)
    return declared, Counter(declared.values()), Counter(KIND[x['kind']] for x in catalog)


def resolve(repo, entry, dawn):
    """检查上游目录和页面角色。没有明确整页证据的实现交给默认组件视图。"""
    if repo == DAWN and entry in dawn:
        return dawn[entry], '注册表中的原生应用' if dawn[entry]=='应用' else '注册表中的品牌网站'
    if repo == COSS:
        if re.fullmatch(r'apps/examples/calcom/app/\((dashboard|settings)\)/.+/page\.tsx',entry):
            return '应用','Cal.com 页面'
        if entry=='apps/ui/registry/default/chat-demo/chat-demo.tsx':
            return '应用','群聊与成员管理示例'
        if entry=='apps/origin/registry/default/components/comp-542.tsx':
            return '应用','多视图日程管理'
    if repo == HYPER:
        match = re.fullmatch(r'public/examples/templates/([^/]+)/\d+(?:-dark)?\.html',entry)
        if match:
            return TEMPLATES.get(match[1])
        if re.fullmatch(r'public/examples/application/auth-pages/\d+(?:-dark)?\.html',entry):
            return '应用','独立账户认证页'
        if re.fullmatch(r'public/examples/marketing/carts/3(?:-dark)?\.html',entry):
            return '应用','完整购物车页'
    if repo == SHAD:
        if re.fullmatch(r'apps/v4/examples/(base|aria|radix)/chat-demo\.tsx',entry):
            return '应用','对话工作区'
        modern=re.fullmatch(r'apps/v4/registry/(?:bases/(?:aria|base|radix|ui-sdk)|new-york-v4)/blocks/([^/]+)/page\.tsx',entry)
        legacy=re.fullmatch(r'apps/v4/public/r/styles/(default|new-york)/([^/]+)\.json',entry)
        name=modern[1] if modern else legacy[2] if legacy else ''
        if name=='dashboard-01':
            return '应用','图表与数据表后台'
        if name=='app-01':
            return '应用','任务管理页'
        if re.fullmatch(r'(?:login|signup)-0[1-5]',name):
            return '应用','登录与注册整页'
    return None


def check_entry(repo, entry, content):
    """已知规则的结构验证，防止同路径被上游改成跳转、占位或其他组件。"""
    if not content.strip():
        raise ValueError('空文件 '+entry)
    if repo == SHAD and entry.endswith('.json'):
        rows=json.loads(content).get('files',[])
        if not any(x.get('path','').endswith('/page.tsx') and x.get('content') for x in rows):
            raise ValueError('旧版条目缺少页面实现 '+entry)
    if repo == COSS and entry.startswith('apps/examples/calcom/'):
        if 'export default' not in content or ('redirect(' in content and '<' not in content):
            raise ValueError('Cal.com 路由缺少页面 '+entry)
    if repo == COSS and entry.endswith('/comp-542.tsx') and not all(
        n in content for n in ('EventCalendar','handleEventAdd','handleEventUpdate','handleEventDelete')):
        raise ValueError('需要重新确认日程示例能力')
    if repo == HYPER and '/templates/' in entry and '<main' not in content:
        if not ('<h1' in content and content.count('<section') >= 2 and '<footer' in content):
            raise ValueError('模板缺少主体 '+entry)
    if repo == HYPER and '/carts/' in entry and ('Page' not in content or 'Checkout' not in content):
        raise ValueError('购物车页面类型变化')


def analyze(snapshot):
    if not re.fullmatch(r'[a-f0-9]{24}',snapshot):
        raise ValueError('快照标识应为 24 位十六进制')
    file=(INDEX/'快照'/(snapshot+'.sqlite3')).resolve(strict=True)
    db=sqlite3.connect(file.as_uri()+'?mode=ro&immutable=1',uri=True)
    try:
        db.execute('PRAGMA query_only=ON')
        db.execute('PRAGMA temp_store=MEMORY')
        summary=json.loads(db.execute("SELECT v FROM metadata WHERE k='summary'").fetchone()[0])
        if summary['snapshot'] != snapshot:
            raise ValueError('快照 ID 与数据库内容不一致')
        sources={r:json.loads(m)['commit'] for r,m in db.execute('SELECT repo,meta FROM sources')}
        roots={}
        for repo in NAMES:
            if repo not in sources:
                continue
            if not re.fullmatch('[a-f0-9]{40}',sources[repo]):
                raise ValueError('来源提交不合法')
            roots[repo]=(ROOT/'原始仓库'/repo.replace('/','__')/'版本'/sources[repo]).resolve(strict=True)
        dawn,declared,catalog=dawn_rules(roots[DAWN])
        titles=dict(db.execute('SELECT id,title FROM items'))
        routes,reason,lookup={}, {}, {}
        seen={}
        for asset,repo,entry in db.execute('SELECT asset,repo,entry FROM variants ORDER BY repo,entry'):
            decision=resolve(repo,entry,dawn)
            if not decision:
                continue
            if asset not in titles:
                raise ValueError('素材缺少主记录 '+asset)
            content=read(roots[repo],entry)
            check_entry(repo,entry,content)
            mode,why=decision
            if routes.setdefault(asset,mode)!=mode:
                raise ValueError('跨来源变体归类冲突 '+asset)
            reason.setdefault(asset,(repo,why))
            lookup[repo,entry]=asset
            if repo==DAWN:
                seen[entry]=asset
        if len(titles)!=summary['total']:
            raise ValueError('素材总数与快照不一致')
        totals=Counter(routes.values())
        totals['组件']=len(titles)-len(routes)
        missing=sorted(set(dawn)-set(seen))
        by_repo=Counter(reason.values())
        examples={}
        for mode,candidates in FEATURES.items():
            examples[mode]=[lookup[key] for key in candidates if key in lookup and routes[lookup[key]]==mode]
        return dict(routes=routes,totals=totals,summary=summary,sources=sources,titles=titles,
                    declared=declared,catalog=catalog,missing=missing,by_repo=by_repo,examples=examples)
    finally:
        db.close()


def explanation(d):
    t,base=d['totals'],d['summary']
    declared,catalog=d['declared'],d['catalog']
    lines=[
        '# 浏览分类依据',
        '',
        f"快照 \x60{base['snapshot']}\x60 共 {base['total']:,} 项。组件 {t['组件']:,}，应用 {t['应用']:,}，创意 {t['创意']:,}。",
        '分类采用素材 ID，明暗版、框架实现和其他来源变体共用一个浏览入口。浏览类型独立于原有功能分类、许可和预览状态。',
        '',
        '## 取舍',
        '',
        '- 组件涵盖可嵌入的控件、图标、特效、动效与视频素材。只有侧栏和留白占位的应用外壳、组件拼盘、单个首屏区块、日历选择器、转场和视频模板均在这里。',
        '- 应用要求有独立任务页面，或可独立操作的一组功能。Cal.com 的实际 Next.js 路由、后台、工单和登录页属于应用。两种聊天工作区包含消息和编辑操作，Origin 日程示例支持日周月切换和事件增删改。',
        '- 创意要求有完整的品牌、产品或作品展示页面。包含站点首页、作品集、案例、产品着陆页和展示型商店。购物车结算页按任务归到应用。',
        '',
        '## DawnUI 原始依据',
        '',
        f"读取 \x60registry/index.json\x60 的 examples.kind，应用 {declared['应用']} 条，创意 {declared['创意']} 条。核对 \x60web/catalog.js\x60、\x60apps/index.html\x60 和 \x60creative/index.html\x60 可见应用 {catalog['应用']} 条，创意 {catalog['创意']} 条。组件取自注册表中的 components，交互方式、标签中出现应用名均不改变这一归类。",
        '注册表另列智能家居。其 web/apps/home.html 只跳转到过程页，实际目标 process/home.html 未收录，原因是嵌入图片许可未核实。该项保留应用分类及素材 ID，预览状态以当前索引为准。品牌页的局部静态预览也不等于整站可操作。',
        '',
        '注册表中缺少索引实现的路径如下。这些文件没有素材 ID，不增加浏览数量。',
        '',
        *[f'- \x60{x}\x60' for x in d['missing']],
        '',
        '## 归类明细',
        '',
        '| 来源 | 判定依据 | 素材数 |',
        '|---|---|---:|',
    ]
    for (repo,desc),count in sorted(d['by_repo'].items()):
        lines.append(f'| {NAMES[repo]} | {desc} | {count} |')
    lines.extend(['','## 推荐顺序','',
                  '这是展示顺序建议。界面应先按当前预览状态筛选可展示项，仍只有源码的条目继续保留在各自分类中。'])
    for mode,ids in d['examples'].items():
        lines.extend(['','### '+mode,''])
        lines.extend(f"{i}. {d['titles'][k]} \x60{k}\x60" for i,k in enumerate(ids,1))
    lines.extend(['','## 复核与维护','',
       '浏览分类.json 只列应用与创意，其他 ID 默认为组件。目录规则均在维护工具/分类.py，遇到跨来源冲突会停止生成。只读核对源快照，生成分类表与本说明。新增来源需核实整页入口，再增加明确规则。此步骤不修改授权或预览记录。',
       '', '\x60\x60\x60powershell',
       'python -I -B -X utf8 维护工具/分类.py --snapshot '+base['snapshot'],
       '\x60\x60\x60', '', '本次使用的来源版本如下。',''])
    for repo in NAMES:
        if repo in d['sources']:
            lines.append(f"- {repo} \x60{d['sources'][repo]}\x60")
    return '\n'.join(lines)+'\n'


def write_if_changed(p, text):
    content=text.encode('utf8')
    if p.is_file() and p.read_bytes()==content:
        return
    p.parent.mkdir(parents=True,exist_ok=True)
    p.write_bytes(content)


def main():
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--snapshot',default=BASELINE)
    args=parser.parse_args()
    data=analyze(args.snapshot)
    report=explanation(data)
    routes=json.dumps(data['routes'],ensure_ascii=False,indent=2,sort_keys=True)+'\n'
    write_if_changed(INDEX/'浏览分类.json',routes)
    write_if_changed(ROOT/'同步与质检报告/补齐/分类依据.md',report)
    print(dict(data['totals']))


if __name__=='__main__':
    main()
