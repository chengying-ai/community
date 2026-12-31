"""设计库同步入口。只读旧快照，所有步骤通过后才提交本轮状态。"""
import argparse
import hashlib
import json
import os
import re
import sqlite3
import subprocess
import sys
import time
from collections import defaultdict
from contextlib import contextmanager, closing
from datetime import datetime
from pathlib import Path

TOOLS = Path(__file__).resolve().parent
ROOT = TOOLS.parent
INDEX = ROOT / "素材索引"
SNAPS = INDEX / "快照"
CURRENT = INDEX / "当前.txt"
IMPORT = INDEX / "导入.json"
STATE = INDEX / "同步状态.json"
JOURNAL = INDEX / "同步事务.json"
PROGRESS = INDEX / "同步进度.json"
CONFIG = TOOLS / "同步设置.json"
REPORT = ROOT / "同步与质检报告"
PY = [sys.executable, "-I", "-B", "-X", "utf8"]
HEX = re.compile("[0-9a-f]+")


def read(path):
    return json.loads(path.read_text("utf-8-sig"))


def replace_file(path, temp=None):
    # Windows 下进度读取句柄会暂时阻止替换，短暂等待读者关闭。
    for attempt in range(5):
        try:
            if temp is None:
                path.unlink(missing_ok=True)
            else:
                os.replace(temp, path)
            return
        except PermissionError:
            if attempt == 4:
                raise
            time.sleep(.02)


def put(path, value):
    """同目录替换，避免落地半个 JSON。None 只用于撤回新建的指针。"""
    if value is None:
        replace_file(path)
        return
    data = value.encode("utf8")
    if path.exists() and path.read_bytes() == data:
        return
    path.parent.mkdir(exist_ok=True, parents=True)
    temp = path.with_name(path.name + ".写入中")
    with temp.open("wb") as f:
        f.write(data)
        f.flush()
        os.fsync(f.fileno())
    replace_file(path, temp)


def save(path, obj):
    put(path, json.dumps(obj, ensure_ascii=False, indent=2) + "\n")


def interval():
    config = read(CONFIG) if CONFIG.exists() else {"启用自动同步": True, "间隔天数": 1}
    enabled = config.get("启用自动同步", config.get("启用每周同步"))
    days = config.get("间隔天数")
    if type(enabled) is not bool or type(days) is not int or days < 1:
        raise ValueError("同步设置需提供布尔开关和正整数天数")
    return days if enabled else 0


def next_due(state, days):
    if not days:
        return None
    last = max(state.get("上次全量成功", 0), state.get("上次回滚", 0))
    return last + days * 86400 if last else 0


def iso(stamp):
    return datetime.fromtimestamp(stamp).astimezone().isoformat(timespec="seconds") if stamp else None


def token(s, n):
    if not isinstance(s, str) or len(s) != n or not HEX.fullmatch(s):
        raise ValueError(f"需要 {n} 位小写十六进制标识")
    return s


def source(repo):
    if not re.fullmatch(r"[a-zA-Z0-9][a-zA-Z0-9-]*/[a-zA-Z0-9][a-zA-Z0-9_.-]*", repo) or repo.endswith("."):
        raise ValueError("无效来源 " + repo)
    return ROOT / "原始仓库" / repo.replace("/", "__")


def active():
    return token(CURRENT.read_text("utf-8-sig").strip(), 24) if CURRENT.exists() else None


def database(sid):
    path = SNAPS / (token(sid, 24) + ".sqlite3")
    return sqlite3.connect(path.as_uri() + "?mode=ro&immutable=1", uri=True)


def metadata(sid, check=False):
    if not sid:
        return {}
    with closing(database(sid)) as db:
        if check:
            summary = db.execute("SELECT v FROM metadata WHERE k='summary'").fetchone()
            if not summary or json.loads(summary[0]).get("snapshot") != sid:
                raise ValueError("目标快照与文件名不匹配")
            if db.execute("PRAGMA quick_check").fetchall() != [("ok",)] or db.execute("PRAGMA foreign_key_check").fetchone():
                raise ValueError("目标数据库自检失败")
        rows = {repo: json.loads(meta) for repo, meta in db.execute("SELECT repo,meta FROM sources ORDER BY rowid")}
    if not rows:
        raise ValueError("快照没有来源")
    for repo, m in rows.items():
        source(repo)
        token(m["commit"], 40)
        if m["repo"] != repo:
            raise ValueError("来源不匹配 " + repo)
    return rows


