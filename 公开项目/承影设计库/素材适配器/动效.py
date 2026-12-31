"""从上游发布清单和包入口读取可独立使用的动效。只解析文本，不加载上游模块。"""
from __future__ import annotations

import json
import os
import posixpath
import re
from functools import lru_cache
from pathlib import Path
from xml.etree import ElementTree as ET


# 每个关键词只扩展词边界上的匹配，避免把 card 当成 car 等误标。
_词典 = dict(pair.split("=") for pair in """
button=按钮 buttons=按钮 card=卡片 cards=卡片 carousel=轮播 gallery=画廊
sidebar=侧边栏 sheet=抽屉 drawer=抽屉 tabs=标签页 nav=导航 navbar=导航 navigation=导航
accordion=折叠面板 disclosure=折叠面板 collapsible=折叠面板 avatars=头像 avatar=头像
slider=滑块 toggle=切换 switch=开关 radio=单选框 checkbox=复选框 select=选择器
input=输入框 combobox=组合框 dialog=对话框 tooltip=提示框 popover=弹出框 toast=通知
menu=菜单 menubar=菜单 dock=程序坞 list=列表 panel=面板 badge=徽章 table=表格
rating=评分 pagination=分页 terminal=终端 calendar=日历 clock=时钟 bell=通知
progress=进度条 loader=加载 loading=加载 spinner=加载 stack=堆叠 layout=布局
background=背景 backgrounds=背景 gradient=渐变 noise=噪点 shader=着色器 texture=纹理
dither=抖色 dithering=抖色 aurora=极光 glass=玻璃 metal=金属 grain=颗粒
grid=网格 bento=便当盒 masonry=瀑布流 pattern=图案 dot=圆点 dots=圆点
wave=波浪 waves=波浪 ripple=涟漪 beam=光束 beams=光束 light=光线 rays=射线
liquid=液体 fluid=流体 sparkles=闪烁 star=星星 stars=星空 electric=电流
particle=粒子 particles=粒子 pixel=像素 glow=发光 neon=霓虹 border=边框 blur=模糊
scroll=滚动 scrolling=滚动 tilt=倾斜 hover=悬停 click=点击 drag=拖动 zoom=缩放
cursor=光标 pointer=指针 mouse=鼠标 magnet=磁吸 magnetic=磁吸 slide=滑动
fade=淡入淡出 flip=翻转 rotate=旋转 rotating=旋转 transition=转场 morph=变形
text=文字 texts=文字 typing=打字机 font=字体 typography=排版 count=计数器
counter=计数器 number=数字 image=图片 images=图片 video=视频 3d=三维
home=首页 house=房屋 user=用户 users=用户 account=账号 profile=个人资料
settings=设置 search=搜索 phone=电话 mail=邮件 message=消息 messages=消息
send=发送 chat=聊天 camera=相机 photo=照片 monitor=显示器 smartphone=手机
shield=盾牌 security=安全 unlock=解锁 lock=锁 key=钥匙 check=对勾 x=关闭
eye=眼睛 bookmark=收藏 heart=爱心 love=喜欢 smile=笑脸 emoji=表情
activity=心电图 arrow=箭头 arrows=箭头 chevron=尖括号 up=向上 down=向下
left=向左 right=向右 circle=圆形 square=方形 triangle=三角形 shapes=形状
add=添加 plus=加号 minus=减号 delete=删除 trash=回收站 edit=编辑 pencil=铅笔
save=保存 download=下载 upload=上传 share=分享 copy=复制 link=链接 file=文件
folder=文件夹 document=文档 book=书籍 chart=图表 graph=图表 charts=图表
play=播放 pause=暂停 music=音乐 audio=音频 volume=音量 mic=麦克风
map=地图 pin=定位 compass=指南针 earth=地球 globe=地球 world=世界
sun=太阳 moon=月亮 cloud=云朵 snow=雪花 rain=雨 water=水滴 flower=花朵
shopping=购物 cart=购物车 bag=购物袋 gift=礼物 store=商店 wallet=钱包
education=教育 design=设计 development=开发 devices=设备 accessibility=无障碍
transportation=交通 buildings=建筑 sustainability=环保 social=社交 science=科学
medical=医疗 food=食物 animals=动物 gaming=游戏 sports=运动 nature=自然
weather=天气 multimedia=多媒体 finance=金融 connectivity=连接 files=文件
tools=工具 brands=品牌 communication=通信 coding=编程 coding-development=编程
ai=人工智能 time=时间 cursors=光标 people=人物 logistics=物流 math=数学
letters-digits=字母数字 notifications=通知 photography=摄影 travel=旅行 food-beverage=餐饮
off=关闭 letter=字母 horizontal=水平 vertical=垂直 dashed=虚线 align=对齐 line=线条
chevrons=双箭头 axis=轴线 round=圆形 corner=拐角 exclamation=感叹号 cog=齿轮 pen=笔
point=点 bottom=底部 top=顶部 open=打开 person=人物 move=移动 end=末尾 code=代码
zodiac=星座 center=居中 exit=退出 clipboard=剪贴板 database=数据库 package=包裹
scan=扫描 start=起始 question=问号 column=列 wifi=无线网络 receipt=收据 hand=手势
enter=进入 app=应用 window=窗口 lines=线条 battery=电池 closed=关闭 note=笔记
face=表情 ccw=逆时针 stroke=描边 rectangle=矩形 bot=机器人 car=汽车 slash=斜线
columns=分栏 signal=信号 cw=顺时针 margin=外边距 padding=内边距 ticket=票据
warehouse=仓库 alarm=闹钟 archive=归档 percent=百分比 ball=球体 banknote=钞票
box=盒子 plug=插头 bar=条形 chess=国际象棋 ellipsis=省略号 equal=等于 dice=骰子
door=门 tree=树 heading=标题 lamp=灯 layers=图层 rows=行 server=服务器
briefcase=公文包 bug=虫子 zap=闪电 kanban=看板 laptop=笔记本电脑 notebook=笔记本
plane=飞机 dollar=美元 euro=欧元 filter=筛选 funnel=筛选 star=星星 thumbs=点赞
menu=菜单 refresh=刷新 rotate=旋转 undo=撤销 redo=重做 save=保存 router=路由器
marquee=跑马灯 split=分割 beams=光束 mesh=网格 swirl=漩涡 spiral=螺旋 smoke=烟雾
warp=扭曲 spotlight=聚光灯 magnetic=磁吸 distortion=扭曲 galaxy=银河 snow=雪花
threads=线条 silk=丝绸 orbit=轨道 shine=闪光 shimmer=流光 icons=图标
""".split())


