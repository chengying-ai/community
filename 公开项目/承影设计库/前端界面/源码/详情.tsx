import {WindowTools} from './窗口'
import {useEffect, useRef, useState} from 'react'
import {Detail, Implementation, github, label, sourceUrl, useRequest} from './接口'
import {Icon, previewIcons} from './符号'
import {PreviewFrame} from './预览'
import {darkCanvas} from './深色画布'
import {online} from './在线数据'

function Clipboard({value, title}: {value:string, title:string}){
  const [notice, setNotice] = useState('')
  const button=useRef<HTMLButtonElement>(null)
  useEffect(()=>{ if(notice){ const timer=setTimeout(()=>setNotice(''),2200); return ()=>clearTimeout(timer) } }, [notice])
  async function copy(){
    try{await navigator.clipboard.writeText(value);setNotice('已复制')}
    catch{
      const content = button.current?.closest('.identity,.source')?.querySelector('code')
      if(content){
        const range = document.createRange()
        range.selectNodeContents(content)
        const selection = window.getSelection()
        selection?.removeAllRanges()
        selection?.addRange(range)
      }
      setNotice('请按 Ctrl+C')
    }
  }
  return <button ref={button} onClick={copy} className="copy" aria-label={title} title={title}>
    <Icon name={notice==='已复制'?'check':'copy'} size={15}/><span aria-live="polite">{notice||title}</span>
  </button>
}
function Source({item}:{item:Implementation}) {
  const files = [...new Set([item.entry, ...item.files].filter(Boolean))]
  const [file,setFile] = useState(files[0])
  const limited = item.group!=='宽松开源' || item.license.group!=='宽松开源'
  const upstream=online&&file?github(item.repo,item.commit,file):undefined
  const {data, error,retry} = useRequest<string>(file&&!(online&&limited) ? sourceUrl(item.id, file) : '',true)
  return <div className="source">
    <div className="file-bar">
      <label title={file}><Icon name="code"/>
        <select aria-label="源码文件" value={file} onChange={e=>setFile(e.target.value)}>
          {files.map(f=><option key={f} value={f}>{f}</option>)}
        </select>
      </label>
      {!limited && data && <Clipboard value={data} title="复制源码"/>}
    </div>
    {limited && <p className="reference"><Icon name="balance"/>{item.group || '授权未确认'}，使用前请核对当前实现的授权条件。</p>}
    {!file ? <p className="empty-text">没有可读取的源码文件。</p>
      : online&&(limited||error)?<div className="upstream-source">
        <Icon name="code" size={30}/>
        <strong>{limited?'请在原仓库查看源码':'源码暂时无法加载'}</strong>
        <p>{item.repo} · {item.commit.slice(0,8)}</p>
        <code>{file}</code>
        <div>
          {error&&<button onClick={retry}>重试</button>}
          {upstream&&<a href={upstream} target="_blank" rel="noopener noreferrer">在 GitHub 查看 <Icon name="send" size={15}/></a>}
        </div>
      </div>
      : error ? <div className="error">{error}<button onClick={retry}>重试</button></div>
      : <pre key={file} tabIndex={0} aria-label="素材源码"><code>{data===undefined ? '正在读取源码…' : data || '文件为空。'}</code></pre>}
  </div>
}
function Stage({implementation:impl,snapshot}:{implementation:Implementation,snapshot?:string}){
  const [speed, setSpeed] = useState(1)
  const [color, setColor] = useState('')
  const [zoom, setZoom] = useState(100)
  const [restart, setRestart] = useState(0)
  const [dark, setDark] = useState(()=>darkCanvas.has(impl.id))
  const [paused,setPaused] = useState(false)
  const [visible,setVisible] = useState(!document.hidden)
  useEffect(()=>{
    const sync=()=>setVisible(!document.hidden)
    document.addEventListener('visibilitychange',sync)
    return ()=>document.removeEventListener('visibilitychange',sync)
  },[])
  const still = impl.preview==='静态'
  const poster=online&&impl.posterOnly
  return <>
    <div className={'workspace-canvas'+ (dark?' black':'')}>
      {visible && !paused ? <PreviewFrame key={restart} id={impl.id} name={impl.label} scale={zoom/100} speed={speed} color={color}
        posterOnly={impl.posterOnly} cover={impl.cover} snapshot={snapshot}/>
      : <button className="load" onClick={()=>setPaused(false)}><span className="play"><Icon name="play"/></span>重新载入</button>}
    </div>
    <div className="params">
      <label>缩放<input type="range" min="40" max="175" step="5" value={zoom} onChange={e=>setZoom(+e.target.value)}/><output>{zoom}%</output></label>
      {!still&&!poster && <label>速度<select aria-label="播放速度" value={speed} onChange={e=>setSpeed(+e.target.value)}>
        {[.25,.5,.75,1,1.5,2,3].map(n=><option key={n} value={n}>{n}×</option>)}
      </select></label>}
      {!poster&&<label>颜色<input aria-label="强调色" type="color" value={color||'#c8994d'} onChange={e=>setColor(e.target.value)}/></label>}
      <button onClick={()=>setDark(!dark)} title="切换透明画布底色"><Icon name={dark?'sun':'moon'} size={15}/>底色</button>
      <button onClick={()=>{setZoom(100);setSpeed(1);setColor('');setDark(darkCanvas.has(impl.id));setRestart(n=>n+1);setPaused(false)}}><Icon name="refresh" size={15}/>重置</button>
      {!still&&!poster && <button onClick={()=>setPaused(!paused)} title={paused?'重新载入':'停止并释放此预览'}><Icon name={paused?'play':'pause'} size={15}/>{paused?'载入':'停止'}</button>}
    </div>
    <p className="param-note">{poster?'在线版仅提供静态参考图。可以缩放查看细节，或在原仓库查看完整实现。':
      <>缩放会调整预览视口。底色仅透过透明区域显示，{still?'颜色':'速度与颜色'}仅对支持相应参数的实现生效。</>}</p>
  </>
}
function Origin({item}:{item:Implementation}){
  const law = item.license
  const url = github(item.repo,item.commit,law.path)
  const link = github(item.repo,item.commit,item.entry)
  return <>
    <section className="facts">
      <h3><Icon name="balance" size={16}/>使用许可</h3>
      <div className="law"><strong>{law.name || '许可待确认'}</strong><span>{item.group || '未确认'}</span></div>
      <dl>
        <dt>归属</dt><dd>{law.attribution || item.repo}</dd>
        <dt>商用</dt><dd>{law.commercial || '待确认'}</dd>
        <dt>再分发</dt><dd>{law.redistribution || '待确认'}</dd>
      </dl>
      {law.notes && <p>{law.notes}</p>}
      <p>依赖与媒体素材需分别核对使用许可。</p>
      {law.text && <details><summary>{online?'查看许可原文':'查看本地许可原文'}</summary><pre>{law.text}</pre></details>}
      {law.path && url && <a href={url} target="_blank" rel="noopener noreferrer">上游许可原文 <Icon name="send" size={13}/></a>}
    </section>
    <section className="facts">
      <h3><Icon name="box" size={16}/>来源与版本</h3>
      <dl>
        <dt>仓库</dt><dd><a href={github(item.repo,item.commit)} target="_blank" rel="noopener noreferrer">{item.repo}<Icon name="send" size={13}/></a></dd>
        <dt>提交</dt><dd><code>{item.commit}</code></dd>
        <dt>入口</dt><dd>{link ? <a href={link} target="_blank" rel="noopener noreferrer">{item.entry}<Icon name="send" size={13}/></a> : item.entry}</dd>
        <dt>实现 ID</dt><dd><code>{item.id}</code></dd>
        <dt>版本哈希</dt><dd><code>{item.hash}</code></dd>
        {item.evidence && <><dt>归并依据</dt><dd>{item.evidence}</dd></>}
        {item.rule && <><dt>规则版本</dt><dd>{item.rule}</dd></>}
        <dt>依赖</dt><dd>{item.dependencies.join('、') || '索引未列出依赖'}</dd>
      </dl>
    </section>
  </>
}
type Actions = {open:(id:string)=>void, tag:(value:string)=>void, snapshot?:string}
function Session({data,open,tag,preferred,snapshot}: {data:Detail,preferred?:string} & Actions) {
  const [choice, setChoice] = useState('')
  const impl = data.implementations.find(i=>i.id===(choice||preferred||data.variant))||data.implementations[0]
  const [tab,setTab] = useState<'preview'|'source'>('preview')
  if(!impl) return <div className="error">该条记录没有可用实现。</div>
  const canView = impl.preview!=='源码'
  const show = canView && tab==='preview'
  return <div className="session">
    <section className="workspace">
      <div className="tabs">
        <button aria-pressed={show} disabled={!canView} onClick={()=>setTab('preview')}><Icon name="eye"/>预览</button>
        <button aria-pressed={!show} onClick={()=>setTab('source')}><Icon name="code"/>源码</button>
        <span><Icon name={previewIcons[impl.preview]} size={14}/>{label[impl.preview]}</span>
      </div>
      {show ? <Stage key={impl.id} implementation={impl} snapshot={snapshot}/> : <Source key={impl.id} item={impl}/>}
    </section>
    <aside className="inspector">
      {data.description && <p className="description">{data.description}</p>}
      <div className="detail-tags">{data.tags.filter(t=>t.length<=32).map(t=><button key={t} onClick={()=>tag(t)}>{t}</button>)}</div>
      <div className="identity"><code>{data.id}</code><Clipboard value={data.id} title="复制 ID"/></div>
      <section className="facts">
        <h3><Icon name="layers" size={16}/>实现与变体 <small>{data.implementations.length}</small></h3>
        <select aria-label="选择实现与变体" value={impl.id} onChange={e=>{setChoice(e.target.value); setTab('preview')}}>
          {data.implementations.map((i,n)=><option value={i.id} key={i.id}>{n+1}. {label[i.preview]} · {i.label} · {i.repo} · {i.group}</option>)}
        </select>
        {impl.reason && <p className={canView?'':'issue'}>{impl.reason}</p>}
      </section>
      <Origin item={impl}/>
      {!!data.similar?.length && <section className="facts">
        <h3><Icon name="filter" size={16}/>相似项待复核</h3>
        {data.similar.map(s=><button key={s.id} className="similar" onClick={()=>open(s.id)}>
          <b>{s.title}</b><span>{s.reason}</span>
        </button>)}
      </section>}
    </aside>
  </div>
}
type DetailProps = Actions & {id:string, close:()=>void, before?:string, after?:string, preferred?:string}
export function DetailView({id,close,open,tag,before,after,preferred,snapshot}:DetailProps){
  const dialog = useRef<HTMLDialogElement>(null)
  const {data,error,retry} = useRequest<Detail>('/api/item/'+encodeURIComponent(id))
  useEffect(()=>{
    const el = dialog.current!
    el.showModal()
    document.body.classList.add('locked')
    return ()=>{el.close();document.body.classList.remove('locked')}
  },[])
  useEffect(()=>{dialog.current?.scrollTo(0,0)},[id])
  return <dialog ref={dialog} aria-labelledby="itemTitle" className="details"
    onCancel={e=>{e.preventDefault(); close()}} onClick={e=>{if(e.target===e.currentTarget)close()}}>
    <div className="details-content">
      <header className="details-head">
        <button className="icon" aria-label="返回素材列表" onClick={close}><Icon name="back" size={20}/></button>
        <h2 id="itemTitle" title={data?.title}>{data?.title || '素材详情'}</h2>
        <button className="icon" disabled={!before} aria-label="上一条" onClick={()=>before&&open(before)}><Icon name="left"/></button>
        <button className="icon" disabled={!after} aria-label="下一条" onClick={()=>after&&open(after)}><Icon name="right"/></button>
        <button className="icon close" aria-label="关闭详情" title="关闭详情 · Esc" onClick={close}><Icon name="close" size={20}/></button>
        <WindowTools/>
      </header>
      {error ? <div className="error">{error}<button onClick={retry}>重试</button></div> :
      data ? <Session key={id} data={data} open={open} tag={tag} preferred={preferred} snapshot={snapshot}/> : <div className="loading">正在读取素材…</div>}
    </div>
  </dialog>
}
