"""只对已审核的预览包做离线逐项渲染，检验结果按候选的内容摘要复用。"""
from __future__ import annotations
from pathlib import Path
from functools import lru_cache
import re,hashlib,os,sys,asyncio,collections,time,json,argparse,io,math,secrets,traceback
from PIL import Image,ImageChops
from playwright.async_api import async_playwright

ROOT=Path(__file__).resolve().parents[1]
SUP=ROOT/'预览工坊/补齐'
REP=ROOT/'同步与质检报告/补齐'
TMP=ROOT/'预览缓存/离线测试'
ORIGIN='http://127.0.0.1:18765'
V='2026-12-31-03'
W,H=480,320
ART=ROOT/'预览缓存/封面'
ART.mkdir(parents=True,exist_ok=True)
def cover(r,ims):
    def score(im):
        sm=im.resize((80,54))
        return sm.entropy()+max(b-a for a,b in sm.getextrema())/165
    best=max(ims,key=score)
    path=ART/(r['id']+'.webp')
    tmp=path.with_suffix('.写入中')
    best.save(tmp,format="WEBP",quality=88,method=1)
    os.replace(tmp,path)
    return sha(path.read_bytes())
def load(p):return json.loads(p.read_text('utf-8-sig'))
def tojson(d):return json.dumps(d,sort_keys=True,ensure_ascii=False,separators=(',',':'))
def save(p,d):
    p.parent.mkdir(exist_ok=True,parents=True)
    b=(json.dumps(d,ensure_ascii=False,indent=1)+'\n').encode()
    if p.exists() and p.read_bytes()==b:return
    tmp=p.with_suffix('.生成中')
    tmp.write_bytes(b)
    os.replace(tmp,p)
def sha(b):return hashlib.sha256(b).hexdigest()
def checked(directory,path):
    out=(directory/path).resolve(strict=True)
    if not out.is_relative_to(directory) or not out.is_file():raise ValueError('预览资源路径越界')
    return out
@lru_cache(maxsize=120)
def raw(p,stamp):
    b=p.read_bytes()
    if len(b)>12*1024*1024:raise ValueError('单个文档资源超过 12 MiB')
    s=b.decode('utf8')
    return (sha(b),s)
def resource(p):return raw(p,p.stat().st_mtime_ns)
def view(d):
    if d.get('original'):
        return {name:resource(ROOT/'预览缓存/资源'/key)[1] if key else '' for name,key in d['original'].items()}
    obj=d['candidate']
    data={}
    for k in ['script','runtime','css']:
        if k in d['digests']:
            p=checked(SUP/d['folder'],obj[k])
            h,text=resource(p)
            if h!=d['digests'][k]:raise ValueError('质检期间产物已更新，请复测')
            data[k]=text
        else:data[k]=''
    return data
def candidates(file,items):
    folder=file.parent.name
    seen=set()
    for row in load(file):
        a=row['asset']
        if a in seen:raise ValueError(f'同一素材多条 {a}')
        seen.add(a)
        item=items[a]
        available={v['id']:v for v in item['implementations']}
        v=available[row['id']]
        if row['preview'] not in ('交互','播放','静态','源码'):raise ValueError(str(row)[:280])
        digests={}
        rec=dict(asset=a,id=v['id'],repo=v['repo'],entry=v['entry'],commit=v['commit'],hash=v['hash'],folder=folder,
            preview=row['preview'],reason=row['reason'],digests=digests,candidate=row)
        if row['preview']!='源码':
            try:
                html=row.get('html','<div id="root"></div>')
                if re.search(r'(?i)<(?:script|iframe|frame|object|embed|base|meta|link|audio|video|form|portal)\b|\son[a-z]+\s*=|\s(?:href|src|action)\s*=\s*["\']?(?:https?:|file:|javascript:|//)',html):
                    raise ValueError('外层 HTML 含脚本、表单或外部引用')
                for n in ['script','runtime','css']:
                    if not row.get(n):continue
                    p=checked(file.parent,row[n])
                    h,s=resource(p)
                    if (n=='css' and '</style' in s.lower()) or (n!='css' and '</script' in s.lower()):raise ValueError('内联代码存在 HTML 结束边界')
                    if n=='css' and re.search(r'(?i)@import\s+|url\(\s*["\']?(?:https?:|file:|//)',s):raise ValueError('样式仍依赖外部资源')
                    digests[n]=h
                if not row.get('script') and not row.get('html'):raise ValueError('未提供渲染入口')
            except Exception as e:
                rec.update(problem=str(e)[:200])
        rec['key']=sha(tojson([V,rec['id'],rec['hash'],digests,row.get('html',''),row['preview'],rec.get('problem')]).encode())
        yield rec
