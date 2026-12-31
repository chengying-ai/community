import {useEffect, useRef, useState} from 'react'
import {Item, label} from './接口'
import {Icon,previewIcons} from './符号'
import {darkCanvas} from './深色画布'

type Frame = {id:string,name:string,speed?:number,color?:string,scale?:number,compact?:boolean,fixed?:number}
export function PreviewFrame({id,name,speed,color,scale=1,compact,fixed}:Frame) {
  const query=new URLSearchParams()
  if(speed) query.set('speed',String(speed))
  if(color) query.set('color',color)
  const url='/preview/'+encodeURIComponent(id)+(query.size?'?'+query:'')
  const [ready,setReady]=useState('')
  const ref=useRef<HTMLDivElement>(null)
  const [ratio,setRatio]=useState(scale)
  useEffect(()=>{
    if(!fixed||!ref.current) return
    const el=ref.current
    const sync=()=>setRatio(el.clientWidth/fixed||1)
    const ro=new ResizeObserver(sync)
    ro.observe(el);sync()
    return ()=>ro.disconnect()
  },[fixed])
  const zoom=fixed?ratio:scale
  return <div ref={ref} className={'frame '+(ready===url?'is-ready':'')} data-compact={compact}>
    {!compact&&ready!==url&&<span className="frame-loading">正在载入</span>}
    <iframe key={url} title={name+' · 本地预览'} sandbox="allow-scripts" referrerPolicy="no-referrer"
      allow="camera 'none'; microphone 'none'; geolocation 'none'; clipboard-read 'none'; clipboard-write 'none'; payment 'none'; usb 'none'; serial 'none'; display-capture 'none'"
      src={url} onLoad={()=>setReady(url)}
      style={{width:100/zoom+'%',height:100/zoom+'%',transform:'scale('+zoom+')'}} />
  </div>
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
      const usable=it.preview!=='源码',live=usable&&(it.preview!=='静态'||it.repo==='DavidHDev/react-bits'||it.repo==='uiverse-io/galaxy')
      const selected=bookmarks.includes(it.id)
      const playing=!blocked&&usable&&((live&&active===it.id)||fallback[it.variant])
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
            {!fallback[it.variant]&&<img alt={it.title+' · 预览图'} draggable={false} loading="eager" decoding="async"
             className="poster" src={'/cover/'+it.variant+'?v='+snapshot+'-3'}
             onError={()=>missing(old=>({...old,[it.variant]:true}))}/>}
            {playing&&<PreviewFrame id={it.variant} name={it.title} fixed={format==='pages'?1200:480} compact/>}
            {!live&&<button className="see" onClick={open} aria-label={'展开预览 · '+it.title}/>}
            {format==='board'&&<span className="stamp">{stamp} · {label[it.preview]}</span>}
          </>:<button className="source-tile" onClick={open}><Icon name="code" size={26}/><strong>仅源码</strong><span>查看缺少的资源</span></button>}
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
