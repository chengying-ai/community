"""离线核对每个当前源码文件、目录树、排除规则与按来源隔离的 Git 缓存。"""
from collections import Counter
from concurrent.futures import ThreadPoolExecutor
from datetime import datetime
from pathlib import Path
import hashlib
import json
import runpy
import stat
import time

tool = runpy.run_path(str(Path(__file__).with_name('取源.py')))


def load(path):
    return json.loads(path.read_text('utf8'))


def require(ok, note):
    if not ok:
        raise ValueError(note)


def verify(repo):
    home = tool['DIR']/repo.replace('/', '__')
    current = load(home/'当前.json')
    commit = current['commit']
    cache = home/'对象库.git'
    record = load(home/'记录'/(commit+'.json'))
    folder = tool['longpath'](home/'版本'/commit)
    require(current['repo'] == repo, repo+' 仓库名不符')
    for field in ('commit', 'files', 'bytes', 'excluded'):
        require(record['summary'][field] == current[field], repo+' 版本记录不符 '+field)
    paths = {}
    for row in tool['git'](cache, 'ls-tree', '-rz', commit).split(b'\0'):
        if not row:
            continue
        meta, path = row.split(b'\t', 1)
        paths[path.decode()] = meta.decode().split()[2]
    rows = record['included']
    skipped = record['excluded']
    wanted = {name: oid for name, oid, _ in rows + skipped}
    require(len(paths) == len(rows)+len(skipped) and paths == wanted, repo+' Git 目录树未与记录完整对应')
    require(len(rows) == current['files'] and len(skipped) == current['excluded'], repo+' 数量不符')
    require(sum(row[2] for row in rows) == current['bytes'], repo+' 总字节不符')
    actual = {p.relative_to(folder).as_posix() for p in folder.rglob('*') if p.is_file()}
    require(actual == {row[0] for row in rows}, repo+' 快照目录与记录有差异')
    cache_oids = set()
    for idx in (cache/'objects'/'pack').glob('pack-*.idx'):
        cache_oids.update(tool['packids'](cache,idx))
    require(not cache_oids.intersection(tool['KNOWN_IDS']), repo+' 缓存有内嵌排除对象')
    blocked = set(tool['KNOWN_IDS']) | {oid for _, oid, reason in skipped if '内嵌' in reason}
    if blocked:
        checks = tool['git'](cache, 'cat-file', '--batch-check', data=tool['batch'](blocked))
        require(all(line.endswith(b' missing') for line in checks.splitlines()), repo+' Git 可读取已排除的内嵌对象')
    longest = 0
    for path, oid, size in rows:
        fp = folder/path
        longest = max(longest,len(str(home/'版本'/commit/path)))
        attr = fp.stat()
        require(not attr.st_mode & stat.S_IWRITE, repo+' 缺少只读标记 '+path)
        require(oid in cache_oids, repo+' Git 包缺少对象 '+path)
        buf = fp.read_bytes()
        digest = hashlib.sha1(b'blob '+str(len(buf)).encode()+b'\0'+buf,usedforsecurity=False).hexdigest()
        require(digest == oid and len(buf) == size, repo+' 文件完整性不符 '+path)
        require(not tool['embedded'](repo,path,buf,oid), repo+' 需复核内嵌数据 '+path)
    reasons = Counter(reason for _, _, reason in skipped)
    return {**current, '原始路径':len(paths), '最长绝对路径字符数':longest,
            '排除原因':dict(reasons), '核验':'通过'}


if __name__ == '__main__':
    start = time.perf_counter()
    selected = load(tool['CONFIG'])
    with ThreadPoolExecutor(max_workers=4) as pool:
        results = list(pool.map(verify,selected))
    totals = {key:sum(item[key] for item in results) for key in ('原始路径','files','bytes','excluded')}
    report = {'时间':datetime.now().astimezone().isoformat(), '用时秒':round(time.perf_counter()-start,3),
              '核验':'已将实际提交目录树逐项与纳入、排除记录核对。检查了快照中的所有文件、Git blob OID、字节数、只读属性、已知内嵌媒体规则与对象缓存。',
              '局限':'内嵌资源依赖格式特征识别，并非对未来任意编码的许可或内容证明。LFS 聚合统计仅代表指针，未获取媒体实体。',
              '已排除内嵌来源路径':sum(map(len, tool['RESTRICTED'].values())),
              '已排除内嵌唯一对象':len(tool['KNOWN_IDS']), '汇总':totals, '来源':results}
    tool['store'](tool['ROOT']/'同步与质检报告'/'原始仓库核验.json', report)
    print('离线核验通过',len(results),'库',totals,'耗时',report['用时秒'],'秒')
