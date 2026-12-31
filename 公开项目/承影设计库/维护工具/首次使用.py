"""安装项目依赖并同步公开来源，成功后就可以离线使用。"""
from pathlib import Path
import shutil
import subprocess
import sys

ROOT = Path(__file__).resolve().parents[1]
SYNC = [sys.executable, "-I", "-B", "-X", "utf8", str(ROOT / "维护工具/同步.py")]
STYLE = ROOT / "素材适配器/样式"
LAB = ROOT / "预览工坊"


def install(folder):
    print("准备", folder.name, "所需依赖…", flush=True)
    subprocess.run([shutil.which("npm.cmd"), "ci", "--ignore-scripts", "--no-audit",
                    "--no-fund", "--cache", str(folder / "包缓存")], cwd=folder, check=True)


def main():
    if sys.version_info < (3, 10):
        sys.exit("请安装 Python 3.10 或更高版本。")
    for name in ("git", "node", "npm.cmd"):
        if not shutil.which(name):
            sys.exit("缺少 " + name + "，请安装 Git for Windows 和 Node.js 24（含 npm）。")
    if not (STYLE / "node_modules/tailwindcss/index.css").is_file():
        install(STYLE)
    print("同步 GitHub 来源并建立本地索引…", flush=True)
    subprocess.run(SYNC, cwd=ROOT, check=True)
    try:
        if not (LAB / "node_modules/esbuild/package.json").is_file():
            install(LAB)
        for filename in ("打包交互.mjs", "核定清单.mjs", "帧动画构建.mjs"):
            subprocess.run(["node", filename], cwd=LAB, check=True)
        subprocess.run(SYNC + ["--local"], cwd=ROOT, check=True)
    except (OSError, subprocess.CalledProcessError):
        print("基础索引已准备好。部分扩展预览构建失败，修复依赖后可重新运行首次使用。")
    print("已完成。下次直接打开承影设计库.exe。")


if __name__ == "__main__":
    try:
        main()
    except (OSError, subprocess.CalledProcessError) as err:
        sys.exit("请核对网络连接及使用说明中的运行环境。\n" + str(err))
