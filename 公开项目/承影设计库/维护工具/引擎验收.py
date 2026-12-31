"""离线合成双仓库验收。复制项目程序至隔离目录，禁用取源，不改正式指针。

运行 python -I -B -X utf8 维护工具/引擎验收.py。完成后按打印的临时目录名
单独删除本次夹具，再用另一条命令核验；验收结果在 同步与质检报告/引擎验收.json。
"""
from __future__ import annotations

import hashlib
import json
import os
import shutil
import sqlite3
import subprocess
import sys
import tempfile
import time
import traceback
from contextlib import closing
from datetime import datetime
from pathlib import Path

PROJECT = Path(__file__).resolve().parents[1]
REPORTS = PROJECT / "同步与质检报告"
A, B = "sample/alpha", "sample/beta"
RULES = {"合并": [], "拆出": [], "忽略相似": []}
DEEP = "中文 路径/" + "长目录与 空格示例/" * 22
ALIAS = "旧名称.ts"
NEW = DEEP + "新名称.ts"
COPY = "镜像/相同按钮.ts"
ADAPTER = '''
def extract(repo, root):
    for path in sorted(root.rglob("*")):
        if path.suffix not in {".ts", ".js"}:
            continue
        key = path.stem
        entry = path.relative_to(root).as_posix()
        title = "折扣算式" if key.startswith("折扣") else key
        deps = ["lib@" + key[-1]] if key.startswith("依赖") else []
        yield dict(key=key, label=path.suffix[1:], entry=entry, files=[entry], title=title,
                   description="Synthetic " + key, category="UI组件", tags=["按钮", "Button"],
                   dependencies=deps)
'''


def write(path: Path, data):
    path.parent.mkdir(parents=True, exist_ok=True)
    if not isinstance(data, str):
        data = json.dumps(data, indent=2, ensure_ascii=False) + "\n"
    path.write_bytes(data.encode("utf8"))


def load(path):
    return json.loads(path.read_text("utf8"))


def oid(data):
    return hashlib.sha1(b"blob %d\0" % len(data) + data, usedforsecurity=False).hexdigest()


