"""承影外脑搭建指南 · 单人、小批量的本地文字练习。使用 Python 3.10+ 标准库。"""
from __future__ import annotations

import argparse
import hashlib
import json
import os
import re
import stat
import sys
from datetime import date
from pathlib import Path
from tempfile import NamedTemporaryFile

FORMAT = "承影文字库-1"
MANIFEST = "来源清单.json"
INDEX = "索引.md"
FOLDERS = ("原件", "知识", "记录")
ROLES = ("本人", "他人", "助手", "工具", "转述", "未知")
GROUPS = ("普通", "专查", "留样")
LIMIT = 8 * 1024 * 1024


def require(ok, message):
    if not ok:
        raise ValueError(message)


def check_path(path: Path):
    """不沿符号链接或 Windows 联接读写资料。"""
    for p in (*reversed(path.parents), path):
        try:
            info = p.lstat()
        except FileNotFoundError:
            continue
        require(not stat.S_ISLNK(info.st_mode)
                and not (getattr(info, "st_file_attributes", 0) & stat.FILE_ATTRIBUTE_REPARSE_POINT),
                f"请改用实体路径，检测到链接或重解析点 {p}")


def location(arg):
    path = Path(arg).expanduser().absolute()
    check_path(path)
    return path.resolve(strict=False)


def outside_project(root):
    skill = Path(__file__).resolve().parents[1]
    require(not root.is_relative_to(skill), "请把资料库建在技能目录之外")
    for p in (root, *root.parents):
        require(not (p / ".git").exists() and not (p / "chengying-brain-builder" / "SKILL.md").exists(),
                "请把资料库建在项目和 Git 仓库之外")


def write_text(path, text):
    """单文件替换，避免把写了一半的清单当成完整版本。"""
    check_path(path)
    with NamedTemporaryFile(dir=path.parent, prefix="待写入-", delete=False) as f:
        f.write(text.encode("utf-8"))
    os.replace(f.name, path)


def digest(data):
    return hashlib.sha256(data).hexdigest()


def read_text_file(path):
    check_path(path)
    require(path.is_file() and path.suffix in (".md", ".txt"), "只支持普通 .md 或 .txt 文件")
    require(path.stat().st_size <= LIMIT, "单份文字请控制在 8 MiB 以内")
    data = path.read_bytes()
    require(b"\0" not in data and data.decode("utf-8-sig").strip(), "请提供非空 UTF-8 文字")
    return data


def valid_date(value):
    try:
        return isinstance(value, str) and date.fromisoformat(value).isoformat() == value
    except ValueError:
        return False


def validate(row, earlier):
    keys = {"编号", "角色", "发生", "获知", "分区", "修订自", "后缀", "校验值"}
    require(isinstance(row, dict) and row.keys() == keys and all(isinstance(v, str) for v in row.values()),
            "来源记录的字段不完整或格式有误")
    code = row["编号"]
    require(re.fullmatch(r"[\u4e00-\u9fffA-Za-z0-9][\u4e00-\u9fffA-Za-z0-9_-]{0,63}", code)
            and not re.fullmatch(r"CON|PRN|AUX|NUL|COM\d|LPT\d", code, re.I),
            "编号限 1 至 64 位汉字、字母、数字、连字符、下划线，首位为汉字或字母数字，避开设备名")
    require(all(code.lower() != k.lower() for k in earlier), f"编号重复或仅大小写不同 {code}")
    require(row["角色"] in ROLES and row["分区"] in GROUPS, "角色或分区有误")
    require(valid_date(row["获知"]) and (row["发生"] == "未知" or valid_date(row["发生"])),
            "日期请用 YYYY-MM-DD")
    require(row["后缀"] in (".md", ".txt") and re.fullmatch("[a-f0-9]{64}", row["校验值"]),
            "后缀或校验值有误")
    old = row["修订自"]
    if old:
        require(old in earlier and earlier[old]["分区"] == row["分区"]
                and earlier[old]["获知"] <= row["获知"], "修订须指向同分区的已知旧编号，获知日不能提前")


def relative(row):
    return "原件/" + row["编号"] + row["后缀"]


def original(root, row):
    data = read_text_file(root / relative(row))
    require(digest(data) == row["校验值"], f"原件与清单不符 {row['编号']}")
    return data


def load(root):
    outside_project(root)
    for name in FOLDERS:
        check_path(root / name)
        require((root / name).is_dir(), f"缺少目录 {name}")
    path = root / MANIFEST
    check_path(path)
    obj = json.loads(path.read_text(encoding="utf-8"))
    require(isinstance(obj, dict) and obj.get("格式") == FORMAT and isinstance(obj.get("来源"), list),
            "无法识别这份来源清单")
    records = {}
    for row in obj["来源"]:
        validate(row, records)
        records[row["编号"]] = row
    return records