def _unique(seq):
    return list(dict.fromkeys(x.strip() for x in seq if isinstance(x, str) and x.strip()))


def _words(value):
    return re.sub(r"(?<=[a-z0-9])(?=[A-Z])|(?<=[A-Z])(?=[A-Z][a-z])", " ", value).replace("-", " ")


def _tags(slug, meta, tags):
    parts = _words(slug).lower().split()
    categories = meta.get("categories", [])
    keywords = meta.get("keywords", []) + meta.get("tags", [])
    translated = [_词典.get(word) for word in parts + categories]
    return _unique([*tags, *translated, *categories, *keywords])


_imports = re.compile(r"""(?:\bfrom\s+|\bimport\s*(?:\(\s*)?|\brequire\(\s*)['"]([.\w@/-]+)['"]""")
_extensions = ("", ".ts", ".tsx", ".js", ".jsx", ".vue", ".css", "/index.ts", "/index.tsx")


class _Tree:
    """清单与相对依赖只能指向本版本内实际存在的普通文件。"""
    def __init__(self, root: Path, alias=""):
        self.root = root
        self.alias = alias
        self.files = set()
        for directory, dirs, files in os.walk(root, followlinks=False):
            here = Path(directory)
            dirs[:] = [d for d in dirs if not (here / d).is_symlink() and not (here / d).is_junction()]
            for name in files:
                path = here / name
                if not path.is_symlink():
                    self.files.add(path.relative_to(root).as_posix())
        self.read = lru_cache(maxsize=192)(self._read)
        self.links = lru_cache(maxsize=None)(self._links)

    def _read(self, name):
        if name not in self.files:
            raise ValueError(f"版本中未找到清单所指文件 {name}")
        return (self.root / name).read_text("utf-8-sig")

    def data(self, name):
        return json.loads(self.read(name))

    def _links(self, entry):
        refs, external = [], []
        for spec in _imports.findall(self.read(entry)):
            if spec.startswith("."):
                rel = posixpath.normpath(posixpath.join(posixpath.dirname(entry), spec))
            elif spec.startswith("@/"):
                rel = self.alias + spec[2:]
            else:
                pkg = "/".join(spec.split("/")[:2 if spec.startswith("@") else 1])
                if pkg:
                    external.append(pkg)
                continue
            # TS ESM 包中的 .js 引用实际来自同名 .ts / .tsx 文件。
            base = rel[:-3] if rel.endswith(".js") and rel not in self.files else rel
            matched = next((base + ext for ext in _extensions if base + ext in self.files), None)
            if matched:
                refs.append(matched)
            else:
                external.append("未解析 " + spec)
        return refs, external

    def item(self, key, label, category, entry, meta, tags, *, files=(), deps=(), title=None):
        bundle = _unique([entry, *files])
        dependencies = list(deps) + meta.get("dependencies", []) + meta.get("registryDependencies", [])
        seen = set(bundle)
        for path in bundle:
            if path not in self.files:
                raise ValueError(f"素材 {key} 缺少文件 {path}")
            if path.endswith((".tsx", ".ts", ".jsx", ".js", ".vue")):
                refs, others = self.links(path)
                for ref in refs:
                    if ref not in seen:
                        bundle.append(ref)
                        seen.add(ref)
                dependencies.extend(others)
        title = title or meta.get("title") or _words(key.split("/")[-1]).title()
        tags = _tags(key.split("/")[-1], meta, tags)
        intro = " · ".join([s for s in tags if re.search(r"[\u4e00-\u9fff]", s)][:4])
        desc = _unique([intro or category, meta.get("description") or _words(key.split("/")[-1])])
        deps = _unique(dependencies)
        pinned = {s.rsplit("@", 1)[0] for s in deps if "@" in s[1:]}
        return dict(key=key, label=label, title=title, category=category, tags=tags,
                    description=" · ".join(desc), entry=entry, files=bundle,
                    dependencies=[s for s in deps if s not in pinned])


