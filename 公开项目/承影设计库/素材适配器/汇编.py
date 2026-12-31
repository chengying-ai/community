"""只导入本项目适配器。上游是只读输入，永不加入 sys.path。"""
import sys, json, hashlib, re, time, os, importlib, collections
from pathlib import Path
A = Path(__file__).resolve().parent
BASE = A.parent
INDEX = BASE / '素材索引'
WORK = BASE / '预览工坊'
CACHE = BASE / '预览缓存'
sys.path.insert(0,str(A))
from 净化 import clean

def load(p):
    return json.loads(p.read_text('utf-8-sig'))
def dump(value):
    return json.dumps(value,ensure_ascii=False,sort_keys=True,separators=(',',':'))
def save(p,s):
    p.parent.mkdir(parents=True,exist_ok=True)
    if p.exists() and p.read_bytes()==s: return
    temp=p.with_suffix('.生成中')
    temp.write_bytes(s)
    os.replace(temp,p)
def digest(b):
    return hashlib.sha256(b).hexdigest()
def within(root,file):
    path=(root / file).resolve(strict=True)
    if not path.is_relative_to(root) or not path.is_file():
        raise ValueError('越界路径 '+file)
    return path
def check_license(root,lic):
    data=dict(lic)
    missing=[]
    if lic.get('reviewed_commit') and root.name!=lic['reviewed_commit']:
        def documents(commit):
            path=root.parent.parent/'记录'/(commit+'.json')
            if not path.is_file():
                # 新装机器没有上次审查的完整取源记录，只带核验过的文件名及对象编号。
                baseline=A/'许可文件基线.json'
                return load(baseline).get(commit,{}) if baseline.exists() else {}
            return {p:h for p,h,_ in load(path)['included'] if re.search(r'(?i)(?:^|/)(?:licen[cs]e|notice|ofl|copying|credits|third.party|copyright)(?:[_.-]|$)',p)}
        old,new=documents(lic['reviewed_commit']),documents(root.name)
        missing.extend(p for p in old.keys()|new.keys() if old.get(p)!=new.get(p))
    for x in lic.get('evidence',[]):
        try:
            b=within(root,x['path']).read_bytes()
            if hashlib.sha1(b'blob %d\0'%len(b)+b,usedforsecurity=False).hexdigest()!=x['sha']:
                missing.append(x['path'])
        except FileNotFoundError:
            missing.append(x['path'])
    if missing or not data.get('evidence'):
        data.update(name='授权待复核',group='未确认',commercial='未经核验',redistribution='未经核验',
                    notes='许可证据缺失或已变化，限私人核对。'+'、'.join(missing))
    return data

def resources():
    bundles=collections.defaultdict(dict)
    styles={}
    files={}
    def copy(p):
        if p not in files:
            b=p.read_bytes()
            key=digest(b)
            path=CACHE/'资源'/key
            if not path.exists() or digest(path.read_bytes())!=key: save(path,b)
            files[p]=key
        return files[p]
    # 只启用通过独立浏览器检查的固定版本。候选文件不会自动进入运行环境。
    release=WORK/'补齐'/'发布清单.json'
    if release.exists():
        for item in load(release):
            key=(item['repo'],item['commit'])
            identity=dump([item['key'],item['label'],item['entry']])
            out={k:item[k] for k in ('preview','reason','html','script','runtime','sheet') if k in item}
            for k in ('script','runtime','sheet'):
                if not out.get(k): continue
                if not re.fullmatch('[0-9a-f]{64}',out[k]):raise ValueError('非法预览资源键')
                path=CACHE/'资源'/out[k]
                if path not in files:
                    if digest(path.read_bytes())!=out[k]:raise ValueError('预览缓存已变化 '+out[k])
                    files[path]=out[k]
            bundles[key][identity]=out
    for p in sorted((WORK/n for n in ('交互清单.json','晨光清单.json','帧动画清单.json') if (WORK/n).is_file())):
        for row in load(p):
            key=(row['repo'],row['commit'])
            out={k:row[k] for k in ['html','preview','reason'] if k in row}
            out.setdefault('html','<div id="root"></div>')
            out.setdefault('reason','固定版本已审查的本地预览')
            for n in ['script','runtime','css']:
                if row.get(n):
                    out['sheet' if n=='css' else n]=copy(within(WORK,row[n]))
            if not out.get('script') or out['preview'] not in ('交互','播放','静态'):
                raise ValueError(f'异常打包记录 {p}')
            bundles[key][row['entry']]=out
    for p in (A/'样式').glob('*.json'):
        if p.stem not in ('界面','晨光','银河'): continue
        row=load(p)
        sheet=p.with_suffix('.css')
        data=sheet.read_text('utf8')
        if re.search(r"(?i)</style|@import\b|@font-face|image-set\s*\(|url\s*\(\s*['\"]?(?:https?:|//|file:)",data):
            raise ValueError('共享样式含外部引用 '+str(sheet))
        styles[(row['repo'],row['commit'])]=copy(sheet)
    # 单独复核过的等效提交只复用已有的内容，不给未核验的后续提交放行。
    approved=WORK/'预览复核.json'
    if approved.is_file():
        for pair in load(approved):
            before=(pair['repo'],pair['base'])
            now=(pair['repo'],pair['commit'])
            if before in bundles:
                bundles[now]={**bundles[before],**bundles[now]}
    return bundles,styles

