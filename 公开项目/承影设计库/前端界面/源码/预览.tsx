import {useEffect, useRef, useState} from 'react'
import {Item, label} from './接口'
import {Icon,previewIcons} from './符号'
import {darkCanvas} from './深色画布'
import {online} from './在线数据'
import {coverUrl,previewDocument} from './在线预览'
import './在线预览.css'

type Frame = {
  id:string,name:string,speed?:number,color?:string,scale?:number,compact?:boolean,fixed?:number
  snapshot?:string,cover?:boolean,posterOnly?:boolean
}
const permissions="camera 'none'; microphone 'none'; geolocation 'none'; clipboard-read 'none'; clipboard-write 'none'; payment 'none'; usb 'none'; serial 'none'; display-capture 'none'"

function OnlineFrame({id,name,speed,color,scale=1,compact,snapshot,cover,posterOnly}:Frame){
  const ref=useRef<HTMLDivElement>(null)
  const [visible,setVisible]=useState(!compact)
  const [doc,setDoc]=useState('')
  const [error,fail]=useState(false)
  const [attempt,retry]=useState(0)
  const [ready,setReady]=useState(false)
  const [lostImage,loseImage]=useState(false)
  useEffect(()=>{
    if(!compact||!ref.current)return
    const el=ref.current
    let near=false
    const update=()=>setVisible(near&&!document.hidden)
    const observer=new IntersectionObserver(([entry])=>{near=entry.isIntersecting;update()},{rootMargin:'60px'})
    observer.observe(el)
    document.addEventListener('visibilitychange',update)
    return ()=>{observer.disconnect();document.removeEventListener('visibilitychange',update)}
  },[compact])
  useEffect(()=>{
    if(!visible||posterOnly)return
    let active=true
    previewDocument(id,speed,color,snapshot)
      .then(content=>{if(active)setDoc(content)})
      .catch(()=>{if(active)fail(true)})
    return ()=>{active=false}
  },[visible,id,speed,color,snapshot,attempt,posterOnly])
  const image=posterOnly||(!compact&&cover&&error)
  const problem=error||lostImage
  return <div ref={ref} className={'frame online-frame'+(ready?' is-ready':'')} data-compact={compact}>
    {!ready&&!problem&&(!compact||!cover)&&<span className="frame-loading">正在载入…</span>}
    {image&&!lostImage&&<img className="online-still" alt={name+' · 静态参考'} src={coverUrl(id,snapshot)}
      style={{transform:'scale('+scale+')'}} onLoad={()=>setReady(true)} onError={()=>loseImage(true)}/>}
    {visible&&doc&&<iframe title={name+' · 在线预览'} sandbox="allow-scripts" referrerPolicy="no-referrer"
      allow={permissions} srcDoc={doc} onLoad={()=>setReady(true)}
      style={{width:100/scale+'%',height:100/scale+'%',transform:'scale('+scale+')'}}/>}
    {problem&&(!compact||!cover)&&<div className="preview-issue" role="status">
      <span>{image&&!lostImage?'暂时显示封面':compact?'预览暂不可用':'预览资源载入失败'}</span>
      {!compact&&<button onClick={()=>{fail(false);loseImage(false);setReady(false);retry(n=>n+1)}}>重试</button>}
    </div>}
  </div>
}

export function PreviewFrame(props:Frame) {
  const {id,name,speed,color,scale=1,compact,fixed}=props
  const query=new URLSearchParams()
  if(speed) query.set('speed',String(speed))
  if(color) query.set('color',color)
  const url='/preview/'+encodeURIComponent(id)+(query.size?'?'+query:'')
  const [ready,setReady]=useState('')
  const ref=useRef<HTMLDivElement>(null)
  const [ratio,setRatio]=useState(scale)
  useEffect(()=>{
    if(!fixed||!ref.current)return
    const el=ref.current
    const sync=()=>setRatio(el.clientWidth/fixed||1)
    const ro=new ResizeObserver(sync)
    ro.observe(el);sync()
    return ()=>ro.disconnect()
  },[fixed])
  const zoom=fixed?ratio:scale
  if(online)return <div ref={ref} className="online-viewport">
    <OnlineFrame key={url+props.snapshot} {...props} scale={zoom}/>
  </div>
  return <div ref={ref} className={'frame '+(ready===url?'is-ready':'')} data-compact={compact}>
    {!compact&&ready!==url&&<span className="frame-loading">正在载入</span>}
    <iframe key={url} title={name+' · 本地预览'} sandbox="allow-scripts" referrerPolicy="no-referrer"
      allow={permissions} src={url} onLoad={()=>setReady(url)}
      style={{width:100/zoom+'%',height:100/zoom+'%',transform:'scale('+zoom+')'}} />
  </div>
}

function SourceTile({item,open}:{item:Item,open:()=>void}){
  if(!online)return <button className="source-tile" onClick={open}><Icon name="code" size={26}/><strong>仅源码</strong><span>查看缺少的资源</span></button>
  return <button className="source-tile online-source" onClick={open} title={item.title}>
    <span className="source-repo"><Icon name="code" size={16}/>{item.repo}</span>
    <strong>{item.title}</strong>
    <span>查看来源与实现 <Icon name="arrow" size={13}/></span>
  </button>
}