def _react_bits(tree):
    variants = {"JS-CSS": "content", "TS-CSS": "ts-default",
                "JS-TW": "tailwind", "TS-TW": "ts-tailwind"}
    groups = {"Components": ("UI组件", "组件"), "Backgrounds": ("视觉特效", "背景"),
              "Animations": ("交互动效", "动效"), "TextAnimations": ("交互动效", "文字"),
              "Micro": ("交互动效", "微交互")}
    sources = {}
    for path in sorted(tree.files):
        m = re.fullmatch(r"src/([^/]+)/([^/]+)/([^/]+)/\3\.[jt]sx", path)
        if m and m[1] in variants.values():
            sources[m[1], m[3]] = (m[2], path)
    for meta in tree.data("public/r/registry.json")["items"]:
        # 音效的注册项没有 CSS/TW 实现，不作为视觉素材导入。
        m = re.fullmatch(r"(.+)-((?:JS|TS)-(?:CSS|TW))", meta["name"])
        if not m:
            continue
        slug, variant = m.groups()
        group, entry = sources[variants[variant], slug]
        category, tag = groups.get(group, ("交互动效", "动效"))
        css = entry.rsplit(".", 1)[0] + ".css"
        files = [css] if css in tree.files else []
        label = variant.replace("-TW", " + Tailwind").replace("-CSS", " + CSS")
        source = tree.read(entry)
        tags = [tag, "React", group]
        if re.search(r"\b(?:webgl2?|WebGL\w*|THREE|gl_FragColor)\b", source):
            tags += ["WebGL"]
        elif "getContext(" in source:
            tags += ["Canvas"]
        deps = ["react"]
        if variant.endswith("TW"):
            deps.append("tailwindcss")
        yield tree.item(slug, label, category, entry, meta, tags, files=files, deps=deps)


