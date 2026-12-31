"""同步已选 GitHub 仓库。只取树和白名单文件，不检出或运行仓库。"""
from pathlib import Path
from concurrent.futures import ThreadPoolExecutor, as_completed
import argparse, json, os, re, subprocess, sys, time, hashlib, stat, io

ROOT = Path(__file__).resolve().parent.parent
DIR = ROOT / '原始仓库'
CONFIG = Path(__file__).with_name('取源清单.json')
SKIP_CONFIG = Path(__file__).with_name('取源排除.json')
RESTRICTED = json.loads(SKIP_CONFIG.read_text('utf8'))
KNOWN_IDS = {item['oid']:item['reason'] for rows in RESTRICTED.values() for item in rows.values()}
ENV = {k:v for k,v in os.environ.items() if not k.upper().startswith('GIT_')}
ENV.update(GIT_CONFIG_NOSYSTEM='1', GIT_CONFIG_GLOBAL=os.devnull, GIT_TERMINAL_PROMPT='0',
           GIT_LFS_SKIP_SMUDGE='1', GIT_NO_LAZY_FETCH='1')
# Git for Windows 使用 OpenSSL；Linux 发行版的 Git 可能仅编入 GnuTLS，沿用其默认后端。
TLS = ['-c','http.sslBackend=openssl'] if os.name=='nt' else []
GIT = ['git',*TLS,'-c','http.version=HTTP/1.1',
       '-c','core.hooksPath='+str(DIR/'禁用钩子'),'-c','core.longpaths=true',
       '-c','fetch.recurseSubmodules=false','-c','protocol.allow=never',
       '-c','protocol.https.allow=always','-c','credential.helper=','-c','gc.auto=0']

def git(cwd,*args,data=None,network=False):
    # 从其他 Windows 账户迁过来的旧对象库可能仍为原账户所有。
    # 只对本次 git 子进程信任规范路径及配置均符合内置模板的裸库。
    command=GIT
    if cwd.name == '对象库.git' and cwd.parent.parent == DIR and cwd.resolve() == cwd:
        config=cwd/'config'
        if config.resolve() == config and config.is_file():
            lines=[s.strip() for s in config.read_text('utf8').splitlines()]
            base=['[core]', 'repositoryformatversion = 1', 'filemode = false', 'bare = true',
                  'symlinks = false', 'ignorecase = true', '[remote "origin"]']
            for repo in json.loads(CONFIG.read_text('utf8')):
                if cwd.parent.name != repo.replace('/', '__'):
                    continue
                expected=base+['url = https://github.com/'+repo+'.git', 'tagOpt = --no-tags',
                               'promisor = true', 'partialclonefilter = blob:none']
                if lines == expected:
                    command=GIT+['-c','safe.directory='+cwd.as_posix()]
                break
    for i in range(3):
        try:
            p = subprocess.run(command+list(args),cwd=cwd,input=data,capture_output=True,env=ENV,timeout=900 if network else 120)
            if p.returncode == 0:
                return p.stdout
            error=p.stderr.decode(errors='replace')[-500:]
        except subprocess.TimeoutExpired:
            error='超时'
        if not network or i==2: raise RuntimeError(error)
        print(cwd.parent.name,'网络请求失败，重试',i+1,error,file=sys.stderr,flush=True)
        time.sleep(i+1)

def store(path,obj):
    payload = json.dumps(obj,ensure_ascii=False,indent=2)+'\n'
    if path.is_file() and path.read_text('utf8') == payload: return
    path.parent.mkdir(parents=True,exist_ok=True)
    tmp = path.with_suffix('.写入中')
    tmp.write_text(payload,encoding='utf8')
    tmp.replace(path)

EXT = set(('html htm js mjs cjs jsx css scss sass less ts mts cts tsx json jsonc yaml yml py sh ps1 '
           'md mdx mdc txt xml lock toml webmanifest astro vue svelte glsl vert frag wgsl sql prisma '
           'snap patch tf awk dockerfile sha256 jsonl geojson code-snippets alt rs c cpp h hpp go '
           'java kt swift rb rst graphql gql').split())