def record(m):
    path = source(m["repo"]) / "记录" / (token(m["commit"], 40) + ".json")
    data = read(path)
    if any(data["summary"][field] != m[field] for field in ("commit", "repo", "files", "bytes")):
        raise ValueError("记录与快照不匹配 " + m["repo"])
    return data


def restore_snapshot(sid):
    rows = metadata(sid, check=True)
    pointers = {}
    resources = set()
    for repo, m in rows.items():
        raw = record(m)
        base = source(repo) / "版本" / m["commit"]
        if len(raw["included"]) != m["files"]:
            raise ValueError("清单条数不符 " + repo)
        for name, oid, size in raw["included"]:
            if any(p in ("", ".", "..") for p in name.split("/")) or ":" in name or "\\" in name:
                raise ValueError("无效文件名 " + name)
            path = base / name
            data = path.read_bytes()
            if len(data) != size or hashlib.sha1(b"blob %d\0" % size + data, usedforsecurity=False).hexdigest() != oid:
                raise ValueError("原文件缺失或内容变化 " + str(path))
        manifest = INDEX / "清单" / (token(m["manifest"], 64) + ".jsonl")
        with manifest.open(encoding="utf8") as f:
            for line in f:
                row = json.loads(line)
                for name in ("sheet", "runtime", "script"):
                    if row.get(name):
                        resources.add(token(row[name], 64))
        pointers[repo] = {**raw["summary"], "branch": m["branch"]}
    for key in resources:
        path = ROOT / "预览缓存" / "资源" / key
        if hashlib.sha256(path.read_bytes()).hexdigest() != key:
            raise ValueError("预览资源校验失败 " + key)
    for repo, m in pointers.items():
        save(source(repo) / "当前.json", m)
    put(IMPORT, json.dumps(list(rows.values()), ensure_ascii=False, sort_keys=True, separators=(",", ":")))
    put(CURRENT, sid)


class Busy(Exception):
    pass


@contextmanager
def exclusive():
    # 子进程也持有锁。即使启动器意外退出，尚未结束的编译、取源或索引也不能被下一轮覆盖。
    path = INDEX / "同步锁"
    if os.name == "nt":
        import ctypes
        from ctypes import wintypes as w
        kernel = ctypes.WinDLL("kernel32", use_last_error=True)
        create = kernel.CreateFileW
        create.argtypes = [w.LPCWSTR, w.DWORD, w.DWORD, w.LPVOID, w.DWORD, w.DWORD, w.HANDLE]
        create.restype = w.HANDLE
        handle = create(str(path), 0xC0000000, 0, None, 4, 0x80, None)
        if handle == w.HANDLE(-1).value:
            code = ctypes.get_last_error()
            if code in (32, 33):
                raise Busy()
            raise ctypes.WinError(code)
        try:
            os.set_handle_inheritable(handle, True)
            start = subprocess.STARTUPINFO(lpAttributeList={"handle_list": [handle]})
            yield {"startupinfo": start, "creationflags": subprocess.CREATE_NO_WINDOW}
        finally:
            kernel.CloseHandle(w.HANDLE(handle))
    else:
        import fcntl
        with path.open("ab") as f:
            try:
                fcntl.flock(f, fcntl.LOCK_EX | fcntl.LOCK_NB)
            except BlockingIOError as err:
                raise Busy() from err
            yield {"pass_fds": (f.fileno(),)}


def remember(repos):
    fields = [CURRENT, IMPORT, STATE] + [source(repo) / "当前.json" for repo in sorted(repos)]
    return {p.relative_to(ROOT).as_posix(): p.read_bytes().decode("utf8") if p.exists() else None for p in fields}


def undo(old):
    for name, value in reversed(list(old.items())):
        p = ROOT / name
        if p not in (CURRENT, IMPORT, STATE) and not re.fullmatch(r"原始仓库/[a-zA-Z0-9-]+__[\w.-]+/当前\.json", name):
            raise ValueError("未知的恢复目标")
        put(p, value)


