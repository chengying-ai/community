"""在独立的构建目录同步全部来源，生成供在线版导出的 SQLite 快照。

先安装本项目锁定的样式、预览依赖，编译 design-library 命令行程序。
任一步失败都退出，发布工作流只在本步骤成功后才导出并替换站点。
"""
from contextlib import closing
import json
import os
from pathlib import Path
import re
import sqlite3
import subprocess
import sys


ROOT = Path(__file__).resolve().parent.parent
INDEX = ROOT / "素材索引"
PYTHON = [sys.executable, "-I", "-B", "-X", "utf8"]


def engine():
    filename = "design-library.exe" if os.name == "nt" else "design-library"
    binary = ROOT / "核心引擎/target/release" / filename
    if not binary.is_file() and os.name == "nt":
        binary = ROOT / "设计库.exe"
    if not binary.is_file():
        raise FileNotFoundError("请先在核心引擎执行 cargo build --locked --release --bin design-library")
    return binary


def run(title, *command):
    print(f"【{title}】", flush=True)
    subprocess.run(command, cwd=ROOT, check=True)


def verify():
    snapshot = (INDEX / "当前.txt").read_text("utf8").strip()
    if not re.fullmatch("[0-9a-f]{24}", snapshot):
        raise ValueError("无效快照编号")
    path = INDEX / "快照" / (snapshot + ".sqlite3")
    repos = json.loads((ROOT / "维护工具/取源清单.json").read_text("utf8"))
    manifest = json.loads((INDEX / "导入.json").read_text("utf8"))
    with closing(sqlite3.connect(path.as_uri() + "?mode=ro&immutable=1", uri=True)) as db:
        sources = {repo: json.loads(meta) for repo, meta in db.execute("SELECT repo,meta FROM sources")}
        if sources != {row["repo"]: row for row in manifest} or set(sources) != set(repos):
            raise ValueError("快照来源或提交与取源清单、导入清单不一致")
        counts = dict(db.execute("SELECT repo,COUNT(*) FROM variants GROUP BY repo"))
        if not counts or set(counts) != set(repos):
            raise ValueError("快照未覆盖全部来源")
        summary = json.loads(db.execute("SELECT v FROM metadata WHERE k='summary'").fetchone()[0])
        total = db.execute("SELECT COUNT(*) FROM items").fetchone()[0]
        previews = db.execute("SELECT COUNT(*) FROM render").fetchone()[0]
        if (not total or not previews or summary["snapshot"] != snapshot
                or summary["total"] != total or summary["variants"] != sum(counts.values())):
            raise ValueError("快照为空或数据统计不一致")
    print(f"快照 {snapshot} 已验证，共 {len(repos)} 个来源，{total} 项素材，{sum(counts.values())} 个实现。")


def main():
    cli = engine()
    run("同步公开来源", *PYTHON, "维护工具/取源.py")
    run("编译本地样式", "node", "素材适配器/样式/编译.mjs")
    for name in ("打包交互", "核定清单", "帧动画构建"):
        run(name, "node", f"预览工坊/{name}.mjs")
    run("汇编素材和许可", *PYTHON, "素材适配器/汇编.py")
    run("生成索引", cli, "index")
    verify()


if __name__ == "__main__":
    main()