def make_index(records):
    lines = ["# 普通来源索引", "", "按获知日排列。更正另列，引用前请读原文。此页可重建，手写结论放在知识目录。", ""]
    for r in sorted(records.values(), key=lambda x: x["获知"]):
        if r["分区"] == "普通":
            extra = " · 修订自 " + r["修订自"] if r["修订自"] else ""
            lines.append(f"- {r['获知']} · {r['角色']} · [{r['编号']}]({relative(r)}){extra}")
    return "\n".join(lines) + "\n"


def save(root, records):
    obj = {"格式": FORMAT, "来源": list(records.values())}
    write_text(root / MANIFEST, json.dumps(obj, ensure_ascii=False, indent=2) + "\n")
    write_text(root / INDEX, make_index(records))


def create(root):
    outside_project(root)
    require(root.parent.is_dir(), "请先准备好存放资料库的上级目录")
    require(not root.exists(), "目标已存在。请给一个新目录名，旧目录不会被覆盖")
    require(not any((p / MANIFEST).exists() for p in root.parents), "请将两个库分开放置")
    root.mkdir()
    for name in FOLDERS:
        (root / name).mkdir()
    save(root, {})


def check_sources(root, records):
    files = {p.name for p in (root / "原件").iterdir()}
    expected = {r["编号"] + r["后缀"] for r in records.values()}
    require(files == expected, "原件目录与清单不一致。请先对照上次清单检查漏件或中断写入")
    for row in records.values():
        original(root, row)


def verify(root, rebuild=False):
    records = load(root)
    check_sources(root, records)
    check_path(root / INDEX)
    if rebuild:
        write_text(root / INDEX, make_index(records))
    require((root / INDEX).read_text(encoding="utf-8") == make_index(records),
            "普通索引不符。先保存人工改动，再运行重建索引")
    unique = len({r["校验值"] for r in records.values()})
    print(f"原件与普通索引核验通过。{len(records)} 条登记，{unique} 份不同内容。")
    return records


def add(root, code, data, ext, role, known, event="未知", group="普通", old=""):
    records = load(root)
    check_sources(root, records)
    row = {"编号": code, "角色": role, "获知": known, "发生": event, "分区": group,
           "修订自": old, "后缀": ext, "校验值": digest(data)}
    if code in records:
        require(records[code] == row, "同编号已有其他内容或元数据。请用新编号，必要时加 --修订自")
        print(f"已有相同记录，跳过 {code}")
        return
    validate(row, records)
    check_path(root / INDEX)
    require((root / INDEX).read_text(encoding="utf-8") == make_index(records), "普通索引有变化，请先核验")
    with (root / relative(row)).open("xb") as f:
        f.write(data)
    records[code] = row
    save(root, records)
    print(f"已收录 {code}")


def search(root, term, cutoff, specific):
    require(term.strip(), "请输入有辨识度的短语")
    require(valid_date(cutoff), "截至日期请用 YYYY-MM-DD")
    records = load(root)
    group = "专查" if specific else "普通"
    visible = [r for r in records.values() if r["分区"] == group and r["获知"] <= cutoff]
    hits = 0
    seen = {}
    for r in sorted(visible, key=lambda x: x["获知"]):
        if specific and specific != r["编号"]:
            continue
        lines = original(root, r).decode("utf-8-sig").splitlines()
        later = [n["编号"] for n in visible if n["修订自"] == r["编号"] and not specific]
        first = seen.setdefault(r["校验值"], r["编号"])
        duplicate = f" · 与 {first} 内容相同" if first != r["编号"] else ""
        for i, line in enumerate(lines, 1):
            if term.casefold() in line.casefold():
                link = " · 另查修订 " + "、".join(later) if later else ""
                print(f"{relative(r)} 第{i}行 · {r['角色']} · 发生 {r['发生']} · 获知 {r['获知']}{link}{duplicate}")
                print("  " + line)
                hits += 1
    if not hits:
        print("所选范围内没有匹配行。可换用更短的连续词组核对。")


def restore(root, target):
    """仅复制本工具的清单、原件、知识和记录，重新生成索引。"""
    records = load(root)
    check_sources(root, records)
    require(not target.is_relative_to(root), "还原目标须在源库之外")
    extras = []
    for name in ("知识", "记录"):
        for path in (root / name).iterdir():
            read_text_file(path)
            extras.append(path.relative_to(root))
    require({p.name for p in root.iterdir()} <= {*FOLDERS, MANIFEST, INDEX}, "有额外文件，请另行核实后再还原")
    create(target)
    for r in records.values():
        (target / relative(r)).write_bytes(original(root, r))
    for rel in extras:
        (target / rel).write_bytes(read_text_file(root / rel))
    save(target, records)
    require(verify(target) == load(root), "还原期间来源清单发生变化，请重新取一致副本")
    for rel in extras:
        require((target / rel).read_bytes() == read_text_file(root / rel), f"还原后文字变化 {rel}")
    print(f"已从所给副本还原，另核对 {len(extras)} 份知识与记录。请在新目录复查原问题。")