NAMES = set(('.gitignore .gitattributes .gitkeep .editorconfig .assetsignore .prettierrc .prettierignore '
             '.npmignore .npmrc .swcrc .nvmrc .bun-version .dockerignore .eslintignore dockerfile '
             'dockerfile.test dockerfile.render dockerfile.example gitignore codeowners _headers _redirects pre-commit '
             'pre-push commit-msg version .vue funding-manifest-urls').split())

def excluded(repo,name,mode,oid=None):
    if mode not in ['100644','100755']: return '链接或子模块，仅记录'
    parts = name.lower().split('/')
    if any(not p or p in ['..','.','.git'] or p[-1] in '. ' or
           re.search(r'[<>:"\\|?*\x00-\x1f]',p) or re.fullmatch(r'(aux|con|prn|nul|com\d|lpt\d)(\..*)?',p)
           for p in parts): return 'Windows 路径不兼容'
    if name in RESTRICTED.get(repo,{}): return RESTRICTED[repo][name]['reason']
    if oid in KNOWN_IDS: return KNOWN_IDS[oid]
    if oid=='fea2ca25b5d492ec1231f9903fca7afecce18975': return '二进制文件，仅记录'
    if repo=='lucide-icons/lucide' and re.fullmatch(r'icons/[\w.-]+\.svg',name):
        return None
    if repo=='DavidHDev/react-bits' and (name.startswith(('public/r/Sound','src/sounds/','public/rbp/'))):
        return '音效或另行授权资源，仅记录'
    base=parts[-1]
    if base in NAMES or base.rsplit('.',1)[-1] in EXT and '.' in base: return None
    if base.endswith(('.tsx.out','.vue.out','.mts.bak','.env.example','.dockerignore')): return None
    if re.fullmatch(r'(licen[cs]e|notice|copying|third.party.notices)([-_][\w-]+)?',base): return None
    return '媒体、二进制或用途未确认，仅记录'

def batch(oids):
    return ('\n'.join(oids)+'\n').encode()

def embedded(repo,name,buf,oid=None):
    if repo=='DavidHDev/react-bits' and name=='src/tools/sound-lab/sounds/samples.js':
        return '内嵌键盘音效样本，不纳入视觉库'
    if re.search(rb'\b(?:SUQz[ABCD]|UklGR[\w+/]{6}XQVZF|T2dnUw|ZkxhQw)[a-zA-Z0-9/+]{200,}',buf):
        return '内嵌音频编码，未核实媒体许可'
    matches=set(re.findall(rb'data:([a-zA-Z0-9_+.-]+/[a-zA-Z0-9_+.-]+);base64,[a-zA-Z0-9/+]{96}',buf,re.I))
    kinds={m.lower() for m in matches}-{b'image/svg+xml',b'application/json'}
    if (repo=='paper-design/shaders' and name=='packages/shaders/src/get-shader-noise-texture.ts'
            and oid=='cd849379e974b11868ce1e61d4c707d27c799ece'):
        kinds.discard(b'image/png')   # 128×128 噪声采样表，着色器的程序数据
    if (repo=='heygen-com/hyperframes' and name=='docs/public/catalog/blocks/glass-shard-title.json'
            and oid=='f2e6b39dbbc415b87887d673b6aad80591ccdb7b'):
        kinds.discard(b'image/vnd.radiance')  # CREDITS.md 明确为 Ferndale Studio 01，CC0
    if kinds:
        return '未核实内嵌媒体授权，'+','.join(sorted(k.decode() for k in kinds))
    if name.endswith(('-otf.json','-ttf.json')): return '内嵌字体文件，未核实该版本许可'

