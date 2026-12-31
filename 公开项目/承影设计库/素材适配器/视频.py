"""读取五个视频库的公开 registry，不执行 TypeScript、模板或安装脚本。

以 registry 的逻辑名称作为键。模板的子场景、预设、测试、示范页和公用
工具只作为必要依赖或原始参考，不另算素材。依赖 URL 只作为字符串保留。
"""
from pathlib import Path, PurePosixPath
import json
import re


_HF = "heygen-com/hyperframes"
_REMOCN = "Remocn/remocn"
_SNAP = "shadcn-labs/snapcn"
_ONDA = "degueba/onda"
_RUI = "riaz37/remotion-ui"
_MANIFESTS = {
    _HF: ("registry/registry.json",),
    _REMOCN: ("registry-artifacts/registry.json",),
    _SNAP: ("registry/snap-cn/registry.json", "registry/snap-cn-ui/registry.json"),
    _ONDA: ("registry/registry.json",),
    _RUI: ("apps/web/registry.json",),
}
_LABELS = {
    "example": "示例", "block": "区块", "component": "组件",
    "ui": "基础动效", "scene": "场景", "composition": "合成",
    "template": "模板", "transition": "转场", "icon": "动态图标",
}
# 先用上游文档分组；标题和描述中的关键词只用来补充检索别名。
_TOPICS = {
    "typography": "文字", "numbers": "数字", "product-scenes": "产品演示",
    "transitions": "转场", "logo-stings": "标志动画", "ui": "界面",
    "ui-blocks": "界面", "captions": "字幕", "motion-graphics": "动态图形",
    "shaders": "着色器", "social": "社交媒体", "graphic-looks": "画面风格",
    "effects": "特效", "media": "媒体", "filters": "滤镜", "camera": "镜头",
    "ai": "AI", "templates": "模板", "layout": "布局", "compositions": "合成",
    "text": "文字", "scenes": "场景", "ai-input": "AI 输入", "screens": "界面",
    "logos": "标志动画", "cursor": "光标", "layouts-and-cards": "布局卡片",
    "text-effects": "文字", "motion": "基础动效", "charts": "图表",
    "audio": "音频可视化", "paths-and-shapes": "路径图形", "backgrounds": "背景",
    "maps-and-devices": "地图与设备", "ui-flows": "界面", "code-and-terminal": "代码",
    "creator": "创作者", "3d": "三维", "ai-composers": "AI 输入", "entrances": "入场",
    "data": "图表", "graphics": "图形", "atmosphere": "氛围", "cinematic": "镜头",
    "interface": "界面",
}


def _docs(repo, root):
    if repo not in {_REMOCN, _SNAP, _RUI}:
        return {}
    folder = root / ("apps/web/content/docs/components" if repo == _RUI else "content/docs")
    result = {}
    for page in sorted(folder.rglob("*.mdx")):
        section = page.relative_to(folder).parts[0].strip("()")
        if section in _TOPICS:
            slug = page.parent.name if page.stem == "index" else page.stem
            result.setdefault(slug, []).append(section)
    return result


_FUNCTIONS = {
    "转场": r"transitions?|wipe|morph|dissolve|match cut|cross fade|iris|whip pan",
    "入场": r"entrances?|reveal|appear|pop in|fade in|slide in|intro",
    "退场": r"exits?|outro|fade out|slide out|disappear",
    "字幕": r"captions?|subtitles?|lower third|lt|lyrics?|karaoke",
    "文字": r"text|titles?|headline|typing|type|typewriter|letters?|word[s]?|typography|characters?|font",
    "图表": r"charts?|bars?|stats?|progress|graphs?|data|diagram|count up|counter|metrics?|plots?",
    "图标": r"icons?|logos?|wordmark|brand",
    "背景": r"backgrounds?|gradients?|mesh|aurora|bg|starfield|noise|atmosphere|shader",
    "粒子": r"particles?|confetti|sparkles?|dust|snow|grain",
    "光效": r"light|glow|flare|glitch|bloom|neon|prism|lens",
    "镜头": r"camera|pan|zoom|shake|rack focus|cinematic|parallax|dolly",
    "对话": r"chat|messages?|thread|answer|prompt|chatgpt|typing|reply",
    "界面": r"ui|interface|browser|dashboard|cursor|window|devices?|notification|input|click|hover",
    "卡片": r"cards?|panel|badge|carousel|tile",
    "按钮": r"buttons?|cta|toggle",
    "轮播": r"carousel|slider|gallery|slideshow",
    "地图": r"map|globe|flight",
    "音频可视化": r"audio|waveform|beat|visualizer|audiogram",
    "三维": r"3d|orbit|extrude|cube|sphere",
    "社交媒体": r"social|tiktok|instagram|youtube|reel",
    "代码": r"code|terminal|syntax",
}
_RULES = [(zh, re.compile(r"\b(?:" + pattern + r")\b")) for zh, pattern in _FUNCTIONS.items()]


def _unique(values):
    return list(dict.fromkeys(v.strip() for v in values if isinstance(v, str) and v.strip()))


def _file(root, relative):
    # Git 快照只包含常规文件。读取前另行拒绝 Windows 驱动器、绝对路径与目录穿越。
    if not isinstance(relative, str) or re.search(r"[:\\\x00]", relative) or any(
        part in ("", ".", "..") or part.endswith((" ", ".")) for part in relative.split("/")
    ):
        raise ValueError(f"非法 registry 路径 {relative!r}")
    return root / relative


def _read(root, path):
    return json.loads(_file(root, path).read_text(encoding="utf-8-sig"))


def _free(item):
    meta = item.get("meta") or {}
    return all(str(src.get("access", "free")).lower() in ("free", "public", "open")
               and not any(src.get(k) is True for k in ("pro", "paid", "premium", "private"))
               for src in (item, meta))