function nameParts(item:Item){
  const [first,...extra]=item.title.split(' · ')
  if(extra.length&&/[\u3400-\u9fff]/.test(first)) return [first,extra.join(' · ')]
  if(extra.length && first.toLowerCase()===extra.join(' · ').toLowerCase())return [first,'']
  return [item.title.replace(/([a-z])([A-Z])/g,'$1 $2'),'']
}
function summary(item:Item){
  const s=item.description.replace(/\s+/g,' ').trim()
  const cn=s.match(/[^。！?\n]*[\u3400-\u9fff][^。！?\n]*[。！?]?/)?.[0]
  const src=item.repo.split('/')[1]
  if(cn && cn.length>7 && !cn.includes('网页作品'))return cn
  if(s && s.length>10 && !s.startsWith('shadcn/ui') && s!==item.title)return s
  return [item.tags.filter(t=>t.length<=8).slice(0,2).join(' · '),src].filter(Boolean).join('  /  ')
}
type Props={items:Item[],snapshot?:string,blocked:boolean,onOpen:(id:string)=>void,bookmarks:string[],onSave:(id:string)=>void,
  format?:'board'|'gallery'|'pages'|'feature',dense?:boolean,offset?:number}
export function Gallery({items,snapshot,blocked,onOpen,bookmarks,onSave,format='gallery',dense,offset=0}:Props) {
  const [active,set]=useState('')
  const [fallback,missing]=useState<Record<string,boolean>>({})
  const region=useRef<HTMLDivElement>(null)
  useEffect(()=>{
    set('')
    const hide=()=>{if(document.hidden)set('')}
    document.addEventListener('visibilitychange',hide)
    return ()=>document.removeEventListener('visibilitychange',hide)
  },[items,blocked])
  useEffect(()=>{
    if(!active||!region.current)return
    const node=region.current.querySelector('[data-stage="'+active+'"]')
    if(!node)return
    const io=new IntersectionObserver(es=>{if(!es[0].isIntersecting)set('')})
    io.observe(node);return ()=>io.disconnect()
  },[active])
  return <div ref={region} className={'tiles '+format+(dense?' dense':'')}>
    {items.map((it,index)=>{
      const usable=it.preview!=='源码'&&!(online&&it.posterOnly&&fallback[it.variant])
      const live=usable&&!it.posterOnly&&(it.preview!=='静态'||it.repo==='DavidHDev/react-bits'||it.repo==='uiverse-io/galaxy')
      const poster=(!online||it.cover||it.posterOnly)&&!fallback[it.variant]
      const selected=bookmarks.includes(it.id)
      const costly=it.repo==='paper-design/shaders'||it.repo==='heygen-com/hyperframes'
      const defer=online&&!poster&&costly&&index>=4&&active!==it.id
      const playing=!blocked&&usable&&!defer&&((live&&active===it.id)||!poster)
      const open=()=>onOpen(it.id)
      const [title,subtitle]=nameParts(it)
      const stamp=String(offset+index+1).padStart(2,'0')
      return <article key={it.id} className="tile" data-item={it.id}>
        <div className="stage" data-stage={it.id} data-mode={it.preview} style={darkCanvas.has(it.variant)?{background:'#19191c'}:undefined}
          onPointerEnter={e=>{if(live&&e.pointerType!=='touch')set(it.id)}}
          onPointerLeave={e=>{if(e.pointerType!=='touch')set(old=>old===it.id?'':old)}}
          onPointerDown={e=>{if(live&&e.pointerType==='touch')set(it.id)}}
          onKeyDown={e=>{if(e.key==='Escape')set('')}}>
          {usable ? <>
            {poster&&<img alt={it.title+' · 预览图'} draggable={false} loading={online?'lazy':'eager'} decoding="async"
             className="poster" src={online?coverUrl(it.variant,snapshot):'/cover/'+it.variant+'?v='+snapshot+'-3'}
             onError={()=>missing(old=>({...old,[it.variant]:true}))}/>}
            {defer&&<button className="source-tile online-source" onClick={open}>
              <Icon name={previewIcons[it.preview]} size={24}/><strong>{it.title}</strong><span>展开预览</span>
            </button>}
            {playing&&<PreviewFrame id={it.variant} name={it.title} fixed={format==='pages'?1200:480}
              snapshot={snapshot} cover={!!poster} compact/>}
            {!live&&<button className="see" onClick={open} aria-label={'展开预览 · '+it.title}/>}
            {format==='board'&&<span className="stamp">{stamp} · {label[it.preview]}</span>}
          </>:<SourceTile item={it} open={open}/>}
          <div className="tile-actions">
            <button aria-label={selected?'取消收藏':'收藏素材'} aria-pressed={selected} onClick={()=>onSave(it.id)} title={selected?'取消收藏':'收藏素材'}><Icon name="bookmark" size={15}/></button>
            <button aria-label={'查看详情 · '+it.title} title="查看详情" onClick={open}><Icon name="expand" size={15}/></button>
          </div>
        </div>
        {format!=='board'&&<button className="caption" onClick={open} title={it.title}>
           <div className="names"><strong>{title}</strong>{subtitle&&<span>{subtitle}</span>}
           {format==='pages'?<Icon name="diagonal" size={19}/>:<Icon name={previewIcons[it.preview]} size={13}/>}</div>
           {format==='gallery'&&<><div className="description-line">{summary(it)}</div>
           <div className="caption-meta"><span>{it.repo.split('/')[1]}</span><span>{it.tags.find(x=>/[\u4e00-\u9fa5]/.test(x)&&x.length<=8)||it.category}</span><em>{it.group}</em></div></>}
        </button>}
      </article>
    })}
  </div>
}
