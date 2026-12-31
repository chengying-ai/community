"""把真实离线预览渲染成卡片封面，选择画面信息量较多的非空帧。"""
import os,json,asyncio,sqlite3,sys,collections,time,argparse
from pathlib import Path
import 补齐质检 as q
from 补齐质检 import ROOT,ART,REP,SUP,load,save,sha,checked,resource,ORIGIN
BASE='e7942592ec73e525be8c01b9'
def db(sid):return sqlite3.connect((ROOT/'素材索引/快照'/(sid+'.sqlite3')).as_uri()+'?mode=ro&immutable=1',uri=True)
def source(sid):
    con=db(sid)
    for r in con.execute("select v.asset,v.id,v.hash,v.preview,p.payload,v.repo from variants v join render p on p.id=v.id order by v.repo,v.preview"):
        asset,i,h,preview,payload,repo=r
        d=json.loads(payload)
        htm=d['html']
        svg=not d['script'] and htm.lstrip().startswith('<svg')
        if svg and not args.include_svg:continue
        orig=dict(runtime=d['runtime'],script=d['script'],css=d['sheet'])
        yield dict(asset=asset,id=i,hash=h,key=sha(payload.encode()),preview=preview,original=orig,inline=d['css'],candidate={'html':htm},digests={k:v for k,v in orig.items() if v},repo=repo)
    con.close()
def upcoming(folder):
    items={x['id']:x for x in load(SUP/'待补素材.json')}
    proof=load(REP/(folder+'.json'))['results']
    for d in q.candidates(SUP/folder/'候选.json',items):
        test=proof.get(d['asset'],{})
        if test.get('ok') and test['key']==d['key'] and not test.get('cover'):yield d
origview=q.view
def view(d):
    data=origview(d)
    if d.get('inline'):data['css']+='\n'+d['inline']
    return data
q.view=view
async def render(args):
    start=time.monotonic()
    if args.folder:rows=list(upcoming(args.folder));name=args.folder
    else:
        sid=BASE if not args.active else (ROOT/'素材索引/当前.txt').read_text().strip()
        rows=list(source(sid));name='正式' if args.active else '基线'
    if args.pages:
        q.W,q.H=1200,800
        full=load(ROOT/'素材索引/浏览分类.json')
        rows=[d for d in rows if d['asset'] in full]
        name='桌面布局'
    rec=REP/('封面'+name+'.json')
    prior=load(rec) if rec.exists() else {}
    register=ART/'版本.json'
    versions=load(register) if register.exists() else {}
    done={}
    buckets=collections.defaultdict(list)
    for d in rows:
        vid=d['id'];path=ART/(vid+'.webp')
        if not args.force and path.exists() and ((args.active and not args.pages and versions.get(vid)==d.get('hash')) or (prior.get(vid,{}).get('key')==d['key'] and prior[vid].get('ok') and (not args.active or versions.get(vid)==d.get('hash')))):
            if vid in prior:done[vid]=prior[vid]
            continue
        buckets[(d['repo'],d['preview'],bool(d['digests'].get('script')))].append(d)
    queue=asyncio.Queue()
    for (repo,kind,js),ls in buckets.items():
        size=2 if args.pages else 6 if js and kind=='播放' else 9 if js else 16
        for pos in range(0,len(ls),size):queue.put_nowait((ls[pos:pos+size],False))
    print(name,len(rows),'实际需要生成',sum(map(len,buckets.values())),flush=True)
    if queue.empty():return
    q.TMP.mkdir(parents=True,exist_ok=True)
    os.environ.update(TEMP=str(q.TMP),TMP=str(q.TMP),TMPDIR=str(q.TMP))
    async with q.async_playwright() as p:
        b=await p.chromium.launch(channel='chrome',headless=True,chromium_sandbox=True,timeout=20000,args=['--disable-background-networking','--disable-component-update','--disable-sync','--host-resolver-rules=MAP * ~NOTFOUND','--force-webrtc-ip-handling-policy=disable_non_proxied_udp'])
        ctx=await b.new_context(offline=True,service_workers='block',accept_downloads=False,reduced_motion='no-preference')
        await ctx.route('**/*',lambda r:r.abort('blockedbyclient'))
        await ctx.route_web_socket('**/*',lambda w:w.close())
        async def worker():
            while not queue.empty():
                batch,deep=queue.get_nowait()
                try:
                    results=await asyncio.wait_for(q.test(ctx,batch,deep or args.pages,covers=True),timeout=38)
                except Exception as e:
                    results=[q.failure(d,repr(e)) for d in batch] if deep else None
                if results is None:
                    for d in batch:queue.put_nowait(([d],True))
                    continue
                before=len(done)
                for d,v in zip(batch,results):
                    if not v['ok'] and not deep:queue.put_nowait(([d],True))
                    else:done[d['id']]=v
                if len(done)//200>before//200:
                    save(rec,done)
                    print(name,len(done),'已写入',round(time.monotonic()-start),'秒',flush=True)
        await asyncio.gather(*(worker() for _ in range(args.jobs)))
        await b.close()
    save(rec,done)
    if args.active and not args.folder:
        for d in rows:
            if done.get(d['id'],{}).get('ok'):versions[d['id']]=d['hash']
        save(register,versions)
    print(name,'结束',len(done),'例外',sum(not v['ok'] for v in done.values()),round(time.monotonic()-start),flush=True)
if __name__=='__main__':
    a=argparse.ArgumentParser()
    a.add_argument('--active',action='store_true')
    a.add_argument('--pages',action='store_true')
    a.add_argument('--force',action='store_true')
    a.add_argument('--include-svg',action='store_true',dest='include_svg')
    a.add_argument('--folder')
    a.add_argument('--jobs',type=int,default=3)
    args=a.parse_args()
    asyncio.run(render(args))