def document(d):
    res=view(d)
    html=d['candidate'].get('html','<div id="root"></div>')
    policy="default-src 'none'; base-uri 'none'; frame-ancestors 'self'; connect-src 'none'; form-action 'none'; style-src 'unsafe-inline'; img-src data:; object-src 'none'; worker-src 'none'; frame-src 'none'; "
    scripts=''
    if d['id'] in ('171e1d287bef85d9298571ea','a37d0c9db1c735249770ed60'):policy+='media-src data:; '
    if res['script']:
        nonce=secrets.token_hex(32)
        policy+=f"sandbox allow-scripts; script-src 'nonce-{nonce}'"
        scripts='<script nonce="'+nonce+'">window.__speed=1;window.__color="";\n'+res['runtime']+'\n;\n'+res['script']+'\n</script>'
    else:policy+="sandbox; script-src 'none'"
    pref='<!doctype html><html lang="zh-CN"><head><meta charset="utf-8"><meta name="referrer" content="no-referrer"><meta name="viewport" content="width=device-width,initial-scale=1"><style>\nhtml,body{width:100%;height:100%;margin:0}body{display:grid;place-items:center;overflow:hidden;color:#24272d;font-family:system-ui,"Microsoft Yahei",sans-serif;accent-color:#24272d}:root{--accent:#24272d;--speed:1}\n'
    s=pref+res['css']+'\n\n</style></head><body>'+html+scripts+'</body></html>'
    return dict(body=s,headers={'Content-Security-Policy':policy,'Cache-Control':'no-store','Referrer-Policy':'no-referrer','Content-Type':'text/html; charset=utf-8','X-Content-Type-Options':'nosniff','Cross-Origin-Resource-Policy':'same-origin'})
def dhash(im):
    pix=im.convert('L').resize((9,8),Image.Resampling.LANCZOS).tobytes()
    return f"{int(''.join('1' if pix[i]>pix[i-1] else '0' for i in range(1,72) if i%9),2):016x}"
