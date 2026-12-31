"""将在线前端与公开数据合并到空目录，仅该目录会交给 GitHub Pages。"""
import argparse
from pathlib import Path
import json
import re
import shutil
import sys

HERE = Path(__file__).resolve().parent
PROJECT = HERE.parent
sys.path.insert(0, str(HERE))
import 在线封面
import 在线署名
import 导出在线索引
import 导出在线预览

# 仅启用净化后的原生标记和已逐文件核验的交互、着色器与时间轴。
# 其他可公开来源可用匹配的静态截图，许可变化的来源仅提供指向上游的记录。
LIVE = {
    "uiverse-io/galaxy", "markmead/hyperui", "lucide-icons/lucide",
    "pqoqubbw/icons", "paper-design/shaders", "ibelick/motion-primitives",
    "heygen-com/hyperframes",
}


def validate(site, out, stats):
    html = (out / "index.html").read_text("utf8")
    paths = re.findall(r'(?:href|src)="(/community/design/[^"]+)"', html)
    from urllib.parse import unquote
    if len(paths) < 3 or any(not (out / unquote(p.removeprefix("/community/design/"))).is_file() for p in paths):
        raise ValueError("前端文件与 Pages 路径不匹配")
    docs = json.loads((out / "索引/首页.json").read_bytes())
    if docs["stats"] != stats or not stats["total"] or not stats["previewable"]:
        raise ValueError("首页或预览为空")
    if any(not any(c["preview"] != "源码" for c in docs["sections"][section])
           for section in ("组件", "应用", "创意")):
        raise ValueError("有分区失去全部预览，保留上次站点")
    total = 0
    for file in site.rglob("*"):
        if file.is_symlink():
            raise ValueError("站点中不应有符号链接")
        if not file.is_file():
            continue
        ext = file.suffix
        if ext in {".js", ".css", ".svg"}:
            if file.parent != out / "assets":
                raise ValueError(file)
        elif ext == ".html":
            if file not in {site / "index.html", out / "index.html"}:
                raise ValueError(file)
        elif ext not in {".json", ".webp", ".txt"}:
            raise ValueError(file)
        total += file.stat().st_size
    if total >= 1_000_000_000:
        raise ValueError("站点超出 Pages 容量")
    print("已核对页面、静态资源和公开范围。站点字节数", total)


def build(root, site):
    site.mkdir(parents=True, exist_ok=True)
    if any(site.iterdir()):
        raise ValueError("请为本次构建提供一个空的站点输出目录")
    out = site / "design"
    shutil.copytree(PROJECT / "前端界面/dist", out)
    previews = 导出在线预览.export(root, out, LIVE)
    covers, poster_only = 在线封面.export(root, out, previews)
    stats = 导出在线索引.export(root, out, previews, covers, poster_only)
    在线署名.export(root, out, previews, covers)
    (site / "index.html").write_text(
        '<!doctype html><html lang="zh-CN"><meta charset="utf-8">'
        '<meta name="viewport" content="width=device-width,initial-scale=1">'
        '<meta http-equiv="refresh" content="0;url=./design/">'
        '<title>承影设计库</title><a href="./design/">进入承影设计库</a></html>', "utf8")
    validate(site, out, stats)
    print(f"{len(stats['repos'])} 个来源，{stats['total']} 项素材，{stats['previewable']} 项可视预览")
    print("素材分布", {p["name"]:p["count"] for p in stats["previews"]})


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--data", type=Path, default=PROJECT, help="干净构建的索引与预览目录")
    parser.add_argument("--output", type=Path, required=True, help="Pages 站点输出目录")
    args = parser.parse_args()
    build(args.data.resolve(strict=True), args.output.resolve())
