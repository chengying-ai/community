"""从当前快照、已核验的上游文件与所用 npm 包导出纯文本声明。"""
from __future__ import annotations

import hashlib
import json
import re
import sqlite3
from contextlib import closing
from pathlib import Path
from urllib.parse import quote


DOC = re.compile(r"(?:licen[cs]e|notice|credits|copyright|ofl)", re.I)
# 仅列站点和预览用到的运行库、构建注入代码与生成样式的工具。
PACKAGES = {
    "前端界面": ("react", "react-dom", "scheduler", "vite", "rolldown"),
    "预览工坊": ("react", "react-dom", "scheduler", "clsx", "tailwind-merge", "gsap",
             "motion", "motion-dom", "motion-utils", "framer-motion", "tslib"),
    "素材适配器/样式": ("tailwindcss", "@tailwindcss/forms", "@tailwindcss/typography",
                     "cssesc", "mini-svg-data-uri", "postcss-selector-parser", "util-deprecate"),
}
LINK_ONLY = {"csuyincs-creator/dawnui", "DavidHDev/react-bits", "imskyleen/animate-ui"}


def _read(base: Path, name: str, blob: str = "") -> str:
    path = (base / name).resolve(strict=True)
    if not path.is_relative_to(base.resolve()) or not path.is_file() or path.stat().st_size > 1024 * 1024:
        raise ValueError(f"声明文件路径或大小异常 {name}")
    raw = path.read_bytes()
    if blob:
        git_id = hashlib.sha1(b"blob %d\0" % len(raw) + raw, usedforsecurity=False).hexdigest()
        if git_id != blob:
            raise ValueError(f"声明文件与审核记录不匹配 {name}")
    return raw.decode("utf-8-sig").replace("\r\n", "\n").rstrip()


def _dependencies(root: Path, lines: list[str], register) -> None:
    for folder, packages in PACKAGES.items():
        base = root / folder / "node_modules"
        lines.append(f"\n{folder}")
        for name in packages:
            pkg = base / name
            info = json.loads(_read(pkg, "package.json"))
            if info["name"] != name:
                raise ValueError("依赖与包名不一致 " + name)
            texts = []
            for f in sorted(pkg.iterdir()):
                if f.is_file() and DOC.match(f.name):
                    texts.append(register(_read(pkg, f.name)))
            if name == "gsap":
                # npm 包只在运行库的首段声明中给出作者和许可地址。
                header = _read(pkg, "dist/gsap.min.js").partition("*/")[0]
                if not header.startswith("/*!") or "@license" not in header or len(header) > 2000:
                    raise ValueError("GSAP 声明格式变更")
                texts.append(register(header + "*/"))
            if not texts:
                raise ValueError("依赖缺少声明 " + name)
            version = info["version"]
            lines.append(f"{name} {version}　{info['license']}　{' '.join(texts)}")
            lines.append(f"https://www.npmjs.com/package/{name}/v/{version}")


def export(root: Path, out: Path, previews: dict[str, str], covers: set[str]) -> None:
    """只按发布页实际提供的变体统计，受限或许可变化的来源只列归属和链接。"""
    index = root / "素材索引"
    sid = (index / "当前.txt").read_text("utf8").strip()
    if not re.fullmatch("[0-9a-f]{24}", sid):
        raise ValueError("无效的索引版本")
    db_path = (index / "快照" / f"{sid}.sqlite3").resolve().as_uri()
    with closing(sqlite3.connect(db_path + "?mode=ro&immutable=1", uri=True)) as db:
        sources = {repo: json.loads(data) for repo, data in db.execute("SELECT repo,meta FROM sources ORDER BY repo")}
        variants = {vid: (repo, entry) for vid, repo, entry in db.execute("SELECT id,repo,entry FROM variants")}
    published = set(previews) | covers
    if published - variants.keys():
        raise ValueError("预览与当前索引不一致")

    documents = {}

    def register(text: str) -> str:
        return documents.setdefault(text, f"[{len(documents) + 1:03d}]")

    lines = [
        "承影设计库在线版 · 来源、修改说明与许可",
        "https://github.com/chengying-ai/community/tree/main/公开项目/承影设计库",
        "索引版本 " + sid,
        "",
        "感谢以下项目的作者、维护者与贡献者。素材归各自权利人所有，承影的代码许可不覆盖上游素材。",
        "本页按来源列出快照、作者、修改方式和许可原文。文末按编号提供相同声明的合并副本。",
        "本项目对公开预览做了分类整理、格式转换、缩放和封面选帧。部分内容仅提供静态截图。",
        "交互预览经净化或打包后在沙箱中运行，可能省略外链、字体、媒体及联网行为，或调整示例参数、配色与播放速度。",
        "品牌、媒体和第三方依赖须分别查看相关条款。收录不代表原作者参与或赞助本项目。",
        "",
        "承影设计库自研代码　" + register(_read(root, "LICENSE")),
        "",
        "一、上游来源",
    ]
    authors = []
    for repo, meta in sources.items():
        rev = meta["commit"]
        license = meta["license"]
        if not re.fullmatch(r"[\w.-]+/[\w.-]+", repo) or not re.fullmatch("[0-9a-f]{40}", rev):
            raise ValueError("来源或提交格式错误")
        base = root / "原始仓库" / repo.replace("/", "__") / "版本" / rev
        url = f"https://github.com/{repo}"
        lines += ["", repo, f"{url}/tree/{rev}", f"{license['attribution']}　{license['name']}　{license['group']}",
                  f"{url}/blob/{rev}/{quote(license['path'])}"]
        entries = [entry for vid, (owner, entry) in variants.items() if owner == repo and vid in published]
        if repo in LINK_ONLY or license["group"] != "宽松开源":
            if entries:
                raise ValueError("存在不应公开的预览 " + repo)
            lines.append("仅收录索引与上游链接，不发布此来源的预览或代码。")
            continue
        lines.append(f"本版提供 {len(entries):,} 个实现的预览或截图。")
        for proof in license["evidence"]:
            name = proof["path"]
            # README、示例代码与服务条款留在原仓库，不当作可分发的许可原文。
            if name != license["path"] and (not DOC.search(Path(name).name) or Path(name).suffix.lower() in {".mdx", ".tsx"}):
                continue
            ref = register(_read(base, name, proof["sha"]))
            lines.append(f"  {name}　{ref}")
        if repo == "uiverse-io/galaxy":
            for entry in sorted(entries):
                user = Path(entry).stem.rsplit("_", 1)[0]
                authors.append(f"{user}　{entry}")

    lines += ["", "二、Uiverse.io Galaxy 预览作者与原仓库文件", *authors, "", "三、站点及预览软件依赖"]
    _dependencies(root, lines, register)
    lines += ["", "四、许可与归属声明原文"]
    for text, ref in documents.items():
        lines += ["", ref, text]
    result = "\n".join(lines) + "\n"
    if any(str(path.resolve()) in result for path in (root, out)) or re.search(r"[A-Za-z]:\\|/home/runner/|\x00", result):
        raise ValueError("声明含本机路径或异常字符")
    out.mkdir(exist_ok=True, parents=True)
    (out / "来源声明.txt").write_bytes(result.encode("utf8"))