def demo(root):
    create(root)
    # 全部材料均为虚构。发生日是记录中所述决定或建议发生的日期。
    entries = [
        ("初案", "本人", "01", "01", "普通", "",
         "观星夜初案\n6 月 14 日晚先定在屋顶。我负责画星图，望远镜由器材组准备。\n"),
        ("建议", "助手", "02", "02", "普通", "",
         "观星夜可以改去操场，以后每次也都在操场办，省得搬器材。\n"),
        ("更正", "本人", "03", "05", "普通", "初案",
         "6 月 3 日场地组才确定屋顶要检修。\n这次观星夜改到操场。只改这一次，下回场地还没定。\n"),
        ("副本", "本人", "03", "06", "普通", "",
         "6 月 3 日场地组才确定屋顶要检修。\n这次观星夜改到操场。只改这一次，下回场地还没定。\n"),
        ("联络", "他人", "06", "06", "专查", "", "道具箱贴着蓝月亮。\n"),
        ("留题", "他人", "07", "07", "留样", "", "用橙色风车做集合标志。\n"),
    ]
    for code, role, event, known, group, old, message in entries:
        add(root, code, message.encode(), ".md", role, "2025-06-" + known,
            "2025-06-" + event, group, old)
    write_text(root / "知识/观星夜.md", (
        "# 观星夜 · 虚构练习\n\n"
        "6 月 14 日这场改在操场。因为屋顶检修，只确认这一次改场地，下次地点待定。"
        "见[本人更正](../原件/更正.md)，[重复导出](../原件/副本.md)只计一次。\n\n"
        "截至 6 月 4 日，库里只有[初案](../原件/初案.md)和[助手建议](../原件/建议.md)。"
        "6 月 3 日形成的变更到 5 日才收悉。不能据此推断本人 4 日一定不知情。\n\n"
        "初案分配了画星图的任务，是否交付还需查作品。缺少现场记录，实际举办情况未知。\n"))
    write_text(root / "记录/批次.md", (
        "# 观星夜练习\n\n全为虚构。普通 4 条，专查 1 条，留样 1 条。"
        "6 月 5 日收悉更正，6 日取得重复导出。联络材料和留样不进入普通索引。\n"))
    verify(root)
    print("先查 观星夜 --截至 2025-06-04，试答后再打开 知识/观星夜.md 对照原件。")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    commands = parser.add_subparsers(dest="action", required=True)
    for name, help_text in (
        ("建库", "新建空的本地文字库"), ("演示", "在新目录生成虚构练习"),
        ("收录", "收录一份 UTF-8 文件"), ("查", "按获知日期逐行查短语"),
        ("核验", "检查全部已登记原件和普通索引"), ("重建索引", "核对全部原件后重新生成普通索引"),
        ("还原", "用指定的完整副本在新目录还原文字库"),
    ):
        sub = commands.add_parser(name, help=help_text)
        sub.add_argument("root", metavar="库目录")
        if name == "收录":
            sub.add_argument("file", metavar="文件")
            sub.add_argument("--编号", required=True)
            sub.add_argument("--角色", required=True, choices=ROLES)
            sub.add_argument("--获知", required=True, help="可用于回查的首日 YYYY-MM-DD")
            sub.add_argument("--发生", default="未知")
            sub.add_argument("--分区", default="普通", choices=GROUPS)
            sub.add_argument("--修订自", default="")
        if name == "查":
            sub.add_argument("term", metavar="短语")
            sub.add_argument("--截至", default="9999-12-31")
            sub.add_argument("--专查", metavar="编号", help="仅查该条专查材料")
        if name == "还原":
            sub.add_argument("target", metavar="新目录")
    args = parser.parse_args()
    root = location(args.root)
    if args.action == "建库":
        create(root)
        print("已建空库。请先收录一份可独立核对的文字。")
    elif args.action == "演示":
        demo(root)
    elif args.action == "收录":
        path = location(args.file)
        require(not path.is_relative_to(root), "输入应来自库外，避免将整理结果当作新证据")
        add(root, args.编号, read_text_file(path), path.suffix, args.角色,
            args.获知, args.发生, args.分区, args.修订自)
    elif args.action == "查":
        search(root, args.term, args.截至, args.专查)
    elif args.action == "还原":
        restore(root, location(args.target))
    else:
        verify(root, args.action == "重建索引")


if __name__ == "__main__":
    try:
        main()
    except (OSError, ValueError) as exc:
        sys.exit(f"未完成。{exc}")