def publish(report):
    report.setdefault("结束", iso(time.time()))
    save(REPORT / "最近同步.json", report)
    if report["结果"] != "无变化":
        stamp = datetime.fromtimestamp(report["开始时间戳"]).strftime("%Y%m%d-%H%M%S-%f")
        save(REPORT / "同步历史" / (stamp + ".json"), report)
    replace_file(PROGRESS)
    replace_file(JOURNAL)


def recover():
    if not JOURNAL.exists():
        return
    task = read(JOURNAL)
    report = task["报告"]
    if "原状态" in task:
        undo(task["原状态"])
        report.update(结果="已恢复中断事务", 当前快照=active())
    publish(report)
    print("已处理上次同步事务", report["结果"])


def diff_files(before, after, old_sid=None):
    """按 Git 对象识别确定重命名。多对多同内容文件只报告增删，避免猜错对应关系。"""
    def paths(m, sid=None):
        if not m:
            return {}
        try:
            log = record(m)
        except (FileNotFoundError, ValueError):
            if not sid:
                raise
            # 同一提交经媒体复核后可进一步剔除文件，旧快照按当时入库的清单还原。
            with closing(database(sid)) as db:
                data = {p: (oid, "included") for p, oid in db.execute(
                    "SELECT path,oid FROM files WHERE repo=?", [m["repo"]])}
            path = source(m["repo"]) / "记录" / (m["commit"] + ".json")
            if path.exists():
                root = read(path)
                for p, oid, _ in root["included"] + root["excluded"]:
                    data.setdefault(p, (oid, "excluded"))
            return data
        return {p: (oid, group) for group in ("included", "excluded") for p, oid, _ in log[group]}
    old, new = paths(before, old_sid), paths(after)
    removed = old.keys() - new.keys()
    added = new.keys() - old.keys()
    changed = {p for p in old.keys() & new.keys() if old[p] != new[p]}
    def by_oid(names, lookup):
        ids = defaultdict(list)
        for p in names:
            ids[lookup[p]].append(p)
        return ids
    gone, fresh = by_oid(removed, old), by_oid(added, new)
    moved = []
    for k in gone.keys() & fresh.keys():
        if len(gone[k]) == len(fresh[k]) == 1:
            a, b = gone[k][0], fresh[k][0]
            removed.remove(a)
            added.remove(b)
            moved.append([a, b])
    evidence = {f["path"] for m in (before, after) for f in m.get("license", {}).get("evidence", [])}
    delta = removed | added | changed | {p for pair in moved for p in pair}
    licenses = sorted(p for p in delta if p in evidence or re.search(
        r"(^|/)(licen[cs]e|notice|ofl|copying|credits|third.party|copyright)([-_.]|$)", p, re.I))
    out = {"新增": len(added), "删除": len(removed), "修改": len(changed), "重命名": len(moved),
           "原收录": before.get("files", 0), "现收录": after.get("files", 0),
           "原仅登记": before.get("excluded", 0), "现仅登记": after.get("excluded", 0),
           "转为仅登记": sorted(p for p in changed if old[p][1] == "included" and new[p][1] == "excluded"),
           "转为收录": sorted(p for p in changed if old[p][1] == "excluded" and new[p][1] == "included"),
           "许可相关文件": licenses}
    if before and after:
        out["路径"] = {"新增": sorted(added), "删除": sorted(removed), "修改": sorted(changed), "重命名": sorted(moved)}
    return out


def variants(sid):
    result = defaultdict(dict)
    if sid:
        with closing(database(sid)) as db:
            for repo, key, *v in db.execute("SELECT repo,id,asset,hash,entry,preview FROM variants"):
                result[repo][key] = v
    return result


def changes(old, new):
    if old == new:
        return {}
    before, after = metadata(old), metadata(new)
    prev, now = variants(old), variants(new)
    result = {}
    for repo in sorted(before.keys() | after.keys()):
        a, b = before.get(repo, {}), after.get(repo, {})
        x, y = prev[repo], now[repo]
        if a == b and x == y:
            continue
        previous = {v[0] for v in x.values()}
        current = {v[0] for v in y.values()}
        delta = {
            "原提交": a.get("commit"), "新提交": b.get("commit"),
            "原分支": a.get("branch"), "新分支": b.get("branch"),
            "许可记录变化": a.get("license") != b.get("license"),
            "原许可": a.get("license", {}).get("group"), "新许可": b.get("license", {}).get("group"),
            "新增变体": len(y.keys() - x.keys()), "删除变体": len(x.keys() - y.keys()),
            "变体变化": sum(x[k] != y[k] for k in x.keys() & y.keys()),
            "原关联素材": len(previous), "现关联素材": len(current),
            "新增关联素材": len(current - previous)}
        if any(a.get(k) != b.get(k) for k in ("commit", "files", "bytes", "excluded")):
            delta["文件"] = diff_files(a, b, old)
        result[repo] = delta
    return result