INSPECT="""() => {
 const walk=root=>[...root.querySelectorAll('*')].flatMap(x=>x.shadowRoot?[x,...walk(x.shadowRoot)]:[x]);
 const elems=walk(document.body).filter(x=>!['SCRIPT','STYLE','TEMPLATE','DEFS','PATH','G'].includes(x.tagName.toUpperCase()));
 let storageBlocked=false,parentBlocked=false;
 try{void localStorage.length}catch(e){storageBlocked=e.name==='SecurityError'}
 try{void parent.document}catch(e){parentBlocked=e.name==='SecurityError'}
 const visible=elems.filter(x=>{const r=x.getBoundingClientRect(),s=getComputedStyle(x);
  return r.width>0&&r.height>0&&r.bottom>0&&r.right>0&&r.top<innerHeight&&r.left<innerWidth&&s.visibility!=='hidden'&&+s.opacity>0;});
 const text=document.body.innerText.trim().slice(0,150);
 return {offline:!navigator.onLine,isolated:self.origin==='null'&&storageBlocked&&parentBlocked,visible:visible.length,text:text.slice(0,90),media:visible.filter(e=>e.matches('canvas,svg,picture,img')).length,
 broken:elems.filter(e=>e.tagName==='IMG'&&e.complete&&!e.naturalWidth&&e.getAttribute('src')).length,
 activity:document.getAnimations().filter(x=>x.playState==='running').length,
 control:visible.filter(e=>e.matches('button,input,label,summary,textarea,select,[role=button],[role=switch],[tabindex]')||getComputedStyle(e).cursor==='pointer').length,
 resources:performance.getEntriesByType('resource').filter(r=>/^https?:/.test(r.name)).length};
}"""
def failure(r,why):return dict(asset=r['asset'],id=r['id'],key=r['key'],ok=False,issue=why[:280])
async def test(context,rows,deep=False,covers=False):
    cols=min(4,len(rows))
    width,height=W*cols,H*math.ceil(len(rows)/cols)
    p=await context.new_page()
    try:
        p.set_default_timeout(10000)
        await p.set_viewport_size({'width':width,'height':height})
        route_map={ORIGIN+'/preview/'+r['id']:document(r) for r in rows}
        wrapper=ORIGIN+'/__offline__'
        urls=list(route_map)
        body=f'<!doctype html><style>body{{display:grid;grid-template-columns:repeat({cols},{W}px);margin:0;background:#f5f5f2}}iframe{{width:{W}px;height:{H}px;border:0}}</style>'+''.join('<iframe sandbox="allow-scripts" referrerpolicy="no-referrer" src="'+u+'"></iframe>' for u in urls)
        route_map[wrapper]=dict(body=body,content_type='text/html')
        errs=[];other=[]
        def err(e):
            errs.append(str(e).replace('\n',' ')[:190])
        async def onreq(route):
            req=route.request
            if req.method=='GET' and req.resource_type=='document' and req.url in route_map:
                await route.fulfill(**route_map.pop(req.url))
            else:
                other.append(req.resource_type)
                await route.abort('blockedbyclient')
        def log(msg):
            if msg.type=='error' and re.search(r'(?i)(uncaught|securityerror|error:|invalid hook|refused to (load|connect|execute)|violates the following|React error #)',msg.text):err(msg.text)
        p.on('pageerror',err);p.on('console',log)
        await p.route('**/*',onreq)
        await p.goto(wrapper,wait_until='load')
        frames={f.url:f for f in p.frames}
        ordered=[frames[u] for u in urls]
        async def offline(f):
            if await f.evaluate('navigator.onLine'):
                try:
                    cd=await context.new_cdp_session(f)
                    await cd.send('Network.enable')
                    await cd.send('Network.emulateNetworkConditions',dict(offline=True,latency=0,downloadThroughput=0,uploadThroughput=0))
                except Exception: pass
        if not covers:await asyncio.gather(*(offline(f) for f in ordered))
        async def take():
            data=await p.screenshot(type='jpeg',quality=95,timeout=18000)
            im=Image.open(io.BytesIO(data)).convert('RGB')
            return [im.crop((x,y,x+W,y+H)) for i in range(len(rows)) for x,y in [(i%cols*W,i//cols*H)]]
        if any('script' in x['digests'] for x in rows):await asyncio.sleep(.62 if deep else .23)
        snaps=[await take()]
        if deep or any(r['preview']=='播放' for r in rows):
            await asyncio.sleep(1.04 if deep else .29)
            snaps.append(await take())
        if deep:
            await asyncio.sleep(.93)
            snaps.append(await take())
        checks=await asyncio.gather(*(f.evaluate(INSPECT) for f in ordered)) if not covers else [None]*len(rows)
        if other or (errs and not covers):
            if len(rows)>1:return None
            return [failure(rows[0],('异常 '+str(errs[:2]) if errs else '')+('外部请求被阻止 '+str(other[:3]) if other else ''))]
        out=[]
        for i,r in enumerate(rows):
            state=checks[i]
            ims=[s[i] for s in snaps]
            delta=max([0]+[sum(ImageChops.difference(ims[0],im).convert('L').histogram()[5:]) for im in ims[1:]])
            contrast=max(b-a for im in ims for a,b in im.getextrema())
            if covers:
                if contrast<6:out.append(failure(r,'无有效封面'))
                else:out.append(dict(asset=r['asset'],id=r['id'],key=r['key'],ok=True,cover=cover(r,ims),contrast=contrast))
                continue
            issue=''
            # 跨进程子帧的在线标志可能沿用主机值。浏览器离线、全请求拦截、禁网 CSP
            # 和独立源共同强制隔离；如有未授权请求，上面的 other 分支已判失败。
            if not state['isolated']:issue='未满足独立源和存储隔离条件'
            elif state['resources']:issue='包含被阻止或外部网络资源'
            elif state['broken']:issue='存在未能加载的图片'
            elif contrast<5:issue='在卡片尺寸取样画面为单色，未测到可显示内容'
            elif not state['visible'] and not state['text'] and not delta:issue='没有可见组件节点'
            elif re.search(r'(?i)minified react error|unhandled error|something went wrong|error rendering|runtime error|failed to render',state['text']):issue='组件显示运行错误 '+state['text']
            v=dict(id=r['id'],asset=r['asset'],key=r['key'],ok=not issue,contrast=contrast,delta=delta,frames=[dhash(im) for im in ims],**state)
            if issue:v['issue']=issue
            else:v['cover']=cover(r,ims)
            out.append(v)
        return out
    finally:
        await p.close()
async def process(args,folder,ctx):
    source=SUP/folder/'候选.json'
    if not source.exists():return
    proof=REP/(folder+'.json')
    past=load(proof)['results'] if proof.exists() else {}
    data={r['id']:r for r in load(SUP/'待补素材.json')}
    rows=list(candidates(source,data))
    done={};jobs=[]
    for d in rows:
        i=d['asset']
        if d['preview']=='源码':done[i]=failure(d,d['reason'])
        elif 'problem' in d:done[i]=failure(d,d['problem'])
        elif i in past and past[i]['key']==d['key'] and not (args.retry and not past[i]['ok']):done[i]=past[i]
        else:jobs.append(d)
    if args.limit:jobs=jobs[:args.limit]
    print(folder,'合计',len(rows),'实际测试',len(jobs),'沿用或未打包',len(done),flush=True)
    def record():
        stats=dict(total=len(rows),tested=len(done),ok=sum(x['ok'] for x in done.values()),failed=sum(not x['ok'] for x in done.values()))
        save(proof,dict(version=V,stats=stats,results=done))
        print(folder,stats,'已用',round(time.monotonic()-start,2),'秒',flush=True)
    if not jobs:record();return
    queue=asyncio.Queue()
    jobs.sort(key=lambda d:(d['preview'],d['digests'].get('runtime','')))
    n=args.batch if folder not in ['创意动效','晨光','视频模板','短视频'] else min(args.batch,5)
    for i in range(0,len(jobs),n):queue.put_nowait((jobs[i:i+n],0))
    async def work():
        while not queue.empty():
            batch,attempt=queue.get_nowait()
            try:
                result=await asyncio.wait_for(test(ctx,batch,attempt>=2),timeout=26)
            except Exception as ex:
                if len(batch)>1:result=None
                else:result=[failure(batch[0],'浏览器测试未完成 '+repr(ex)[:180])]
            if result is None:
                if len(batch)>2:
                    cut=len(batch)//2
                    for part in (batch[:cut],batch[cut:]):queue.put_nowait((part,1))
                else:
                    for r in batch:queue.put_nowait(([r],1))
                continue
            before=len(done)
            for r,v in zip(batch,result):
                if attempt<2 and ((not v['ok'] and '单色' in v.get('issue','')) or (v['ok'] and r['preview']=='播放' and v['delta']<8)):
                    queue.put_nowait(([r],2));continue
                done[v['asset']]=v
            if len(done)//100>before//100:record()
    await asyncio.gather(*(work() for _ in range(args.jobs)))
    record()

async def run(args):
    TMP.mkdir(parents=True,exist_ok=True)
    os.environ.update(TEMP=str(TMP),TMP=str(TMP),TMPDIR=str(TMP))
    async with async_playwright() as p:
        b=await p.chromium.launch(channel='chrome',headless=True,chromium_sandbox=True,timeout=15000,args=['--disable-background-networking','--disable-component-update','--disable-sync','--host-resolver-rules=MAP * ~NOTFOUND','--force-webrtc-ip-handling-policy=disable_non_proxied_udp'])
        print('独立 Chrome',b.version,flush=True)
        ctx=await b.new_context(offline=True,service_workers='block',accept_downloads=False,reduced_motion='no-preference')
        await ctx.route('**/*',lambda r:r.abort('blockedbyclient'))
        await ctx.route_web_socket('**/*',lambda w:w.close())
        try:
            for folder in (args.folders or [f.parent.name for f in sorted(SUP.glob('*/候选.json'))]):
                await process(args,folder,ctx)
        finally:
            await ctx.close();await b.close()
if __name__=='__main__':
    start=time.monotonic()
    ap=argparse.ArgumentParser()
    ap.add_argument('folders',nargs='*')
    ap.add_argument('--limit',type=int)
    ap.add_argument('--retry',action='store_true')
    ap.add_argument('--jobs',type=int,default=4)
    ap.add_argument('--batch',type=int,default=8)
    asyncio.run(run(ap.parse_args()))