def prepare():
    begin=time.perf_counter()
    config=load(BASE/'维护工具/取源清单.json')
    policies=load(A/'授权.json')
    routes=load(A/'分派.json')
    bundles,styles=resources()
    sources=[]
    for repo in config:
        if not re.fullmatch(r'[\w.-]+/[\w.-]+',repo) or '..' in repo: raise ValueError(repo)
        base=BASE/'原始仓库'/repo.replace('/','__')
        meta=load(base/'当前.json')
        commit=meta['commit']
        assert meta['repo']==repo and re.fullmatch('[0-9a-f]{40}',commit)
        root=base/'版本'/commit
        policy=check_license(root,policies.get(repo,{}))
        name=routes[repo]
        assert name.isidentifier()
        key=(repo,commit)
        batch=bundles[key]
        style=styles.get(key)
        deps=b''.join(f.read_bytes() for f in [Path(__file__),A/'净化.py',A/(name+'.py')])
        signature=digest(deps+dump([repo,commit,batch,style,meta['bytes'],meta['files']]).encode())
        f=INDEX/'清单'/(signature+'.jsonl')
        if not f.exists():
            record=load(base/'记录'/(commit+'.json'))
            valid=set(r[0] for r in record['included'])
            excluded={r[0]:r[2] for r in record['excluded']}
            produced=[]
            seen=set()
            selected=set()
            for d in importlib.import_module(name).extract(repo,root):
                d=dict(d)
                d['repo']=repo
                entry=d['entry']
                if entry in excluded:
                    print('已排除入口',repo,entry,excluded[entry])
                    continue
                if d.get('tailwind') and not style:
                    d['html']=''
                    d['reason']='缺少本提交的本地样式'
                identity=dump([d['key'],d.get('label','默认'),entry])
                if identity in batch:
                    pv=batch[identity]
                    selected.add(identity)
                elif entry in batch:
                    pv=batch[entry]
                    selected.add(entry)
                else:
                    pv=clean(d)
                    if d.get('tailwind') and style: pv['sheet']=style
                for k in ('css','html','svg','tailwind','script','runtime','sheet','preview'):
                    d.pop(k,None)
                d.update(pv)
                if entry not in valid: raise ValueError(f'未收录入口 {repo} {entry}')
                names=list(dict.fromkeys([entry]+list(d.get('files',[]))))
                missing=[n for n in names if n not in valid]
                if missing: raise ValueError(f'缺少实现文件 {repo} {missing[:3]}')
                d['files']=names
                d['dependencies']=sorted(set(d.get('dependencies',[])))
                d['tags']=list(dict.fromkeys(t.strip() for t in d.get('tags',[]) if t.strip()))
                d.setdefault('description','')
                d.setdefault('label','默认')
                ident=(d['key'],d['label'],entry)
                if ident in seen: raise ValueError(f'实现重复 {repo} {ident}')
                seen.add(ident)
                produced.append(dump(d))
            if not produced: raise ValueError('无任何素材 '+repo)
            if len(selected)!=len(batch): print('预览未匹配',repo,len(batch)-len(selected),list(set(batch)-selected)[:3])
            save(f,('\n'.join(produced)+'\n').encode())
            print(repo,len(produced),'个实现，已核验独立预览',len(selected),flush=True)
        sources.append({**meta,'license':policy,'manifest':signature})
    save(INDEX/'导入.json',dump(sources).encode())
    print('适配器完成',len(sources),'库',round(time.perf_counter()-begin,3),'秒')
if __name__=='__main__': prepare()