def packids(cache,idx):
    raw=git(cache,'show-index',data=idx.read_bytes())
    return {line.split()[1].decode() for line in raw.splitlines()}

def discard_objects(cache,forbidden):
    """只精简本程序的对象包。重打包并逐个确认保留对象后，移除含排除对象的旧包。"""
    if not forbidden: return
    cache=cache.resolve()
    folder=(cache/'objects'/'pack').resolve()
    if (cache.parent.parent!=DIR.resolve() or cache.name!='对象库.git'
            or folder!=cache/'objects'/'pack'): raise ValueError('对象包目录越界')
    old=[]
    keep=set()
    covered=set()
    for idx in folder.glob('pack-*.idx'):
        if not re.fullmatch(r'pack-[0-9a-f]{40}\.idx',idx.name): raise ValueError('对象包名称未通过校验')
        oids=packids(cache,idx)
        if oids&forbidden or not oids:
            old.append(idx)
            keep.update(oids-forbidden)
        else:
            covered.update(oids)
    keep-=covered
    if keep:
        digest=git(cache,'pack-objects','--no-reuse-delta','--threads=2','objects/pack/pack',
                   data=batch(sorted(keep))).decode().strip()
        if not re.fullmatch('[a-f0-9]{40}',digest): raise ValueError('无法确认新对象包')
        idx=folder/('pack-'+digest+'.idx')
        if idx in old or packids(cache,idx)!=keep: raise ValueError('重建对象包的范围不符')
        git(cache,'verify-pack',str(idx))
        idx.with_suffix('.promisor').touch()
    for idx in old:
        for ext in ['.idx','.promisor','.rev','.pack']:
            path=idx.with_suffix(ext)
            if path.is_file():
                if path.resolve()!=path: raise ValueError('对象文件不可为链接')
                path.chmod(stat.S_IWRITE)
                path.unlink()

def fetch_objects(cache,ids,repo):
    sizes=git(cache,'cat-file','--batch-check',data=batch(ids)).splitlines()
    need=[line.split()[0].decode() for line in sizes if line.endswith(b' missing')]
    if not need: return
    print(repo,'取回',len(need),'个缺少的源码对象',flush=True)
    for pos in range(0,len(need),3000):
        git(cache,'-c','fetch.negotiationAlgorithm=noop','fetch','--filter=blob:none','--no-tags',
            '--no-write-fetch-head','--no-recurse-submodules','--stdin','origin',
            data=batch(need[pos:pos+3000]),network=True)

def longpath(path):
    return Path('\\\\?\\'+str(path)) if os.name=='nt' and not str(path).startswith('\\\\?\\') else path