def asset_delta(old, new):
    """以去重后的素材标识计数，不将新增变体或跨来源关联重复计算。"""
    if old == new:
        return 0, 0

    def ids(sid):
        if not sid:
            return set()
        with closing(database(sid)) as db:
            return {row[0] for row in db.execute("SELECT id FROM items")}

    before, after = ids(old), ids(new)
    return len(after - before), len(before - after)


def snapshots():
    """列表只预检共享记录、快照头与目录。实际切换时仍逐文件校验。"""
    checked, versions = set(), []
    for path in SNAPS.glob("*.sqlite3"):
        if not re.fullmatch("[0-9a-f]{24}", path.stem):
            continue
        try:
            with closing(database(path.stem)) as db:
                summary = json.loads(db.execute("SELECT v FROM metadata WHERE k='summary'").fetchone()[0])
            if summary["snapshot"] != path.stem:
                continue
            stamp = datetime.fromisoformat(summary["updated"]).timestamp()
            row = dict(id=path.stem, time=iso(stamp), total=int(summary["total"]), available=False)
            versions.append(row)
            for repo, m in metadata(path.stem).items():
                if not (INDEX / "清单" / (token(m["manifest"], 64) + ".jsonl")).is_file():
                    break
                key = (repo, m["commit"], m["bytes"], m["files"])
                if key not in checked:
                    if not (source(repo) / "版本" / m["commit"]).is_dir() or len(record(m)["included"]) != m["files"]:
                        break
                    checked.add(key)
            else:
                row["available"] = True
        except (sqlite3.DatabaseError, OSError, ValueError, KeyError, TypeError):
            continue
    return sorted(versions, key=lambda s: s["time"], reverse=True)


def optional(path):
    try:
        return read(path)
    except FileNotFoundError:
        return {}


def task_status():
    # 读状态不执行恢复。中断后日志仍在，只有锁也被持有时才算运行中。
    journal = optional(JOURNAL)
    if not journal:
        return False, "", {}
    try:
        with exclusive():
            return False, "上次操作中断，下次同步时恢复", {}
    except Busy:
        progress = optional(PROGRESS)
        return True, progress.get("阶段", "准备中"), progress.get("仓库", {})


def status():
    days = interval()
    state = optional(STATE)
    busy, phase, running = task_status()
    current = active()
    report = optional(REPORT / "最近同步.json")
    success = report.get("结果") in ("已切换", "无变化")
    last = None
    if report:
        added, removed = report.get("新增素材"), report.get("移除素材")
        if success and added is None:
            try:
                added, removed = asset_delta(report["原快照"], report["当前快照"])
            except (sqlite3.DatabaseError, OSError, ValueError, KeyError):
                pass  # 旧报告引用的快照可能已经清理。
        last = dict(action=report["操作"], result=report["结果"], added=added, removed=removed,
                    time=report.get("结束") or iso(report["开始时间戳"] + report.get("总耗时秒", 0)))
        if not success:
            last["error"] = "详情见同步与质检报告/最近同步.json"
            if report["操作"] == "回滚":
                last["error"] = "请检查快照、原文件和预览资源。" + last["error"]
            elif report["结果"] != "已恢复中断事务":
                last["error"] = "请检查网络和本地依赖。" + last["error"]
            if report.get("失败来源"):
                last["error"] = "取源失败：" + "、".join(report["失败来源"])

    rows = metadata(current)
    counts = {}
    if current:
        with closing(database(current)) as db:
            counts = dict(db.execute("SELECT repo,COUNT(DISTINCT asset) FROM variants GROUP BY repo"))
    repos = []
    for repo in rows or read(TOOLS / "取源清单.json"):
        delta = report.get("来源变化", {}).get(repo, {})
        label = "已收录" if current else "未同步"
        count = None
        if report and report.get("当前快照") == current:
            if success:
                count = delta.get("新增关联素材") if delta else 0
                if report["操作"] == "回滚":
                    label = "已回滚"
                elif delta:
                    same = delta.get("原提交") == delta.get("新提交")
                    label = "索引重建" if same else "已更新"
                elif report["目标"] in ("全部", repo):
                    label = "无变化"
            elif repo in report.get("失败来源", []):
                label = "取源失败"
            elif current:
                label = "保留原版"
        if busy:
            label = running.get(repo, "已收录" if current else "未同步")
            count = None
        repos.append(dict(name=repo, commit=rows.get(repo, {}).get("commit", ""),
                          count=counts.get(repo, 0), status=label, added=count))
    return dict(snapshot=current or "", interval=days, lastSuccess=iso(state.get("上次全量成功")),
                nextDue=iso(next_due(state, days)), busy=busy, phase=phase, last=last, repos=repos,
                snapshots=snapshots())


