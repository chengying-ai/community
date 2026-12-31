"""从已审核的本地快照导出允许公开的预览。只向空的发布目录写入 JSON。"""
from __future__ import annotations
import hashlib
import json
import re
import sqlite3
from collections import defaultdict
from contextlib import closing
from html.parser import HTMLParser
from pathlib import Path


class MarkupGuard(HTMLParser):
    """上游已净化，公开前再拒绝可导航、可加载外部文档的标签或属性。"""

    def handle_starttag(self, tag, attrs):
        if tag in {"script", "base", "meta", "iframe", "frame", "portal", "embed",
                   "object", "link", "form", "audio", "video", "foreignobject"}:
            raise ValueError("禁止外嵌文档")
        for key, value in attrs:
            if key.startswith("on") or key in {"src", "srcset", "action", "formaction", "ping", "target"}:
                raise ValueError("禁止外部链接")
            if key in {"href", "xlink:href"} and not (value or "").startswith("#"):
                raise ValueError("仅可引用文档内的片段")


def write(path: Path, data):
    payload = json.dumps(data, ensure_ascii=False, separators=(",", ":"), allow_nan=False)
    # 即使被错误地按 HTML 打开，也不直接暴露任何标签。
    path.write_bytes(payload.replace("<", r"\u003c").encode("utf8"))


def export(root: Path, out: Path, allowed: set[str]) -> dict[str, str]:
    index = root / "素材索引"
    snapshot = (index / "当前.txt").read_text("utf8").strip()
    if not re.fullmatch("[0-9a-f]{24}", snapshot):
        raise ValueError("快照标识错误")
    database = (index / "快照" / (snapshot + ".sqlite3")).resolve(strict=True)
    source = (root / "预览缓存/资源").resolve()
    chunks, assets = out / "预览", out / "资源"
    for folder in (chunks, assets):
        folder.mkdir(parents=True, exist_ok=True)
        if any(folder.iterdir()):
            raise ValueError(f"请使用干净的发布目录，防止旧版预览残留：{folder.name}")
    sent, groups, result = set(), defaultdict(dict), {}

    def resource(key: str, field: str):
        if not re.fullmatch("[0-9a-f]{64}", key):
            raise ValueError("预览资源名称错误")
        if key in sent:
            return
        path = source / key
        if path.resolve(strict=True) != path:
            raise ValueError("资源路径不可为链接")
        data = path.read_bytes()
        if hashlib.sha256(data).hexdigest() != key:
            raise ValueError(f"预览资源校验失败 {key}")
        text = data.decode("utf8")
        if ("</style" if field == "sheet" else "</script") in text.lower():
            raise ValueError(f"预览资源边界异常 {key}")
        write(assets / (key + ".json"), text)
        sent.add(key)

    with closing(sqlite3.connect(database.as_uri() + "?mode=ro", uri=True)) as db:
        db.execute("PRAGMA trusted_schema=OFF")
        rows = db.execute("""
            SELECT v.id,v.repo,v.preview,r.payload
            FROM variants v JOIN render r ON v.id=r.id
            WHERE v.policy='宽松开源' AND v.preview IN ('播放','交互','静态')
            ORDER BY v.id
        """)
        for vid, repo, kind, payload in rows:
            if repo not in allowed:
                continue
            if not re.fullmatch("[0-9a-f]{24}", vid):
                raise ValueError("变体标识错误")
            data = json.loads(payload)
            doc = {k: data[k] for k in ("html", "css", "sheet", "runtime", "script") if data.get(k)}
            try:
                parser = MarkupGuard()
                parser.feed(doc.get("html", ""))
                parser.close()
                if "</style" in doc.get("css", "").lower():
                    raise ValueError("CSS 边界异常")
            except ValueError as err:
                print("保留来源链接，跳过预览", repo, vid, err)
                continue
            for key in ("sheet", "runtime", "script"):
                if key in doc:
                    resource(doc[key], key)
            groups[vid[:3]][vid] = doc
            result[vid] = kind
    # 变体 ID 前三位分片，按需获取小批量数据。共用依赖按内容哈希只导出一次。
    for prefix, group in groups.items():
        write(chunks / (prefix + ".json"), group)
    print(f"可视预览 {len(result)} 个，共 {len(groups)} 个分片和 {len(sent)} 份共享资源")
    return result