def _components(tree, magic):
    base = "apps/www/" if magic else ""
    registry = "apps/www/registry.json" if magic else "public/c/registry.json"
    ui = {"accordion", "animated-list", "android", "avatar-circles", "bento-grid", "carousel",
          "code-comparison", "dialog", "disclosure", "dock", "file-tree", "hero-video-dialog",
          "image-comparison", "iphone", "morphing-dialog", "morphing-popover", "safari", "terminal"}
    visual = re.compile("pattern|background|grid|dither|texture|particles|confetti|rays|globe|meteors|matrix")
    for meta in tree.data(registry)["items"]:
        prefix = "registry/magicui/" if magic else "components/core/"
        files = [base + f["path"] for f in meta.get("files", []) if f["path"].startswith(prefix)]
        if not files or meta["type"] == "registry:example":
            continue
        slug = meta["name"]
        category, tags = "交互动效", ["动效"]
        if slug in ui or re.search("button|card|toolbar", slug):
            category, tags = "UI组件", ["组件"]
        elif visual.search(slug):
            category, tags = "视觉特效", ["背景" if slug != "globe" else "地球"]
        # 含有自定义 CSS、主题变量或关键帧的清单也是实现的一部分。
        if magic and (meta.get("css") or meta.get("cssVars")):
            manifest = base + "public/r/" + slug + ".json"
            if manifest in tree.files:
                files.append(manifest)
        yield tree.item(slug, "React · TSX", category, files[0], meta, [*tags, "React"],
                        files=files, deps=["react", "tailwindcss"])


def _paper(tree):
    for meta in tree.data("docs/registry.json")["items"]:
        slug = meta["name"]
        base = "packages/shaders/src/shaders/" + slug + ".ts"
        wrapper = "packages/shaders-react/src/shaders/" + slug + ".tsx"
        tags = ["着色器", "背景", "WebGL", "GLSL"]
        doc = re.search(r"/\*\*\s*(.*?)\s*\*\s*(?:Vertex|Fragment) shader uniforms", tree.read(base), re.S)
        info = dict(meta, dependencies=[], title=meta["title"].removesuffix(" Example"))
        if doc:
            info["description"] = " ".join(line.lstrip(" *") for line in doc[1].splitlines()).strip()
        common = [base, "packages/shaders/src/shader-mount.ts"]
        yield tree.item(slug, "WebGL 2 · GLSL", "视觉特效", base, info, tags,
                        files=common, deps=["WebGL2"])
        examples = ["docs/" + f["path"] for f in meta.get("files", [])]
        yield tree.item(slug, "React · TSX", "视觉特效", wrapper, info, [*tags, "React"],
                        files=common + examples, deps=["react", "WebGL2"])


def _lucide(tree):
    # 先展开 Lucide 以 $group 和 $extends 标记的术语继承，避免把占位符当成标签。
    raw = {p: tree.data(p) for p in sorted(tree.files)
           if re.fullmatch(r"(?:icons|groups)/[^/]+\.json", p)}

    @lru_cache(maxsize=None)
    def expand(path, name):
        out = []
        for word in raw[path].get(name, []):
            if isinstance(word, str) and word.startswith(("$group:", "$extends:")):
                kind, ref = word.split(":", 1)
                folder = "groups" if kind == "$group" else "icons"
                out += expand(f"{folder}/{ref}.json", name)
            else:
                out.append(word)
        return _unique(out)

    for path, data in raw.items():
        if not path.startswith("icons/"):
            continue
        name = Path(path).stem
        entry = "icons/" + name + ".svg"
        meta = dict(data)
        meta["tags"] = expand(path, "tags") + [
            alias.get("name") if isinstance(alias, dict) else alias for alias in data.get("aliases", [])
        ]
        meta["categories"] = expand(path, "categories")
        meta["description"] = next(iter(data.get("use-cases", [])), _words(name).title() + " icon")
        item = tree.item(name, "SVG", "图标", entry, meta, ["线性图标", "SVG"], files=[path])
        item["svg"] = tree.read(entry)
        yield item


# 只从已知图标组件重建字面量几何作为静态参考。不对 JSX/Vue 求值，不保留原标签文本。
_geometry = {"path": {"d"}, "circle": {"r"}, "ellipse": {"rx", "ry"},
             "rect": {"width", "height"}, "line": {"x1", "y1", "x2", "y2"},
             "polyline": {"points"}, "polygon": {"points"}, "g": set(), "svg": {"viewBox"}}