def _entries(repo, root):
    for manifest in _MANIFESTS[repo]:
        items = _read(root, manifest)["items"]
        if repo == _ONDA:
            # Onda 不将共享库计入总表，安装包用 lib-* 引用它们。
            for part in sorted((root / "registry/r").glob("lib-*.json")):
                library = _read(root, "registry/r/" + part.name)
                if library["type"] == "registry:lib":
                    items.append(library)
        for item in items:
            if not _free(item):
                continue
            name = item["name"]
            if not re.fullmatch(r"[a-zA-Z0-9][a-zA-Z0-9._-]*", name):
                raise ValueError(f"非法组件名 {name!r}")
            kind = item["type"].split(":")[-1]
            prefix = ""
            if repo == _HF:
                if kind not in {"component", "block", "example"}:
                    continue
                prefix = f"registry/{kind}s/{name}/"
                item = _read(root, prefix + "registry-item.json")
            elif repo == _ONDA and kind != "lib":
                # 总表只有标题与类别。完整文件列表在单项的安装清单中。
                item = {**item, **_read(root, f"registry/r/{name}.json")}
                if "transitions" in item.get("categories", ()):
                    kind = "transition"
                folder = "transitions" if kind == "transition" else "components"
                meta = _read(root, f"registry/{folder}/{name}/{name}.meta.json")
                item["tags"] = meta.get("tags", [])
            elif repo == _SNAP:
                prefix = str(PurePosixPath(manifest).parent) + "/"
            elif repo == _RUI:
                prefix = "apps/web/"
            if not _free(item):
                continue
            if name != item["name"]:
                raise ValueError(f"清单名称冲突 {name} / {item['name']}")
            paths = [prefix + f["path"] for f in item["files"]
                     if not f["path"].endswith((".meta.json", ".md", ".mdx"))]
            if any(re.search(r"(?:^|/)(?:\.private|snap-cn-pro|remocn-pro|pro)/", p)
                   for p in paths):
                continue
            first = paths[0] if paths else ""
            if kind in ("lib", "hook"):
                pass
            elif "/remocn-icons/" in first:
                kind = "icon"
            elif "/remocn-templates/" in first:
                kind = "template"
            elif "/compositions/" in first and repo == _RUI:
                kind = "composition"
            elif "/scenes/" in first:
                kind = "scene"
            files, missing = [], []
            for rel in paths:
                if _file(root, rel).is_file():
                    files.append(rel)
                else:
                    missing.append(rel)
            yield name, (item, kind, files, missing)


def _dependencies(catalog, name):
    """合并同库传递依赖；循环引用只取一次，不访问任何外部服务。"""
    visited = set()
    todo = [name]
    files, deps = [], []
    while todo:
        key = todo.pop()
        if key in visited:
            continue
        visited.add(key)
        item, _, included, missing = catalog[key]
        files.extend(included)
        deps.extend(item.get("dependencies", []))
        deps.extend(f"缺失资源 · {p}" for p in missing)
        for dependency in item.get("registryDependencies", []):
            deps.append(dependency)
            local = dependency.removeprefix("@remocn/").removeprefix("https://snapcn.dev/r/").removesuffix(".json")
            if local in catalog:
                todo.append(local)
    return _unique(files), _unique(deps)


def extract(repo: str, root: Path):
    root = Path(root)
    sections = _docs(repo, root)
    catalog = {}
    for key, record in _entries(repo, root):
        if key in catalog:
            raise ValueError(f"{repo} 出现重名素材 {key}，请复核")
        catalog[key] = record
    for key, (item, kind, source_files, _) in catalog.items():
        if kind not in _LABELS:
            continue
        entries = [p for p in source_files if p.endswith(".html" if repo == _HF else ".tsx")]
        if not entries:
            # 此区块唯一的 HTML 内嵌来源未确认的 PNG，取源清单已单独注明。
            if repo == _HF and key == "ui-3d-reveal":
                continue
            raise ValueError(f"{repo} / {key} 缺少实现入口，请核对原始清单与排除记录")
        preferred = ("index.html", key + ".html") if repo == _HF else ("index.tsx",)
        entry = next((p for p in entries if p.split("/")[-1] in preferred), entries[0])
        files, deps = _dependencies(catalog, key)
        engine = "HyperFrames" if repo == _HF else "Remotion"
        if repo == _HF:
            source = (root / entry).read_text("utf-8-sig")
            if re.search(r"data:(?:image|video|audio)/[^,;]+;base64,", source, re.I):
                continue
            engines = re.findall(r'<script\b[^>]*\bsrc=["\']([^"\']+)["\']', source, re.I)
            deps = _unique([*deps, *engines, *(["GSAP"] if "gsap." in source else [])])
        title = item.get("title") or key.replace("-", " ").title()
        description = item.get("description") or ""
        groups = _unique([*sections.get(key, []), *item.get("categories", [])])
        topics = _unique([*groups, *item.get("tags", [])])
        haystack = re.sub("[^a-z0-9]+", " ", " ".join([key, title, *topics]).lower())
        functions = [_TOPICS[g] for g in groups if g in _TOPICS]
        functions.extend(zh for zh, rule in _RULES if rule.search(haystack))
        label = _LABELS[kind]
        if kind == "transition":
            functions.insert(0, "转场")
        if not functions:
            functions = [zh for zh, rule in _RULES if rule.search(description.lower())][:2]
        yield {
            "key": key, "label": f"{engine} · {label}",
            "title": title, "description": description,
            "category": "视频动效", "tags": _unique([*functions, label, engine, *topics]),
            "entry": entry, "files": _unique([entry, *files]), "dependencies": deps,
        }
