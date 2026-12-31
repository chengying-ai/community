"""按实现 ID、内容摘要和当前许可选择本机审核过的 WebP，禁止分发私人预览包。"""
import argparse
from contextlib import closing
import json
from pathlib import Path
import re
import sqlite3
from zipfile import ZIP_DEFLATED, ZIP_STORED, ZipFile, ZipInfo

PROJECT = Path(__file__).resolve().parents[1]
# 新来源需单独核对。图像仅用作代表实现的预览，使用条件仍以来源为准。
LIBRARIES = {
    "shadcn-ui/ui": "基础组件", "uiverse-io/galaxy": "社区动效",
    "markmead/hyperui": "网页布局", "cosscom/ui": "界面与应用",
    "kokonut-labs/kokonutui": "输入交互", "magicuidesign/magicui": "创意组件",
    "ibelick/motion-primitives": "微动效", "paper-design/shaders": "着色器",
    "pqoqubbw/icons": "动态图标", "lucide-icons/lucide": "线性图标",
    "heygen-com/hyperframes": "帧动画", "Remocn/remocn": "视频模板",
    "shadcn-labs/snapcn": "演示组件", "degueba/onda": "转场",
    "riaz37/remotion-ui": "视频界面",
}


def database(root):
    folder = root / "素材索引"
    active = (folder / "当前.txt").read_text("utf8").strip()
    if not re.fullmatch("[0-9a-f]{24}", active):
        raise ValueError("快照编号错误")
    return sqlite3.connect((folder / "快照" / (active + ".sqlite3")).as_uri() + "?mode=ro", uri=True)


def webp(data):
    return (16 <= len(data) < 500000 and data[:4] == b"RIFF" and data[8:12] == b"WEBP"
            and int.from_bytes(data[4:8], "little") + 8 == len(data))


def notice(root, sources, repo):
    output = ["承影设计库 · 界面预览", "原实现经离线适配、画面取样及缩放生成 WebP。"
              "文件名为实现编号，封面清单按编号记录原文件路径和版本摘要。"
              "使用时保留作者、来源及许可，示例中的品牌不属于承影。"]
    if repo == "uiverse-io/galaxy":
        output.append("作者为每个原文件名中最后一个下划线之前的标识。")
    for key in [repo] + (["lucide-icons/lucide"] if repo in {"pqoqubbw/icons", "Remocn/remocn"} else []):
        source = sources[key]
        license = source["license"]
        output.extend([f'https://github.com/{key}/tree/{source["commit"]}', license["attribution"]])
        base = root / "原始仓库" / key.replace("/", "__") / "版本" / source["commit"]
        seen = set()
        for item in license["evidence"]:
            path = item["path"]
            if path != license["path"] and (not re.search("licen[cs]e|notice|ofl|credits", Path(path).name, re.I) or Path(path).suffix.lower() in {".mdx", ".tsx"}):
                continue
            file = (base / path).resolve(strict=True)
            if not file.is_relative_to(base):
                raise ValueError(path)
            content = file.read_text("utf8")
            if content not in seen:
                output.extend([path, content])
                seen.add(content)
    return "\n\n".join(output)


def archive(root):
    """维护者手工运行。仅从已有的审核库取出匹配当前版本的代表画面。"""
    covers = root / "预览缓存/封面"
    versions = json.loads((covers / "版本.json").read_text("utf8"))
    target = PROJECT / "在线版/封面"
    target.mkdir(parents=True, exist_ok=True)
    with closing(database(root)) as db:
        sources = {r: json.loads(m) for r,m in db.execute("SELECT repo,meta FROM sources")}
        for repo, name in LIBRARIES.items():
            if sources[repo]["license"]["group"] != "宽松开源":
                continue
            entries = {}
            with ZipFile(target / (name + ".zip"), "w") as z:
                rows = db.execute("""SELECT v.id,v.hash,v.entry FROM variants v JOIN items i
                    ON v.asset=i.id AND json_extract(i.card,'$.variant')=v.id
                    WHERE v.repo=? AND v.policy='宽松开源' AND v.preview!='源码' ORDER BY v.id""", [repo])
                for vid, digest, path in rows:
                    if versions.get(vid) != digest or not re.fullmatch("[0-9a-f]{24}", vid):
                        continue
                    data = (covers / (vid + ".webp")).read_bytes()
                    if not webp(data):
                        raise ValueError(vid)
                    entries[vid] = (digest, path)
                    z.writestr(ZipInfo(vid + ".webp"), data, ZIP_STORED)
                meta = dict(repo=repo, commit=sources[repo]["commit"], items=entries)
                z.writestr(ZipInfo("封面清单.json"), json.dumps(meta, ensure_ascii=False), ZIP_DEFLATED)
                z.writestr(ZipInfo("来源与许可.txt"), notice(root, sources, repo), ZIP_DEFLATED)
            print(name, len(entries), flush=True)


def export(root, out, previews):
    target = out / "封面"
    target.mkdir()
    covers = set()
    with closing(database(root)) as db:
        rows = db.execute("SELECT id,repo,hash,entry FROM variants WHERE policy='宽松开源'")
        valid = {vid: (repo,digest,path) for vid,repo,digest,path in rows}
    for repo, name in LIBRARIES.items():
        with ZipFile(PROJECT / "在线版/封面" / (name + ".zip")) as z:
            meta = json.loads(z.read("封面清单.json"))
            if meta["repo"] != repo:
                raise ValueError(name)
            for vid, (digest,path) in meta["items"].items():
                if not re.fullmatch("[0-9a-f]{24}", vid) or valid.get(vid) != (repo,digest,path):
                    continue
                img = z.read(vid + ".webp")
                if not webp(img):
                    raise ValueError(vid)
                (target / (vid + ".webp")).write_bytes(img)
                covers.add(vid)
    poster_only = covers - previews.keys()
    previews.update(dict.fromkeys(poster_only, "静态"))
    print(f"已匹配 {len(covers)} 张封面，其中 {len(poster_only)} 项仅提供静态画面")
    return covers, poster_only


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--archive", type=Path, required=True, help="含已审核的封面及版本清单的设计库目录")
    archive(parser.parse_args().archive.resolve(strict=True))