_camel = {"strokeWidth": "stroke-width", "strokeLinecap": "stroke-linecap",
          "strokeLinejoin": "stroke-linejoin", "fillRule": "fill-rule", "clipRule": "clip-rule",
          "strokeOpacity": "stroke-opacity", "fillOpacity": "fill-opacity"}
_numeric = {"width", "height", "cx", "cy", "rx", "ry", "r", "x", "x1", "x2", "y", "y1", "y2",
            "stroke-width", "stroke-opacity", "fill-opacity", "opacity"}
_literals = {"stroke": {"currentColor", "none"}, "fill": {"currentColor", "none"},
             "stroke-linecap": {"round", "butt", "square"}, "stroke-linejoin": {"round", "bevel", "miter"},
             "fill-rule": {"nonzero", "evenodd"}, "clip-rule": {"nonzero", "evenodd"}}
_attr = re.compile(r"""\s+(?:\{\.\.\.\w+\}|([:\w-]+)\s*=\s*(?:"([^"]*)"|'([^']*)'|\{([^{}]*)\}))""")
_token = re.compile(r"""\s*<(/?)(?:motion\.)?([a-z]+)([^<>]*?)(/?)>""")
_ignored_object = re.compile(r"\s+(style|variants|transition|custom)=\{\{")


def _motion_object(attrs, pos):
    """跨过不参与图元绘制的 Motion 对象字面量，绝不把其中的字符串注入 SVG。"""
    start = _ignored_object.match(attrs, pos)
    if not start:
        return None
    depth = 2
    for i in range(start.end(), len(attrs)):
        depth += (attrs[i] == "{") - (attrs[i] == "}")
        if not depth:
            if start[1] == "style":
                for declaration in attrs[start.end():i-1].split(","):
                    prop, _, value = declaration.strip().partition(":")
                    if prop and (prop not in {"transformOrigin", "transformBox", "originX", "originY", "overflow"}
                                 or (prop == "overflow" and value.strip("'\" ") != "visible")):
                        return None
            return i + 1
    return None


def _outline(source):
    matches = re.findall(r"<(?:motion\.)?svg\b[^>]*>.*?</(?:motion\.)?svg>", source, re.S)
    if len(matches) != 1 or len(matches[0]) > 48_000:
        return None
    # 含非中性初始可见性或变换的图标，不用完整线稿假定其初始状态。
    for init in re.findall(r"\b(?:initial|normal)\s*:\s*\{([^{}]*)", source):
        if re.search(r"\b(?:opacity|scale[XY]?|pathLength)\s*:\s*0\b"
                     r"|\b(?:x|y|translateX|translateY|rotate|d)\s*:\s*(?!0\b|['\"]0(?:px|deg)['\"])\S", init):
            return None
    fragment, offset, stack, root, count = matches[0], 0, [], None, 0
    while offset < len(fragment):
        token = _token.match(fragment, offset)
        if not token:
            return None
        closing, name, attrs, single = token.groups()
        offset = token.end()
        if name not in _geometry:
            return None
        if closing:
            if not stack or stack.pop().tag != name:
                return None
            continue
        if (name == "svg") != (root is None):
            return None
        if root is None:
            node = root = ET.Element("svg", xmlns="http://www.w3.org/2000/svg", width="24", height="24")
        elif stack:
            node = ET.SubElement(stack[-1], name)
        else:
            return None
        pos, attrs = 0, attrs.rstrip()
        while pos < len(attrs):
            attr = _attr.match(attrs, pos)
            if not attr:
                end = _motion_object(attrs, pos)
                if not end:
                    return None
                pos = end
                continue
            pos = attr.end()
            if attr[1] is None:
                if name != "svg":
                    return None
                continue
            field = attr[1].removeprefix(":")
            field = _camel.get(field, field)
            if field in {"xmlns", "initial", "animate", "variants", "transition", "v-bind", "key",
                         "className", "ref", "custom", "aria-hidden", "role"}:
                continue
            if name == "svg" and field in ("width", "height"):
                continue
            value = (attr[2] or attr[3] or attr[4] or "").strip()
            if field in _numeric:
                valid = re.fullmatch(r"-?(?:\d+\.?\d*|\.\d+)", value)
            elif field == "viewBox":
                valid = value == "0 0 24 24"
            elif field in {"d", "points"}:
                valid = re.fullmatch(r"[MmZzLlHhVvCcSsQqTtAaEe\d.,+\s-]+", value)
            else:
                valid = value in _literals.get(field, ())
            if not valid:
                return None
            node.set(field, value)
        if not _geometry[name].issubset(node.attrib):
            return None
        count += int(name not in ("svg", "g"))
        if not single:
            stack.append(node)
    return ET.tostring(root, encoding="unicode") if count and not stack else None