def execute(args, opts):
    recover()
    if args.recover:
        return
    if args.interval is not None:
        save(CONFIG, {"启用自动同步": bool(args.interval), "间隔天数": args.interval or 1})
        return
    try:
        old = active()
    except ValueError:
        if not (args.rollback or args.list):
            raise
        old = None
    if args.list:
        for path in sorted(SNAPS.glob("*.sqlite3"), key=lambda p: p.stat().st_mtime, reverse=True):
            if re.fullmatch("[0-9a-f]{24}", path.stem):
                print("当前" if path.stem == old else "    ", path.stem, datetime.fromtimestamp(path.stat().st_mtime).isoformat(timespec="seconds"))
        return
    state = read(STATE) if STATE.exists() else {}
    if args.due:
        due = next_due(state, interval())
        if due is None or time.time() < due:
            return
    repos = set(read(TOOLS / "取源清单.json"))
    if args.repo and args.repo not in repos:
        raise ValueError("该来源未在取源清单中")
    if args.repo and not old:
        raise ValueError("首次使用请先同步全部来源")
    if args.rollback:
        repos.update(metadata(args.rollback))
    t0 = time.monotonic()
    mode = "回滚" if args.rollback else "离线重建" if args.local else "到期同步" if args.due else "单库同步" if args.repo else "手动同步"
    report = {"操作": mode, "目标": args.rollback or args.repo or "全部", "原快照": old,
              "开始时间戳": time.time(), "开始": datetime.now().astimezone().isoformat(timespec="seconds"),
              "步骤耗时秒": {}, "重试": []}
    backup = remember(repos)
    save(JOURNAL, {"原状态": backup, "报告": report})
    log = REPORT / "最近同步.log"
    fetching = {r: "等待检查" for r in repos if not args.repo or args.repo == r}

    def progress(phase, with_repos=False):
        if with_repos:
            checked = sum(label != "等待检查" for label in fetching.values())
            phase += f" · {checked}/{len(fetching)}"
        save(PROGRESS, {"阶段": phase, "仓库": fetching if with_repos else {}})

    def fetched(line):
        # 取源脚本每个仓库成功时输出“沿用”或文件计数，失败时输出仓库名与“失败”。
        parts = line.split()
        if len(parts) < 2 or parts[0] not in fetching:
            return
        repo = parts[0]
        if parts[1] == "失败":
            report.setdefault("失败来源", []).append(repo)
            fetching[repo] = "取源失败"
        elif parts[1] == "沿用":
            fetching[repo] = "沿用版本"
        elif len(parts) >= 4 and parts[3] == "个文件":
            fetching[repo] = "已下载"
        else:
            return
        progress("检查来源", True)

    try:
        with log.open("w", encoding="utf8") as out:
            def run(step, command):
                progress({"取源": "检查来源", "样式": "编译样式", "适配": "整理素材",
                          "索引": "构建索引", "增量封面": "生成新封面"}[step], step == "取源")
                print(step, flush=True)
                print(step, file=out, flush=True)
                start = time.monotonic()
                try:
                    with subprocess.Popen(command, cwd=ROOT, stdout=subprocess.PIPE, stderr=subprocess.STDOUT,
                                          text=True, encoding="utf8", errors="replace", **opts) as proc:
                        for line in proc.stdout:
                            out.write(line)
                            out.flush()
                            if "重试" in line:
                                report["重试"].append(line.strip())
                            if step == "取源":
                                fetched(line)
                            print(line, end="", flush=True)
                        if proc.wait():
                            raise RuntimeError(f"{step}失败，退出码 {proc.returncode}")
                finally:
                    report["步骤耗时秒"][step] = round(time.monotonic() - start, 3)
            if args.rollback:
                progress("核验并恢复快照")
                restore_snapshot(args.rollback)
                state["上次回滚"] = time.time()
            else:
                if not args.local:
                    run("取源", PY + [str(TOOLS / "取源.py")] + (["--repo", args.repo] if args.repo else []))
                style = ROOT / "素材适配器" / "样式" / "编译.mjs"
                if style.exists():
                    run("样式", ["node", str(style)])
                run("适配", PY + [str(ROOT / "素材适配器" / "汇编.py")])
                run("索引", [str(ROOT / "设计库.exe"), "index"])
                if not args.local and not args.repo:
                    state["上次全量成功"] = time.time()
        new = active()
        if not new:
            raise ValueError("未生成有效的快照指针")
        if not args.rollback:
            actual = metadata(new)
            intended = {m["repo"]: m for m in read(IMPORT)}
            if actual.keys() != repos or actual != intended:
                raise ValueError("索引来源、提交或许可与导入清单不一致")
        if (not args.rollback and old and old != new and (TOOLS / "渲染封面.py").is_file()
                and (ROOT / "预览缓存/封面/版本.json").is_file()):
            # 已有封面只按版本引用。新内容仅在独立无账号浏览器离线生成。
            with log.open("a", encoding="utf8") as out:
                try:
                    run("增量封面", [sys.executable, "-B", "-X", "utf8", str(TOOLS/"渲染封面.py"), "--active", "--include-svg"])
                except (OSError, RuntimeError) as error:
                    report["封面提示"] = f"部分封面待补，保留本地沙箱预览。{error}"
        progress("核对变更")
        try:
            report["来源变化"] = changes(old, new)
            report["新增素材"], report["移除素材"] = asset_delta(old, new)
        except (sqlite3.DatabaseError, ValueError, OSError, KeyError) as error:
            if not args.rollback:
                raise
            # 旧快照已经损坏时，仍可恢复通过完整核验的目标版本。
            report["差异说明"] = f"旧版信息不完整，无法生成差异。{error}"
        report.update(当前快照=new, 结果="无变化" if old == new else "已切换")
        if state:
            save(STATE, state)
        report["总耗时秒"] = round(time.monotonic() - t0, 3)
        save(JOURNAL, {"报告": report})
    except BaseException as err:
        undo(backup)
        tail = log.read_text("utf8", errors="replace").splitlines()[-12:] if log.exists() else []
        report.update(结果="失败并恢复", 当前快照=active(), 错误=str(err), 末尾日志=tail, 总耗时秒=round(time.monotonic() - t0, 3))
        publish(report)
        raise
    publish(report)
    print(report["结果"], new, f"耗时 {report['总耗时秒']} 秒，详见 同步与质检报告/最近同步.json")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    group = parser.add_mutually_exclusive_group()
    group.add_argument("--repo", help="仅向一个来源取源，如 csuyincs-creator/dawnui")
    group.add_argument("--local", action="store_true", help="离线使用现有版本和本地规则重新索引")
    group.add_argument("--due", action="store_true", help="仅在启用且已到期时同步")
    group.add_argument("--rollback", help="恢复指定本地快照 ID")
    group.add_argument("--list", action="store_true", help="列出本地快照")
    group.add_argument("--recover", action="store_true", help="只恢复上次中断的事务")
    group.add_argument("--status", action="store_true", help="只读查询更新管理状态，输出 JSON")
    group.add_argument("--interval", type=int, choices=(0, 1, 3, 7, 14, 30), help="自动检查间隔天数，0 表示仅手动")
    args = parser.parse_args()
    try:
        if args.status:
            print(json.dumps(status(), ensure_ascii=False))
            return 0
        INDEX.mkdir(exist_ok=True)
        REPORT.mkdir(exist_ok=True)
        with exclusive() as opts:
            execute(args, opts)
    except Busy:
        print("另一次同步正在进行，本次未重复启动。")
        return 0 if args.due or args.recover else 2
    except (Exception, KeyboardInterrupt) as err:
        print("操作未完成", err, file=sys.stderr)
        return 1
    return 0


if __name__ == "__main__":
    sys.exit(main())