def materialize(base,cache,files,info):
    repo,commit=info['repo'],info['commit']
    target=longpath(base/'版本'/commit)
    record=base/'记录'/(commit+'.json')
    previous=json.loads(record.read_text('utf8')) if record.is_file() else {}
    if previous and target.is_dir():
        summary=previous['summary']
        print(repo,'沿用',commit,flush=True)
        return {**summary,'branch':info['branch']}
    allow={}
    skip=[]
    seen=set()
    denied={}
    for path in (base/'记录').glob('*.json'):
        # 新版本沿用已经确认的过滤结论，文件重命名也按 OID 识别。
        for _,oid,why in json.loads(path.read_text('utf8'))['excluded']:
            if '内嵌' in why or why=='二进制文件，仅记录': denied[oid]=why
    for name,oid,mode in files:
        reason=excluded(repo,name,mode,oid) or denied.get(oid)
        if reason:
            skip.append([name,oid,reason])
            continue
        if name.casefold() in seen: raise ValueError('大小写冲突 '+name)
        seen.add(name.casefold())
        allow.setdefault(oid,[]).append(name)
    ids=list(allow)
    if not ids: raise ValueError('无可收录文件')
    fetch_objects(cache,ids,repo)
    total=0
    rows=[]
    forced=set()
    temp=target.with_name(commit+'.构建中')
    temp.mkdir(parents=True,exist_ok=True)
    folders=set()
    for pos in range(0,len(ids),200):
        subset=ids[pos:pos+200]
        stream=io.BytesIO(git(cache,'cat-file','--batch',data=batch(subset)))
        for oid in subset:
            header=stream.readline()
            key,kind,size=header.split()
            buf=stream.read(int(size))
            if (key.decode()!=oid or kind!=b'blob' or stream.read(1)!=b'\n' or
                hashlib.sha1(b'blob '+size+b'\0'+buf,usedforsecurity=False).hexdigest()!=oid):
                raise ValueError('对象完整性检查失败 '+oid)
            for name in allow[oid]:
                if buf.startswith(b'version https://git-lfs.github.com/spec/'):
                    skip.append([name,oid,'LFS 指针，仅记录，不获取实体'])
                    continue
                # 该版本模板串用字面 NUL 分隔项目名与文件名，保留原文。
                known_text = (repo=='heygen-com/hyperframes' and oid=='fc0747e7bc39868f36c25daf7811e7329cc7ef05')
                if b'\0' in buf[:8192] and not known_text:
                    skip.append([name,oid,'二进制文件，仅记录'])
                    forced.add(oid)
                    continue
                reason=embedded(repo,name,buf,oid)
                if reason:
                    skip.append([name,oid,reason])
                    forced.add(oid)
                    continue
                out=temp/name
                if out.parent not in folders:
                    out.parent.mkdir(parents=True,exist_ok=True)
                    folders.add(out.parent)
                if out.exists():
                    if out.read_bytes()!=buf: raise ValueError('暂存文件冲突 '+name)
                else:
                    with out.open('xb') as f: f.write(buf)
                out.chmod(stat.S_IREAD)
                rows.append([name,oid,len(buf)])
                total+=len(buf)
    summary={**info,'files':len(rows),'bytes':total,'excluded':len(skip)}
    store(record,{'summary':summary,'included':rows,'excluded':skip})
    discard_objects(cache,forced-{row[1] for row in rows})
    temp.rename(target)
    print(repo,commit[:10],len(rows),'个文件',total,'字节；未收录',len(skip),flush=True)
    return summary

def remote_head(url):
    ref=git(ROOT,'ls-remote','--symref',url,'HEAD',network=True).decode()
    branch=re.search(r'ref: refs/heads/([^\t]+)\tHEAD',ref)
    commit=re.search(r'([a-f0-9]{40})\tHEAD',ref)
    if not branch or not commit: raise ValueError('无法确定默认分支或提交')
    return branch.group(1),commit.group(1)

