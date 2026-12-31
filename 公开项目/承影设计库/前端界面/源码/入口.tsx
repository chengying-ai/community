import {useEffect,useMemo,useRef,useState} from 'react'
import {createRoot} from 'react-dom/client'
import {Filters,Item,Preview,Route,Results,Stats,empty,format,label,pageSize,query,readRoute,searchUrl,useRequest} from './接口'
import {Icon,SymbolName,categoryIcons,previewIcons} from './符号'
import {Gallery} from './预览'
import {Search,Select,Pager,useOption} from './控件'
import {DetailView} from './详情'
import './界面.css'
import './详情.css'
import './画廊.css'
import {HistoryTools, WindowTools, useDesktop, desktop} from './窗口'
import './窗口.css'
import {Panel,LibraryPanel,useUpdates} from './更新管理'
import './更新管理.css'
const brandIcon=new URL('./标记.svg',import.meta.url).href

const sections=['组件','应用','创意']
const symbols:SymbolName[]=['plusbox','browser','effect']
const intros=[
  ['从一个按钮，','到一整套界面。','移入看动效，点击或拖动试手感。'],
  ['一张工作台，','看清整套流程。','从数据分析到日程管理，打开应用，看看信息如何组织。'],
  ['打开它，','看看另一种表达。','浏览品牌站、作品集与产品页面的版式和细节。']
]
const featured=[
  ['e80e7c3fbcb725ff9e7ce3fd','7c2b4e00ea39eda51836db7b','2b2927381464ed01a4fff1c1','bbc03d723edcfa3aed0b8e9d','eec442c547b6b0a779c98ebb','6d833dee426a1c8f5437b5c1','a97018a60306aa021b29b90c','b373c4c5a9437b84a9be7fc7'],
  ['d5839f82f190ca3431abf09d','552f4ea9b5db25676681f5cf','ec9ed546fb7e0704057f6f3d','8e0439a53fd85e7cf3c06d9c','33b1bebd85ff500795f5f0a7','a5444f4c7813c4eaaaa5e6c3'],
  ['6406e67e03aa9bba29f691af','b8837107fd2296123c56127f','850d90b4a2fefcac5c58bf5e','acf1438dcddaf1a756168c47']
]
const picks=['9c329363b6190efec8212c34','4c72a1c941ae2aa506d2584c','3d21387d24e376d8154c2faa','9568076fe4741f3b28af6775']
const none:Item[]=[]
const bookmarkKey='承影设计库.收藏'
function favorites(){
  try{return (JSON.parse(localStorage.getItem(bookmarkKey)||'[]') as string[]).filter(s=>/^[a-f0-9]{24}$/.test(s))}catch{return []}
}
function Wave({mode}:{mode:number}){
  const canvas=useRef<HTMLCanvasElement>(null)
  useEffect(()=>{
    const el=canvas.current!
    const ctx=el.getContext('2d')!
    const reduce=matchMedia('(prefers-reduced-motion:reduce)').matches
    let raf=0,visible=false,pointer=0,offset=0,last=0,elapsed=0,until=0
    const render=(ms=0)=>{
      raf=0
      if(visible&&!reduce&&(!desktop||ms<until))raf=requestAnimationFrame(render)
      if(ms&&ms-last<33)return
      if(ms&&last)elapsed+=Math.min(64,ms-last)
      last=ms;offset+=(pointer-offset)*.065
      const w=el.clientWidth,h=el.clientHeight
      if(!w||!h)return
      const ratio=Math.min(devicePixelRatio,2)
      if(el.width!==Math.round(w*ratio)||el.height!==Math.round(h*ratio)){
        el.width=Math.round(w*ratio);el.height=Math.round(h*ratio);ctx.setTransform(ratio,0,0,ratio,0,0)
      }
      ctx.clearRect(0,0,w,h)
      const phase=elapsed*.00024+mode*.7+offset*.3
      for(let i=0;i<35;i++){
        const n=i/34
        ctx.beginPath()
        ctx.lineWidth=.78
        for(let x=-6;x<w+8;x+=4){
          const u=x/w
          const y=h*(.545+.14*Math.cos(6.5*u+.6+mode)+.119*Math.cos(u*10.8-.85+n*2.8+Math.sin(phase)*.7)
            +.037*Math.cos(u*20.5+phase+n*1.6)+.155*(n-.5)*Math.sin(u*9.2+phase)+.07*Math.sin(phase+u*7))
          if(x===-6)ctx.moveTo(x,y);else ctx.lineTo(x,y)
        }
        ctx.strokeStyle=desktop?'rgba(206,143,34,.38)':['rgba(254,98,23,.32)','rgba(234,99,29,.32)','rgba(226,82,54,.32)'][mode]
        ctx.stroke()
      }
    }
    const io=new IntersectionObserver(([entry])=>{
      cancelAnimationFrame(raf);visible=entry.isIntersecting
      if(visible){until=performance.now()+2400;render()}
    })
    const move=(e:PointerEvent)=>{
      pointer=(e.clientX/innerWidth-.5)*2
      if(desktop&&visible&&!reduce&&e.clientY<=el.getBoundingClientRect().bottom){
        until=performance.now()+1000
        if(!raf)raf=requestAnimationFrame(render)
      }
    }
    const size=()=>{cancelAnimationFrame(raf);render()}
    io.observe(el);window.addEventListener('resize',size);window.addEventListener('pointermove',move)
    return ()=>{io.disconnect();cancelAnimationFrame(raf);window.removeEventListener('resize',size);window.removeEventListener('pointermove',move)}
  },[mode])
  return <canvas ref={canvas} className="wave" aria-hidden="true"/>
}
function Switch({stats,mode,choose}:{stats?:Stats,mode:number,choose:(s:string)=>void}){
  return <div className="switcher" role="group" aria-label="素材分区">
    {sections.map((s,i)=><button key={s} onClick={()=>choose(s)} aria-pressed={mode===i}>
      <Icon name={symbols[i]} size={16}/>{s}<small>{String(stats?.sections?.find(n=>n.name===s)?.count??'–').padStart(2,'0')}</small>
    </button>)}
  </div>
}
function useSelection(ids:string[],revision:string,homeSection?:string){
  const request=useRequest<Results>(ids.length?'/api/search?limit=100&ids='+ids.slice(0,100).join(','):'',false,revision)
  const selected=useMemo(()=>(request.data?.items||none).filter(r=>r.preview!=='源码')
    .sort((a,b)=>ids.indexOf(a.id)-ids.indexOf(b.id)),[request.data,ids])
  // 在新安装和旧快照上，当前分区可能未收录首页推荐的实现。
  const supplement=useRequest<Results>(homeSection&&request.data&&selected.length<ids.length?
    '/api/search?'+new URLSearchParams({section:homeSection,limit:String(pageSize)}):'',false,revision)
  return useMemo(()=>{
    if(!supplement.data)return selected
    const available=supplement.data.items.filter(r=>r.preview!=='源码'&&!ids.includes(r.id))
    return [...selected,...available].slice(0,ids.length)
  },[supplement.data,selected,ids])
}
function App(){
  const [route,setRoute]=useState(readRoute)
  const [dark,toggleDark]=useOption('深色')
  useDesktop(dark)
  const [dense,toggleDense]=useOption('紧凑')
  const [saved,store]=useState(favorites)
  const [menu,setMenu]=useState(false)
  const [panel,setPanel]=useState<Panel|null>(null)
  const input=useRef<HTMLInputElement>(null)
  const [revision,setRevision]=useState('')
  const index=useRequest<Stats>('/api/stats',false,revision)
  const stats=index.data
  const updates=useUpdates(panel==='updates',stats?.snapshot,setRevision)
  const mode=Math.max(0,sections.indexOf(route.section))
  const section=sections[mode]
  const home=route.view==='home'
  const liked=route.view==='saved'
  const pages=mode!==0&&!liked
  const keyword=route.q
  const [counts,setCounts]=useState<Record<string,number>>({})
  useEffect(()=>{
    if(home||liked)return
    const ctrl=new AbortController()
    const filters=[...Object.keys(categoryIcons).map(k=>['category',k]),...Object.keys(label).map(k=>['preview',k])]
    Promise.all(filters.map(async ([key,val])=>{
      const res=await fetch('/api/search?'+new URLSearchParams({section,[key]:val,limit:'1'}),{signal:ctrl.signal})
      return [section+val,(await res.json()).total]
    })).then(rows=>{if(!ctrl.signal.aborted)setCounts(Object.fromEntries(rows))}).catch(()=>{})
    return ()=>ctrl.abort()
  },[section,home,liked,stats?.snapshot])
  const filtered=(Object.keys(empty) as (keyof Filters)[]).some(k=>route[k])
  const intro=intros[mode]
  const listing=searchUrl(route)
  const savedPage=saved.slice().reverse().slice((route.page-1)*pageSize,route.page*pageSize)
  const results=useRequest<Results>(home?'':liked?(!savedPage.length?'':'/api/search?'+new URLSearchParams({ids:savedPage.join(','),limit:String(pageSize)})):listing,false,revision)
  const hot=useSelection(home?featured[mode]:!filtered&&route.page===1&&!liked&&!pages?picks:[],revision,home?section:undefined)
  const items=home?hot:results.data?.items||none
  const count=liked?saved.length:results.data?.total
  const at=items.findIndex(x=>x.id===route.id)
  function navigate(target:Route,replace=false){
    const params=query(target)
    const path=location.pathname+location.search+(params?'#'+params:'')
    if(replace) history.replaceState({detail:!!target.id&&!!history.state?.detail},'',path)
    else history.pushState({detail:!!target.id},'',path)
    setRoute(target);setMenu(false);setPanel(null)
    if(!target.id&&!route.id)window.scrollTo(0,0)
  }
  function go(view:string,scope=section){navigate({...empty,view,section:scope,id:'',page:1})}
  function filter(f:Partial<Filters>){navigate({...route,...f,page:1,id:'',view:'library'})}
  function open(id:string){navigate({...route,id},!!route.id)}
  function close(){if(history.state?.detail)history.back();else navigate({...route,id:''},true)}
  function toggleSave(id:string){
    const list=saved.includes(id)?saved.filter(x=>x!==id):[...saved,id]
    if(liked&&list.length<=(route.page-1)*pageSize&&route.page>1)navigate({...route,page:route.page-1},true)
    store(list);try{localStorage.setItem(bookmarkKey,JSON.stringify(list))}catch{}
  }
  function focusSearch(){
    if(home||liked)go('library','组件')
    requestAnimationFrame(()=>{if(innerWidth<=940)setMenu(true);requestAnimationFrame(()=>input.current?.focus())})
  }
  useEffect(()=>{
    const sync=()=>{setRoute(readRoute());setMenu(false);setPanel(null)}
    window.addEventListener('popstate',sync);window.addEventListener('hashchange',sync)
    return ()=>{window.removeEventListener('popstate',sync);window.removeEventListener('hashchange',sync)}
  },[])
  useEffect(()=>{
    function keyboard(e:KeyboardEvent){
      if(route.id||panel||e.isComposing||e.ctrlKey||e.metaKey||e.altKey)return
      if(e.key==='Escape'){setMenu(false);input.current?.blur()}
      if(e.key==='/'&&!(e.target instanceof HTMLInputElement)&&!(e.target instanceof HTMLSelectElement)){
        e.preventDefault();focusSearch()
      }
    }
    window.addEventListener('keydown',keyboard)
    return ()=>window.removeEventListener('keydown',keyboard)
  })
  const gallery={snapshot:stats?.snapshot,blocked:!!route.id||!!panel,onOpen:open,bookmarks:saved,onSave:toggleSave}
  const choices= <Switch stats={stats} mode={mode} choose={s=>go(home?'home':'library',s)}/>
  const search=<Search field={input} route={route} update={q=>{if(q!==keyword)filter({q})}}/>
  const filters=<div className="fields">
    <Select title="标签" icon="tag" options={stats?.tags} value={route.tag} set={tag=>filter({tag})}/>
    <Select title="来源" icon="box" options={stats?.repos} value={route.repo} set={repo=>filter({repo})}/>
    <Select title="许可" icon="balance" options={stats?.groups} value={route.group} set={group=>filter({group})}/>
  </div>
  const navrow=(name:string,num:number,selected:boolean,action:()=>void)=>
    <button key={name} className="nav-row" aria-pressed={selected} onClick={action}><span>{name}</span><small>{format(num)}</small></button>
  return <div className={'app'+(dark?' night':'')}>
    <header className="bar">
      <div className="bar-inner">
        <div className="brand-cluster">
          <button className="brand" aria-label="承影设计库首页" onClick={()=>go('home','组件')}>
            <img src={brandIcon} alt="" draggable={false}/><span className="brand-title">承影<span>设计库</span></span>
          </button>
          <HistoryTools/>
        </div>
        {home?<nav className="topnav">
          <button aria-current="page" onClick={()=>go('home')}>首页</button>
          <button onClick={()=>go('library')}>设计库 <Icon name="chevron" size={13}/></button>
          <button onClick={()=>go('saved')}>收藏</button>
          <button aria-haspopup="dialog" onClick={()=>setPanel('help')}>帮助</button>
        </nav>:<div className="top-switch">{choices}</div>}
        <div className="utilities">
          <button className="icon update-toggle" aria-label="更新管理" title={updates.busy?'更新管理 · 正在处理':'更新管理'}
            aria-haspopup="dialog" aria-busy={updates.busy} onClick={()=>setPanel('updates')}><Icon name="sync" size={18}/></button>
          <button className="icon" aria-label="搜索素材" title="搜索素材 /" onClick={focusSearch}><Icon name="search" size={18}/></button>
          {!home&&<button className="icon" aria-pressed={liked} title="我的收藏" aria-label="我的收藏" onClick={()=>go('saved')}><Icon name="bookmark"/></button>}
          {!home&&!pages&&<button className="icon density" onClick={toggleDense} title="切换卡片大小" aria-label="紧凑排列" aria-pressed={dense}><Icon name={dense?'all':'dense'}/></button>}
          <button role="switch" aria-checked={dark} aria-label="深色模式" className="light-switch" onClick={toggleDark}><span><Icon name={dark?'moon':'sun'} size={15}/></span></button>
          <button className="origin-count" title="查看收录的 GitHub 仓库" aria-haspopup="dialog" onClick={()=>setPanel('sources')}>
            <span className="signal"/><span>{stats?.repos.length??'–'} 个来源</span>
          </button>
          <WindowTools/>
        </div>
      </div>
    </header>
    {home?<main className="landing">
      <section className="hero">
        <Wave mode={mode}/>{choices}
        <div className="message" key={mode}>
          <h1>{intro[0]}<br/><span>{intro[1]}</span></h1>
          <p>{intro[2]}</p>
          <div className="buttons">
            <button className="ink" onClick={()=>go('library')}>浏览全部{section}<Icon name="arrow" size={17}/></button>
            <button className="plain" aria-haspopup="dialog" onClick={()=>setPanel('help')}>如何使用</button>
          </div>
        </div>
      </section>
      <section className={'showcase'+(pages?' spread':'')}>
        <div className="windowbar"><div><i/><i/><i/></div><span><b/>实时</span></div>
        {hot.length?<Gallery {...gallery} items={hot} format="board"/>:
          <button className="board-empty" onClick={()=>go('library')}>查看{section}列表与源码<Icon name="arrow"/></button>}
      </section>
      <div className="bottom-links">
        {sections.map((s,i)=><button onClick={()=>go('library',s)} key={s}><Icon name={symbols[i]}/>{s}<Icon name="diagonal" size={16}/></button>)}
      </div>
    </main>:<main className={'browse'+(pages||liked?' full':'')+(pages?' collection':'')}>
      {!liked&&(!pages||menu)&&<>
        {menu&&<button className="scrim" aria-label="关闭筛选" onClick={()=>setMenu(false)}/>}
        <aside className={'rail'+(menu?' open':'')}>
          {search}
          {navrow('全部'+section,stats?.sections?.find(n=>n.name===section)?.count||0,!filtered,()=>filter(empty))}
          {!pages&&<><h3>类型</h3>{Object.keys(categoryIcons).map(k=>navrow(k==='UI组件'?'UI 组件':k,counts[section+k]??stats?.categories.find(n=>n.name===k)?.count??0,route.category===k,()=>filter({category:route.category===k?'':k})))}</>}
          <h3>预览方式</h3>
          {(Object.keys(label) as Preview[]).map(k=>navrow(label[k],counts[section+k]??stats?.previews.find(n=>n.name===k)?.count??0,route.preview===k,()=>filter({preview:route.preview===k?'':k})))}
          <h3>筛选</h3>{filters}
          <button className="coverage" aria-haspopup="dialog" onClick={()=>setPanel('help')}>
            <span className="signal"/>离线预览 <strong>{stats?.previewable!=null?(100*stats.previewable/stats.total).toFixed(2)+'%':'–'}</strong>
          </button>
        </aside>
      </>}
      <section className="feed" inert={menu}>
        <div className="feed-head">
          <div><h1>{liked?'收藏':route.category||section}</h1>{!pages&&!liked&&<p>移入卡片看动效，直接操作控件。点标题查看大图、源码与许可。</p>}</div>
          {pages&&<div className="page-tools">{!menu&&search}{filters}</div>}
          {!liked&&<button className="narrow icon" onClick={()=>setMenu(true)} aria-label="展开筛选"><Icon name="filter" size={21}/></button>}
        </div>
        {!liked&&!pages&&!filtered&&route.page===1&&hot.length>0&&<section className="curated"><h2><Icon name="effect" size={16}/>精选动效</h2>
          <Gallery {...gallery} items={hot} format="feature"/></section>}
        <div className="listing-row">
          <span aria-live="polite">{count==null?'…':format(count)} 个{pages?section:'素材'}</span>
          {filtered&&<button className="reset" onClick={()=>filter(empty)}>清除筛选<Icon name="close" size={13}/></button>}
          {!pages&&!liked&&<div className="quick">{['按钮','卡片','开关','背景','文字','图表','转场'].map(k=>
            <button key={k} aria-pressed={route.q===k} onClick={()=>filter({q:route.q===k?'':k,tag:''})}>{k}</button>)}</div>}
        </div>
        {results.error?<div className="error">{results.error}<button onClick={results.retry}>重试</button></div>
        :items.length?<Gallery {...gallery} items={items} offset={(route.page-1)*pageSize} format={pages?'pages':'gallery'} dense={dense&&!pages}/>
        :count===0?<div className="nothing"><h2>{liked?'还没有收藏':'没有符合条件的素材'}</h2><p>{liked?'点卡片右上角的书签，把常用素材留在这里。':'请换个关键词，或清除筛选。'}</p>
        <button className="plain" onClick={()=>go('library','组件')}>浏览组件</button></div>:<p className="loading">正在读取本地索引…</p>}
        {items.length>0&&<Pager page={route.page} total={count||0} turn={page=>navigate({...route,page})}/>}
      </section>
    </main>}
    {panel&&<LibraryPanel panel={panel} close={()=>setPanel(null)} index={index} updates={updates}/>}
    {route.id&&<DetailView key={revision} id={route.id} close={close} open={open} tag={tag=>filter({tag})} preferred={items[at]?.variant}
      before={at>0?items[at-1].id:undefined} after={at>=0?items[at+1]?.id:undefined}/>}
  </div>
}
createRoot(document.getElementById('root')!).render(<App/>)