class Trial:
    def __init__(self, root):
        self.root = root
        self.index = root / "素材索引"
        self.exe = root / "设计库.exe"
        self.sync = root / "维护工具/同步.py"
        self.result = {"开始": datetime.now().astimezone().isoformat(timespec="seconds"),
                       "范围": "合成双仓库，实际 exe、汇编、净化与同步脚本副本。仅离线引擎和回滚，不含联网拉取及浏览器。",
                       "程序SHA256": {}, "检查": [], "执行": []}

    def setup(self):
        (self.root / "核心引擎").mkdir(parents=True)
        for name in ("设计库.exe", "维护工具/同步.py", "素材适配器/汇编.py", "素材适配器/净化.py"):
            dest = self.root / name
            dest.parent.mkdir(exist_ok=True, parents=True)
            shutil.copyfile(PROJECT / name, dest)
            self.result["程序SHA256"][name] = hashlib.sha256(dest.read_bytes()).hexdigest()
        write(self.root / "素材适配器/样例.py", ADAPTER)
        write(self.root / "维护工具/取源清单.json", [A, B])
        write(self.root / "素材适配器/分派.json", {A: "样例", B: "样例"})
        write(self.index / "人工复核.json", RULES)
        write(self.index / "预览例外.json", {})

    def check(self, name, passed, **data):
        self.result["检查"].append({"项目": name, "通过": bool(passed), **data})
        print("通过" if passed else "失败", name, flush=True)

    def call(self, *args, success=True):
        # 刻意从副本外的隔离目录启动，验证程序以可执行文件定位项目。
        proc = subprocess.run([str(a) for a in args], cwd=self.root.parent, capture_output=True,
                              text=True, encoding="utf8", errors="replace", timeout=45,
                              creationflags=getattr(subprocess, "CREATE_NO_WINDOW", 0))
        if (proc.returncode == 0) != success:
            raise RuntimeError(f"{Path(args[0]).name} {args[-1]} 退出 {proc.returncode}\n"
                               f"{proc.stdout[-900:]}\n{proc.stderr[-900:]}")
        return proc.stdout if success else proc.stderr + proc.stdout

    def query(self, *args):
        return json.loads(self.call(self.exe, *args))

    def source(self, variant):
        return self.call(self.exe, "source", variant).rstrip("\n")

    def snapshot(self):
        return (self.index / "当前.txt").read_text("utf8").strip()

    def dbfile(self):
        return self.index / "快照" / (self.snapshot() + ".sqlite3")

    def rows(self):
        with closing(sqlite3.connect(self.dbfile().as_uri() + "?mode=ro", uri=True)) as db:
            return {(repo, entry): dict(json.loads(data), asset=asset, syntax=syntax)
                    for repo, entry, data, asset, syntax in db.execute(
                        "SELECT repo,entry,data,asset,syntax FROM variants")}

    def run(self, label, *args, success=True):
        self.call(sys.executable, "-I", "-B", "-X", "utf8", self.sync,
                  *(args or ("--local",)), success=success)
        report = load(self.root / "同步与质检报告/最近同步.json")
        step = {k: report[k] for k in ("结果", "当前快照", "总耗时秒", "错误") if k in report}
        self.result["执行"].append({"阶段": label, **step})
        return report

    def repo(self, repo):
        return self.root / "原始仓库" / repo.replace("/", "__")

    def commit(self, repo, files):
        base = self.repo(repo)
        commit = hashlib.sha256(json.dumps(files, sort_keys=True).encode()).hexdigest()[:40]
        included = []
        for name, content in sorted(files.items()):
            p = base / "版本" / commit / name
            write(p, content)
            raw = p.read_bytes()
            included.append([name, oid(raw), len(raw)])
        meta = dict(repo=repo, commit=commit, branch="main", files=len(files), excluded=0,
                    bytes=sum(r[2] for r in included))
        write(base / "记录" / (commit + ".json"), dict(included=included, excluded=[], summary=meta))
        write(base / "当前.json", meta)
        return commit

    def license(self, repo, commit, group):
        path = self.repo(repo) / "版本" / commit / "LICENSE"
        return dict(group=group, name="样例许可", attribution=repo, path="LICENSE", reviewed_commit=commit,
                    commercial="样例", redistribution="样例", notes="仅作测试",
                    evidence=[{"path": "LICENSE", "sha": oid(path.read_bytes())}])

    def inventory(self):
        return {str(p.relative_to(self.root)): (p.stat().st_size, p.stat().st_mtime_ns)
                for folder in [self.index / "清单", self.index / "快照", self.root / "同步与质检报告/同步历史"]
                for p in folder.iterdir()}

    def execute(self):
        self.setup()
        shared = 'export const label = "按钮";'
        alpha = {
            "LICENSE": "合成许可甲 · 宽松样例", COPY: shared,
            "折扣甲.ts": "export const fee = (n: number) => n + 1;",
            "折扣乙.ts": "export const fee = (n: number) => n - 1;",
            "语法甲.ts": "export const rate=0.9;",
            "语法乙.ts": "// 排版版本\nexport const rate = 0.9;",
            "依赖1.ts": "export const label = 5;", "依赖2.ts": "export const label = 5;",
            "双实现.ts": "export const text:string='a';", "双实现.js": "export const text='a';",
            "更新.ts": "export const num=12;", "过期.ts": "export const old=true;",
            ALIAS: "export const retained=89;",
        }
        beta = {"LICENSE": "合成许可乙 · 仅非商业样例", COPY: shared}
        a0, b0 = self.commit(A, alpha), self.commit(B, beta)
        write(self.root / "素材适配器/授权.json",
              {A: self.license(A, a0, "宽松开源"), B: self.license(B, b0, "仅非商业")})
        self.run("全新导入")
        first = self.snapshot()
        stats = self.query("stats")
        rows = self.rows()
        self.check("双仓首次导入与副本定位", stats["snapshot"] == first and stats["total"] == 11
                   and stats["variants"] == len(rows) == 13, 素材=stats["total"], 实现=stats["variants"],
                   规则=stats["rule"])
        ax, bx = rows[A, COPY], rows[B, COPY]
        details = self.query("item", ax["asset"])
        licenses = {x["repo"]: [x["license"]["group"], x["license"]["text"]]
                    for x in details["implementations"]}
        self.check("跨库精确去重且两份许可原文独立", ax["asset"] == bx["asset"] and ax["hash"] == bx["hash"]
                   and ax["id"] != bx["id"] and licenses == {A: ["宽松开源", alpha["LICENSE"]],
                                                             B: ["仅非商业", beta["LICENSE"]]},
                   素材=ax["asset"], 许可=licenses)
        filtered = self.query("search", "相同按钮", "--group=仅非商业")
        mixed = self.query("search", "相同按钮", "--repo=" + A, "--group=仅非商业")
        self.check("许可筛选命中正确来源并拒绝跨变体拼接", filtered["total"] == 1 and
                   filtered["items"][0]["variant"] == bx["id"] and mixed["total"] == 0)
        queries = {q: self.query("查找", q)["total"] for q in ("钮", "按钮", "Button", "synthetic")}
        self.check("FTS5 单字、中文短词和英文", all(n == 11 for n in queries.values()), 结果=queries)
        self.check("官方逻辑键下两个实现可独立取源码",
                   rows[A, "双实现.js"]["asset"] == rows[A, "双实现.ts"]["asset"]
                   and all(self.source(rows[A, k]["id"]) == alpha[k] for k in ("双实现.ts", "双实现.js")))
        dep1, dep2 = rows[A, "依赖1.ts"], rows[A, "依赖2.ts"]
        self.check("源码相同但依赖不同不合并", dep1["hash"] != dep2["hash"] and dep1["asset"] != dep2["asset"])
        x, y = rows[A, "折扣甲.ts"], rows[A, "折扣乙.ts"]
        pair = [x["asset"], y["asset"]]
        near = self.query("item", pair[0])["similar"]
        self.check("同名加减法仅列相似，语义不同不合并", pair[0] != pair[1] and
                   x["syntax"] != y["syntax"] and any(i["id"] == pair[1] for i in near), 候选=near)
        x, y = rows[A, "语法甲.ts"], rows[A, "语法乙.ts"]
        near = self.query("item", x["asset"])["similar"]
        self.check("仅格式与注释不同，Tree-sitter 证据可复核", x["asset"] != y["asset"] and x["syntax"]
                   and x["syntax"] == y["syntax"] and any(i["id"] == y["asset"] for i in near), 候选=near)
        before = self.inventory()
        repeat = self.run("同版本重复导入")
        self.check("无变化不重写清单、快照和同步历史", repeat["结果"] == "无变化" and self.snapshot() == first
                   and before == self.inventory() and repeat["来源变化"] == {}, 校验文件数=len(before))

        def review(rules, label):
            write(self.index / "人工复核.json", {**RULES, **rules})
            self.run(label)

        review({"忽略相似": [pair]}, "忽略候选")
        self.check("人工忽略候选双向生效", all(not any(s["id"] == b for s in self.query("item", a)["similar"])
                                            for a, b in (pair, pair[::-1])))
        review({"合并": [pair]}, "人工合并")
        combined = self.query("item", pair[0])["implementations"]
        self.check("人工合并保留两套入口和证据", len(combined) == 2 and
                   any("人工" in r["evidence"] for r in combined) and self.query("stats")["total"] == 10)
        review({"拆出": [bx["id"]]}, "拆出精确重复")
        split = self.rows()
        self.check("人工拆出独立来源", split[A, COPY]["asset"] != split[B, COPY]["asset"]
                   and self.query("stats")["total"] == 12)
        review({}, "撤销全部复核")
        self.check("复核撤销恢复原快照与实现", self.snapshot() == first and self.rows() == rows)

        def change(kind, name):
            commit = self.commit(A, alpha)
            delta = self.run(name)["来源变化"]
            files = delta[A]["文件"]
            counts = {k: files[k] for k in ("新增", "修改", "删除", "重命名")}
            self.check(name + "仅影响甲仓目标文件", set(delta) == {A} and counts[kind] == sum(counts.values()) == 1,
                       文件变化=counts, 新增变体=delta[A]["新增变体"], 删除变体=delta[A]["删除变体"],
                       变体变化=delta[A]["变体变化"])
            return commit, delta[A]

        alpha["新增.ts"] = "export const fresh = 765;"
        change("新增", "新增")
        self.check("新增仅增加一个实现", self.query("stats")["variants"] == 14 and
                   self.query("search", "新增")["total"] == 1)
        alpha["更新.ts"] = "export const num=15;"
        change("修改", "修改")
        edited = self.rows()[A, "更新.ts"]
        prev = rows[A, "更新.ts"]
        self.check("修改保留双 ID 与新版本内容", edited["asset"] == prev["asset"] and edited["id"] == prev["id"]
                   and edited["hash"] != prev["hash"] and self.source(edited["id"]) == alpha["更新.ts"])
        del alpha["过期.ts"]
        change("删除", "删除")
        self.check("删除不破坏旧版原件", self.query("search", "过期")["total"] == 0 and
                   (self.repo(A) / "版本" / a0 / "过期.ts").is_file())
        alpha[NEW] = alpha.pop(ALIAS)
        ver, _ = change("重命名", "改路径和逻辑键")
        renamed, old = self.rows()[A, NEW], rows[A, ALIAS]
        path = self.repo(A) / "版本" / ver / NEW
        self.check("唯一改名保留素材和变体 ID", renamed["id"] == old["id"] and renamed["asset"] == old["asset"],
                   改前=[old["asset"], old["id"]], 改后=[renamed["asset"], renamed["id"]])
        self.check("中文、空格和超过 260 字符路径回读", len(str(path)) > 260 and self.source(renamed["id"]) == alpha[NEW],
                   绝对路径字符数=len(str(path)), 项目目录字符数=len(str(self.root)))
        alpha[NEW] = "export const retained=90;"
        change("修改", "改名后再更新内容")
        again = self.rows()[A, NEW]
        self.check("改名后下一版本编辑仍保留双 ID", again["id"] == renamed["id"] and again["asset"] == renamed["asset"],
                   更新前=[renamed["asset"], renamed["id"]], 更新后=[again["asset"], again["id"]])

        alpha["LICENSE"] = "合成许可甲发生变更"
        final_commit, delta = change("修改", "许可文本修改")
        final = self.snapshot()
        policies = {i["repo"]: i["license"]["group"] for i in self.query("item", ax["asset"])["implementations"]}
        self.check("授权证据变化降级，跨库另一许可保持", policies == {A: "未确认", B: "仅非商业"}
                   and delta["许可记录变化"] and "LICENSE" in delta["文件"]["许可相关文件"], 当前许可=policies)
        imported = (self.index / "导入.json").read_bytes()
        write(self.index / "人工复核.json", {**RULES, "合并": [["a" * 24, "b" * 24]]})
        failure = self.run("错误复核规则触发构建失败", "--local", success=False)
        self.check("构建失败不切换，旧版仍可检索和读源码", failure["结果"] == "失败并恢复" and final == self.snapshot()
                   and self.source(again["id"]) == alpha[NEW] and self.query("stats")["snapshot"] == final
                   and imported == (self.index / "导入.json").read_bytes(), 错误=failure.get("错误"))
        write(self.index / "人工复核.json", RULES)
        original = self.repo(A) / "版本" / a0 / ALIAS
        pristine = original.read_bytes()
        try:
            original.write_bytes(pristine + b" ")
            self.run("损坏的回滚目标", "--rollback", first, success=False)
            self.check("回滚前核验原件，拒绝损坏目标", final == self.snapshot() and
                       load(self.repo(A) / "当前.json")["commit"] == final_commit)
        finally:
            original.write_bytes(pristine)
        self.run("回滚至首次快照", "--rollback", first)
        self.check("回滚还原查询、源码与仓库指针", self.snapshot() == first and self.rows() == rows
                   and self.source(old["id"]) == "export const retained=89;" and
                   load(self.repo(A) / "当前.json")["commit"] == a0)
        self.run("切回最新快照", "--rollback", final)
        self.check("恢复新版且内容一致", final == self.snapshot() and self.source(again["id"]) == alpha[NEW] and
                   load(self.repo(A) / "当前.json")["commit"] == final_commit)


def main():
    start = time.monotonic()
    REPORTS.mkdir(exist_ok=True)
    temp = Path(tempfile.mkdtemp(prefix="引擎验收 临时副本 ", dir=REPORTS))
    print("本次临时目录", temp, flush=True)
    test = Trial(temp / "中文 空格 设计库")
    try:
        test.execute()
    except Exception:
        test.result["异常"] = traceback.format_exc().replace(str(temp), "<临时目录>")
        print(test.result["异常"])
    result = test.result
    result["总耗时秒"] = round(time.monotonic() - start, 3)
    result["通过项"] = sum(row["通过"] for row in result["检查"])
    result["失败项"] = [row["项目"] for row in result["检查"] if not row["通过"]]
    result["通过"] = "异常" not in result and not result["失败项"]
    write(REPORTS / "引擎验收.json", result)
    print("通过", result["通过项"], "失败", result["失败项"])
    return 0 if result["通过"] else 1


if __name__ == "__main__":
    sys.exit(main())