def sync(repo,options):
    started = time.perf_counter()
    base = DIR / repo.replace('/','__')
    cache = base / '对象库.git'
    url = 'https://github.com/'+repo+'.git'
    current=base/'当前.json'
    old=json.loads(current.read_text('utf8')) if current.exists() else {}
    if options.check_only:
        branch,commit=remote_head(url)
        changed=(branch,commit)!=(old.get('branch'),old.get('commit'))
        print(repo,branch,commit,'有变化' if changed else '无变化',flush=True)
        return changed
    if base.resolve()!=base or cache.resolve()!=cache: raise ValueError('仓库目录不可指向项目外')
    base.mkdir(parents=True,exist_ok=True)
    if (cache/'HEAD').is_file() and git(cache,'remote','get-url','origin').decode().strip()!=url:
        raise ValueError('对象库远程地址与已配置来源不一致')
    if options.local:
        tree=json.loads((base/'目录树.json').read_text('utf8'))
        branch,commit=tree['branch'],tree['commit']
    elif not (cache/'HEAD').is_file():
        git(base,'clone','--bare','--no-checkout','--filter=blob:none','--no-tags','--depth=1',
            '--template=',url,cache.name,network=True)
        branch = git(cache,'symbolic-ref','--short','HEAD').decode().strip()
        commit = git(cache,'rev-parse','HEAD').decode().strip()
    else:
        branch,commit=remote_head(url)
        if (not options.trees and (old.get('branch'),old.get('commit'))==(branch,commit)
                and (base/'记录'/(commit+'.json')).is_file() and (base/'版本'/commit).is_dir()):
            print(repo,'沿用',commit,flush=True)
            return old
        prior = base/'目录树.json'
        if not prior.exists() or json.loads(prior.read_text('utf8'))['commit'] != commit:
            git(cache,'fetch','--no-tags','--depth=1','--filter=blob:none','origin',
                '+'+commit+':refs/snapshots/'+commit,network=True)
    if not re.fullmatch('[0-9a-f]{40}',commit): raise ValueError('提交错误')
    records = git(cache,'ls-tree','-rz',commit).split(b'\0')
    files = []
    for line in records:
        if not line: continue
        meta,name = line.split(b'\t',1)
        mode,kind,oid = meta.decode().split()
        files.append([name.decode(),oid,mode])
    info = dict(repo=repo,branch=branch,commit=commit,url=url)
    store(base/'目录树.json',{**info,'entries':files})
    print(repo,branch,commit[:10],len(files),'条路径',round(time.perf_counter()-started,1),'s',flush=True)
    if not options.trees:
        return materialize(base,cache,files,info)

def publish(results):
    # 所有仓库取源成功后再替换各自的指针。索引由上层另作整批原子发布。
    originals={}
    try:
        for repo,summary in sorted(results.items()):
            path=DIR/repo.replace('/','__')/'当前.json'
            before=json.loads(path.read_text('utf8')) if path.is_file() else None
            if before!=summary:
                originals[path]=before
                store(path,summary)
    except BaseException:
        for path,before in originals.items():
            if before is None: path.unlink(missing_ok=True)
            else: store(path,before)
        raise
    print('更新仓库指针',len(originals),'个，沿用',len(results)-len(originals),'个',flush=True)

def main():
    started=time.perf_counter()
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--repo',help='仓库名，例如 csuyincs-creator/dawnui')
    parser.add_argument('--trees',action='store_true',help='仅记录树')
    parser.add_argument('--local',action='store_true',help='复用已获取的树')
    parser.add_argument('--check-only',action='store_true',help='仅核对远端默认分支与提交。无变化返回 0，有变化返回 2，失败返回 1')
    parser.add_argument('--jobs',type=int,default=5)
    options=parser.parse_args()
    if options.check_only and (options.trees or options.local): parser.error('核对时不可指定 --local 或 --trees')
    if not 1<=options.jobs<=16: parser.error('并发数应在 1 到 16 之间')
    config=json.loads(CONFIG.read_text('utf8'))
    if len(set(r.lower() for r in config))!=len(config): parser.error('配置有重复')
    for repo in config:
        if not re.fullmatch(r'[a-zA-Z0-9][a-zA-Z0-9-]*/[a-zA-Z0-9][a-zA-Z0-9_.-]*',repo) or repo.endswith('.'):
            parser.error('无效仓库 '+repo)
    if options.repo and options.repo not in config: parser.error('不在清单中')
    errors=[]
    results={}
    with ThreadPoolExecutor(max_workers=options.jobs) as pool:
        pending={pool.submit(sync,repo,options):repo for repo in config if not options.repo or options.repo==repo}
        for task in as_completed(pending):
            try: results[pending[task]]=task.result()
            except Exception as e:
                print(pending[task],'失败',e,file=sys.stderr,flush=True)
                errors.append(pending[task])
    if errors: print('未发布。失败仓库','、'.join(errors),file=sys.stderr)
    elif not options.check_only and not options.trees: publish(results)
    print('本轮耗时',round(time.perf_counter()-started,3),'秒')
    if errors: return 1
    if options.check_only and any(results.values()): return 2
    return 0

if __name__=='__main__':
    sys.exit(main())
