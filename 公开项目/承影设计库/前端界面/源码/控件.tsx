import {useEffect,useRef,useState,type RefObject} from 'react'
import {Counted,Route,format,pageSize} from './接口'
import {Icon,SymbolName} from './符号'
type SelectProps = {icon: SymbolName, title:string, options?:Counted[], value:string, set:(s:string)=>void}
export function Select({icon,title,options,value,set}:SelectProps){
  const hasValue = options?.some(o=>o.name===value)
  return <label className={'select'+(value?' chosen':'')} title={value||title}>
    <Icon name={icon} size={16}/><span>{value||title}</span><Icon name="chevron" size={14}/>
    <select aria-label={title} value={value} onChange={e=>set(e.target.value)}>
      <option value="">全部{title}</option>
      {value && !hasValue && <option value={value}>{value}</option>}
      {options?.map(({name,count})=><option key={name} value={name}>{name}（{format(count)}）</option>)}
    </select>
  </label>
}

export function Pager({page,total,turn}:{page:number,total:number,turn:(n:number)=>void}){
  const end = Math.ceil(total/pageSize)
  if(end<2 && page===1) return null
  const first = Math.max(1, Math.min(page - 2,end - 4))
  const pages = [...new Set([1,...Array.from({length:5},(_,i)=>first+i).filter(n=>n<end),end])].filter(Boolean)
  return <div className="pager" role="navigation" aria-label="翻页">
    <button aria-label="上一页" className="icon" disabled={page===1} onClick={()=>turn(page-1)}><Icon name="left"/></button>
    {pages.map((n,i)=><span key={n}>
      {i>0 && n-pages[i-1]>1 && <Icon name="more" size={15}/>}
      <button className="icon" aria-current={n===page?'page':undefined} onClick={()=>turn(n)}>{n}</button>
    </span>)}
    <button className="icon" aria-label="下一页" disabled={page>=end} onClick={()=>turn(page+1)}><Icon name="right"/></button>
    <form onSubmit={e=>{
      e.preventDefault()
      const n = Number(new FormData(e.currentTarget).get('page'))
      if(Number.isInteger(n) && n>=1 && n<=end) turn(n)
    }}>
      <label>跳至<input key={page} name="page" type="number" min="1" max={end} defaultValue={page}/>页</label>
      <button type="submit">前往</button>
    </form>
  </div>
}

export function Search({field,route,update}:{field:RefObject<HTMLInputElement|null>,route:Route,update:(q:string)=>void}){
  const [draft,setDraft] = useState(route.q)
  const timer = useRef<number>(0)
  const composing = useRef(false)
  useEffect(()=>{
    clearTimeout(timer.current)
    setDraft(route.q)
    return ()=>clearTimeout(timer.current)
  },[route])
  function submit(s:string, delay=0) {
    clearTimeout(timer.current)
    setDraft(s)
    if(!composing.current){
      if(delay) timer.current = window.setTimeout(()=>update(s.trim()),delay)
      else update(s.trim())
    }
  }
  return <form className="search" onSubmit={e=>{e.preventDefault(); submit(draft)}}>
    <Icon name="search" size={19}/>
    <input ref={field} placeholder="搜索素材或标签" aria-label="搜索素材" value={draft} maxLength={128}
      onCompositionStart={()=>{composing.current=true;clearTimeout(timer.current)}}
      onCompositionEnd={e=>{composing.current=false; submit(e.currentTarget.value,240)}}
      onChange={e=>submit(e.target.value,240)} autoComplete="off" autoCapitalize="off" spellCheck={false}/>
    {draft ? <button type="button" className="icon" aria-label="清空搜索" onClick={()=>{submit('');field.current?.focus()}}><Icon name="close"/></button>
      : <kbd>/</kbd>}
  </form>
}

function saved(key:string) {
  try {return localStorage.getItem('承影设计库.'+key)==='1'} catch {return false}
}
export function useOption(key:string):[boolean,()=>void] {
  const [value,setValue]=useState(()=>saved(key))
  return [value,()=>{
    setValue(!value)
    try{localStorage.setItem('承影设计库.'+key,value?'0':'1')}catch{/* 无痕浏览只保留本次设置。 */}
  }]
}
