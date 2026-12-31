"""在项目内隔离的临时工作区，使用本地合成的 Git 历史验收取源，不接触正式数据。"""
from datetime import datetime
from pathlib import Path
import json
import runpy
import shutil
import subprocess
import sys
import tempfile

TOOLS = Path(__file__).resolve().parent
REPORT = TOOLS.parent/'同步与质检报告'
workspace = Path(tempfile.mkdtemp(prefix='取源模拟 临时工作区 ',dir=REPORT))
print('本轮临时工作区',workspace,flush=True)
project = workspace/'中文 空格 设计库'
folder = project/'维护工具'
folder.mkdir(parents=True)
for name in ('取源.py','取源排除.json'):
    shutil.copyfile(TOOLS/name,folder/name)
tool = runpy.run_path(str(folder/'取源.py'))
tool['store'](folder/'取源清单.json',['local-test/library'])
base = project/'原始仓库'/'local-test__library'
base.mkdir(parents=True)
cache = base/'对象库.git'
git = tool['git']
git(base,'init','--bare','--template=',cache.name)
git(cache,'remote','add','origin','https://github.com/local-test/library.git')
# 即使测试输入意外缺对象，禁止创建远程连接。
git(cache,'config','remote.origin.uploadpack','disabled')
env=tool['ENV'].copy()
env['HTTPS_PROXY']='http://127.0.0.1:1'
env['https_proxy']=env['HTTPS_PROXY']
env['NO_PROXY']=env['no_proxy']=''
chain = '/'.join('这是中文和 空格目录 '+str(i) for i in range(18))
path1 = chain+'/示例.ts'
path2 = chain+'/更名.ts'
checks=[]


def check(label,ok):
    if not ok: raise ValueError(label)
    checks.append(label)


def stage(content, parent=None):
    git(cache,'read-tree','--empty')
    oids={}
    for rel,data in content.items():
        oid=git(cache,'hash-object','-w','--stdin',data=data).decode().strip()
        git(cache,'update-index','--add','--cacheinfo','100644,'+oid+','+rel)
        oids[rel]=oid
    tree=git(cache,'write-tree').decode().strip()
    args=['-c','user.name=Fixture','-c','user.email=fixture@example.invalid','commit-tree',tree,'-m','fixture']
    if parent: args.extend(['-p',parent])
    sha=git(cache,*args).decode().strip()
    git(cache,'update-ref','refs/heads/main',sha)
    git(cache,'symbolic-ref','HEAD','refs/heads/main')
    # 初始包与远端按需下载的对象包结构一致，避免保留松散对象。
    git(cache,'repack','-adq')
    tool['store'](base/'目录树.json',{'branch':'main','commit':sha})
    return sha,oids


def execute(success=True):
    proc=subprocess.run([sys.executable,'-I','-B','-X','utf8',str(folder/'取源.py'),'--local'],
                        cwd=project,capture_output=True,encoding='utf8',env=env,timeout=90)
    if (proc.returncode==0)!=success: raise ValueError(proc.stdout+proc.stderr)
    return proc


def snapshot(commit):
    return tool['longpath'](base/'版本'/commit)


def current():
    return json.loads((base/'当前.json').read_text('utf8'))


def verify():
    # 仅用重复字母构造占位符，绝不包含有效音视频。
    fake=b'const marker="data:image/png;base64,'+b'A'*150+b'"'
    data=b'export const abc = 1;\r\n'
    v1,oids=stage({path1:data,'README.md':b'fixture','内嵌占位.html':fake,'音频占位.mp3':b'no media'})
    execute()
    full_path=base/'版本'/v1/path1
    check('中文和空格的超长路径原样回读',len(str(full_path))>260 and (snapshot(v1)/path1).read_bytes()==data)
    check('仅保留源码与文档',current()['files']==2 and current()['excluded']==2)
    denied=git(cache,'cat-file','--batch-check',data=tool['batch']([oids['内嵌占位.html']]))
    check('拒绝内嵌占位内容并精简缓存',denied.endswith(b' missing\n'))
    stamp=(base/'当前.json').stat().st_mtime_ns
    cycle=execute()
    check('同一提交无重复写入或取回',stamp==(base/'当前.json').stat().st_mtime_ns and '取回' not in cycle.stdout)
    # 第二个快照使用另一组已许可文件。新包不尝试补全旧版拒绝的对象。
    alt=b'export const abc = 2;\r\n'
    # 已清理的占位源码在历史树中只有 ID，需要以本地占位字节临时补回才能重打完整测试包。
    git(cache,'hash-object','-w','--stdin',data=fake)
    v2,_=stage({path2:alt,'LICENSE':b'fixture-only','内嵌占位.html':fake},v1)
    execute()
    check('新增、删除、改名及变更后旧版本仍能读取',current()['commit']==v2
          and (snapshot(v1)/path1).read_bytes()==data and (snapshot(v2)/path2).read_bytes()==alt
          and not (snapshot(v2)/'README.md').exists() and (snapshot(v2)/'LICENSE').is_file())
    tool['store'](base/'目录树.json',{'branch':'main','commit':'0'*40})
    execute(False)
    check('取源失败不改变当前指针',current()['commit']==v2)
    check('拒绝越界路径、保留设备名和链接',all(tool['excluded']('local-test/library',p,mode)
          for p,mode in [('../越界.ts','100644'),('CON.ts','100644'),('重定向.ts','120000')]))
    result={'时间':datetime.now().astimezone().isoformat(),'范围':'本地合成 Git 数据，仅在独立副本运行取源.py --local',
            '绝对路径字符数':len(str(full_path)),'通过':checks,'本轮工作区':workspace.name}
    tool['store'](REPORT/'取源模拟验收.json',result)
    print(result)


if __name__=='__main__':
    verify()