def _animated_icon(tree, item):
    svg = _outline(tree.read(item["entry"]))
    if svg:
        item["svg"] = svg
    else:
        item["reason"] = "动态图标包含无法直接还原的图元或状态，保留组件源码"
    return item


def _pqoqubbw(tree):
    for meta in tree.data("registry.json")["items"]:
        name = meta["name"]
        if meta.get("type") != "registry:ui":
            continue
        files = ["icons/" + f["path"] for f in meta["files"]]
        row = tree.item(name, "React · Motion", "图标", files[0], meta,
                        ["动态图标", "悬停", "React", "Motion", "Lucide"], files=files)
        yield _animated_icon(tree, row)


def _kind(family, slug):
    if family in ("icons", "hugeicons"):
        return "图标", ["动态图标", "Hugeicons" if family == "hugeicons" else "Lucide"]
    if family == "backgrounds":
        return "视觉特效", ["背景"]
    if family == "buttons":
        return "UI组件", ["按钮"]
    if family == "texts":
        return "交互动效", ["文字"]
    if family == "effects" or slug in ("cursor", "spring", "scroll-progress", "page-transition"):
        return "交互动效", ["动效"]
    return "UI组件", ["组件"]


def _v2_registry(tree):
    base = "apps/v2/registry/"
    by_dir = {}
    for f in sorted(tree.files):
        if f.startswith(base):
            by_dir.setdefault(posixpath.dirname(f), []).append(f)
    for folder, paths in by_dir.items():
        manifest = folder + "/meta.json"
        if manifest not in paths:
            continue
        parts = folder.removeprefix(base).split("/")
        framework = "Vue" if parts[0] == "vue" else "React"
        family, slug = parts[-2:]
        meta = tree.data(manifest)
        # 上游的 Router 适配是同一 Page Transition 的变体。React Router 仅有声明式替换配方；
        # 将配方作为入口，同时附原文件，不执行替换，也不伪造第三个 .tsx 文件。
        original = meta.get("from") or meta.get("target") or slug
        category, tags = _kind(family, original)
        key = (f"{family}/{original}" if category == "图标" or family == "components"
               else f"components/{family}/{original}")
        label = "v2 · " + framework
        if original == "page-transition" and framework == "React":
            label += " · " + {"page-transition": "Next.js", "page-transition-react-router": "React Router 配方",
                              "page-transition-tanstack-router": "TanStack Router"}.get(slug, slug)
        files = [f for f in paths if f.endswith((".tsx", ".ts", ".vue", ".css"))]
        deps = [framework.lower()]
        if meta.get("from"):
            entry = manifest
            files.append(posixpath.dirname(folder) + "/" + original + "/index.tsx")
            deps.append("react-router")
        elif framework == "React":
            entry = folder + "/index.tsx"
        else:
            # 多个 Vue 子组件时优先包入口，其次采用与清单标题同名的主组件。
            title = re.sub(r"[^a-z0-9]", "", meta["title"].lower())
            entry = next((p for p in files if p.endswith("/index.ts")), None)
            if not entry:
                vue = [p for p in files if p.endswith(".vue")]
                entry = vue[0] if len(vue) == 1 else next(p for p in vue if Path(p).stem.lower() == title)
        row = tree.item(key, label, category, entry, meta, [*tags, framework, "Animate UI"],
                        files=files, deps=deps)
        if meta.get("from"):
            row["dependencies"] = [s for s in row["dependencies"] if s != "next"]
        yield _animated_icon(tree, row) if category == "图标" else row


def _v1_registry(tree):
    base = "apps/v1/apps/www/"
    for path in sorted(tree.files):
        match = re.fullmatch(base + r"registry/((?:components|primitives)/[^/]+|icons)/([^/]+)/registry-item\.json", path)
        if not match:
            continue
        family, slug = match[1].split("/")[-1], match[2]
        if (family, slug) == ("icons", "icon"):
            continue  # 动态图标公共封装，不是另一个图标。
        meta = tree.data(path)
        meta.update(meta.get("meta", {}))
        category, tags = _kind(family, slug)
        files = [base + f["path"] for f in meta["files"]]
        # 上游 v1 的 Tabs 清单误指向 Switch。仅当实物确实包含 Tabs 实现时校正。
        if (family, slug) == ("headless", "tabs") and files[0].endswith("/switch/index.tsx"):
            checked = path.removesuffix("registry-item.json") + "index.tsx"
            if checked in tree.files and "TabGroup as TabGroupPrimitive" in (tree.root / checked).read_text("utf-8"):
                files[0] = checked
            else:
                raise ValueError("Headless Tabs 入口需要复核")
        row = tree.item(f"{match[1]}/{slug}", "v1 · React", category, files[0], meta,
                        [*tags, "React", "Animate UI", family], files=files, deps=["react"])
        yield _animated_icon(tree, row) if category == "图标" else row


def _v2_primitives(tree):
    # package.json 的 ./* 指向 ./src/*/index.ts(x)。只收录公开 primitives 叶节点，
    # 排除聚合导出、内部 helper、生成的 CLI 测试快照以及示例应用。
    collections = {"radix-ui", "base-ui", "react-aria", "reka-ui", "texts", "buttons", "effects"}
    for pkg, framework in (("react", "React"), ("vue", "Vue")):
        base = f"packages/{pkg}/"
        export = tree.data(base + "package.json")["exports"]["./*"]
        if export not in ("./src/*/index.tsx", "./src/*/index.ts"):
            raise ValueError(f"Animate UI 的 {pkg} 包导出规则已变更")
        suffix = export.split("*")[1]
        for path in sorted(tree.files):
            if not path.startswith(base + "src/primitives/") or not path.endswith(suffix):
                continue
            parts = path.removeprefix(base + "src/primitives/").removesuffix(suffix).split("/")
            if len(parts) == 1 and parts[0] in collections:
                continue
            family, slug = parts if len(parts) == 2 else ("animate", parts[0])
            docs = "apps/v2/content/docs/" + ("vue/" if pkg == "vue" else "") + "primitives/"
            group = family if family in {"radix-ui", "base-ui", "react-aria", "reka-ui"} else "animate-ui"
            stem = slug
            if family == "texts" and not slug.endswith("number"):
                stem += "-text"
            if family == "buttons" and slug != "button":
                stem += "-button"
            doc = docs + group + "/" + stem + ".mdx"
            meta = {}
            if doc in tree.files:
                head = tree.read(doc).split("\n---", 1)[0]
                meta = {k: v.strip("'\" ") for k, v in re.findall(r"^(title|description):\s*(.+)$", head, re.M)}
            family = {"base-ui": "base", "radix-ui": "radix"}.get(family, family)
            category, tags = _kind(family, slug)
            yield tree.item(f"primitives/{family}/{slug}", "v2 · " + framework, category, path, meta,
                            [*tags, framework, "Animate UI", group], deps=[pkg])


def extract(repo: str, root: Path):
    """按清单分仓解析，key 在仓内标识逻辑素材，label 标识其实现环境。"""
    aliases = {"DavidHDev/react-bits": "src/", "magicuidesign/magicui": "apps/www/",
               "imskyleen/animate-ui": "apps/v1/apps/www/"}
    tree = _Tree(Path(root), aliases.get(repo, ""))
    if repo == "DavidHDev/react-bits":
        yield from _react_bits(tree)
    elif repo in ("magicuidesign/magicui", "ibelick/motion-primitives"):
        yield from _components(tree, repo == "magicuidesign/magicui")
    elif repo == "paper-design/shaders":
        yield from _paper(tree)
    elif repo == "pqoqubbw/icons":
        yield from _pqoqubbw(tree)
    elif repo == "lucide-icons/lucide":
        yield from _lucide(tree)
    elif repo == "imskyleen/animate-ui":
        yield from _v2_registry(tree)
        yield from _v2_primitives(tree)
        yield from _v1_registry(tree)
    else:
        raise ValueError(f"动效适配器未登记 {repo}")
