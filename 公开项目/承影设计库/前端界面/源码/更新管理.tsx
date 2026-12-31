import {useEffect,useRef,useState} from 'react'
import {Stats,format,github,repoUrl,useRequest} from './接口'
import {online} from './在线数据'
import {Icon} from './符号'
import {desktop} from './窗口'

export type Panel='help'|'sources'|'updates'
type Update={
  snapshot:string,interval:number,lastSuccess:string|null,nextDue:string|null,busy:boolean,phase:string,
  last:{action:string,result:string,time:string,added:number|null,removed:number|null,error?:string}|null,
  repos:{name:string,commit:string,count:number,status:string,added:number|null}[],
  snapshots:{id:string,time:string,total:number,available:boolean}[],error?:string
}
type Action={action:'sync'}|{action:'rollback',snapshot:string}|{action:'interval',days:number}
const intervals=new Map([[1,'每天'],[3,'每 3 天'],[7,'每周'],[14,'每两周'],[30,'每 30 天'],[0,'仅手动']])
const formatter=new Intl.DateTimeFormat('zh-CN',{
  year:'numeric',month:'2-digit',day:'2-digit',hour:'2-digit',minute:'2-digit',hourCycle:'h23'
})
function date(value?:string|null){
  return value&&Number.isFinite(Date.parse(value))?formatter.format(new Date(value)):'暂无记录'
}
async function request(action?:Action,signal?:AbortSignal){
  const res=await fetch('/api/updates',{
    method:action?'POST':'GET',cache:'no-store',credentials:'omit',redirect:'error',
    headers:action?{'Content-Type':'application/json'}:{},
    body:action?JSON.stringify(action):undefined,
    signal:signal?AbortSignal.any([signal,AbortSignal.timeout(20000)]):AbortSignal.timeout(20000)
  })
  const data=await res.json().catch(()=>null)
  if(!res.ok||!data||(action?!data.ok:!Array.isArray(data.repos)||!Array.isArray(data.snapshots))){
    throw Error(data?.error||'无法读取更新信息，请检查本地设计库服务。')
  }
  return data as Update
}
function reason(e:unknown){
  if(e instanceof DOMException&&e.name==='TimeoutError')return '本地服务响应超时，请刷新状态后再操作。'
  return e instanceof Error&&!(e instanceof TypeError)?e.message:'无法连接本地设计库服务。'
}
export function useUpdates(open:boolean,snapshot:string|undefined,onVersion:(value:string)=>void){
  const [status,setStatus]=useState<Update>()
  const [watch,setWatch]=useState(false)
  const [loading,setLoading]=useState(false)
  const [sending,setSending]=useState<Action>()
  const [readError,setReadError]=useState('')
  const [writeError,setWriteError]=useState('')
  const [attempt,setAttempt]=useState(0)
  const busy=!!status?.busy||!!sending&&sending.action!=='interval'
  const active=open||watch
  function retry(){
    setWriteError('')
    setAttempt(i=>i+1)
  }
  useEffect(()=>{
    if(online||!active||sending)return
    const controller=new AbortController()
    let timer=0
    async function read(){
      let delay=15000
      try{
        const data=await request(undefined,controller.signal)
        if(controller.signal.aborted)return
        setStatus(data)
        setReadError('')
        if(data.busy)delay=2000
        else if(!data.phase&&data.snapshot&&data.snapshot!==snapshot)onVersion(data.snapshot)
        setWatch(data.busy)
      }catch(e){
        if(!controller.signal.aborted){
          setReadError(reason(e))
          if(!open)setWatch(false)
        }
      }finally{
        if(!controller.signal.aborted){
          setLoading(false)
          timer=window.setTimeout(read,delay)
        }
      }
    }
    setLoading(true)
    void read()
    return ()=>{controller.abort();clearTimeout(timer)}
  },[active,open,sending,attempt,snapshot,onVersion])
  // 未打开面板时只查当前索引。发现切换后再确认同步事务已经提交。
  useEffect(()=>{
    if(online||active||!snapshot||sending)return
    const controller=new AbortController()
    async function check(){
      if(document.hidden)return
      try{
        const response=await fetch('/api/stats',{signal:controller.signal,cache:'no-store'})
        if(response.ok&&(await response.json()).snapshot!==snapshot&&!controller.signal.aborted)setWatch(true)
      }catch{/* 离线时等下一次检查。 */}
    }
    const timer=window.setInterval(check,60000)
    document.addEventListener('visibilitychange',check)
    return ()=>{controller.abort();clearInterval(timer);document.removeEventListener('visibilitychange',check)}
  },[active,snapshot,sending])
  const disabled=online||loading||!!sending||!!readError||busy
  async function submit(action:Action){
    if(disabled)return false
    setSending(action)
    setWriteError('')
    try{
      await request(action)
      return true
    }catch(e){
      setWriteError(reason(e))
      return false
    }finally{
      setLoading(true)
      setWatch(true)
      setSending(undefined)
    }
  }
  return {status,busy,loading,disabled,sending,submit,retry,error:readError||writeError}
}
type Controller=ReturnType<typeof useUpdates>
type Index=ReturnType<typeof useRequest<Stats>>

function Sources({index}:{index:Index}){
  if(index.error)return <div className="error" role="alert">{index.error}<button onClick={index.retry}>重试</button></div>
  if(!index.data)return <p className="loading" role="status">正在读取收录仓库…</p>
  if(!index.data.repos.length)return <p className="loading">当前版本还没有收录仓库。</p>
  return <ul className="repo-list">
    {index.data.repos.map(({name})=>{
      const url=repoUrl(name)
      return <li key={name}><a href={url} target="_blank" rel="noopener noreferrer">
        <strong>{name}</strong><span>{url||'地址无效'}</span>{url&&<Icon name="diagonal" size={14}/>}
      </a></li>
    })}
  </ul>
}
function Links(){
  return <div className="online-links">
    <a href="https://github.com/chengying-ai/community/releases/tag/承影设计库-v1.4.0" target="_blank" rel="noopener noreferrer">下载桌面版 <Icon name="diagonal" size={13}/></a>
    <a href="https://github.com/chengying-ai/community/tree/main/公开项目/承影设计库" target="_blank" rel="noopener noreferrer">查看源码 <Icon name="diagonal" size={13}/></a>
    <a href="./来源声明.txt" target="_blank" rel="noopener noreferrer">许可与归属 <Icon name="diagonal" size={13}/></a>
  </div>
}
function Help({stats}:{stats?:Stats}){
  return <div className="guide">
    <p>在组件、应用和创意之间切换。按 / 搜索，点卡片右上角的书签，收藏到{desktop?'桌面版':'当前浏览器'}。</p>
    <p>移入卡片看动效或试用控件。点标题或放大图标，查看不同实现、源码和使用许可。无法预览的素材会注明原因。</p>
    {online?<><p>点顶栏的来源数量，直达各个 GitHub 仓库。部分素材仅展示静态参考或原作链接，请按原作者许可使用。</p>
      <p>在线版每周自动检查更新。点搜索左侧的双箭头，查看最新同步时间和各仓库版本。需要离线使用、手动同步或回滚时，请下载桌面版。</p>
      <Links/></>:<p>点顶栏的来源数量查看 GitHub 仓库。点搜索左侧的双箭头，立即更新素材、调整自动检查频率，或回滚到本地快照。</p>}
    {desktop&&<p>拖动顶栏空白处移动窗口，双击可最大化或还原。</p>}
    <div className="local-line"><i className="signal"/>{stats?format(stats.total)+' 项素材 · '+format(stats.previewable||0)+' 项可预览 · '+stats.repos.length+' 个来源':online?'正在加载素材…':'正在连接本地索引'}</div>
  </div>
}

type SiteUpdate={snapshot:string,updated:string,repos:{name:string,count:number,commit:string}[]}
function OnlineUpdates({stats}:{stats?:Stats}){
  const {data,error,retry}=useRequest<SiteUpdate>('/api/updates')
  if(error)return <div className="error" role="alert">{error}<button onClick={retry}>重试</button></div>
  if(!data)return <p role="status" className="loading">正在读取最新版本…</p>
  const newer=stats&&data.snapshot!==stats.snapshot
  return <>
    <div className="sync-overview">
      <div role="status">
        <h3>{newer?'有新版本可用':'在线版每周自动更新'}</h3>
        <p>周一 05:23（北京时间）计划检查全部来源</p>
      </div>
      <button className={newer?'primary':'secondary'} onClick={()=>location.reload()}>
        <Icon name="refresh" size={16}/>{newer?'载入新版本':'刷新页面'}
      </button>
    </div>
    <dl className="sync-metrics">
      <div><dt>收录仓库</dt><dd>{format(data.repos.length)}</dd></div>
      <div><dt>当前素材</dt><dd>{stats?format(stats.total):'—'}</dd></div>
      <div><dt>最近同步</dt><dd>{date(data.updated)}</dd></div>
    </dl>
    <Links/>
    <table className="repo-status">
      <thead><tr><th>仓库</th><th>收录提交</th><th>素材</th><th>状态</th></tr></thead>
      <tbody>{data.repos.map(row=><tr key={row.name}>
        <th scope="row"><a href={repoUrl(row.name)} target="_blank" rel="noopener noreferrer">{row.name}</a></th>
        <td><a href={github(row.name,row.commit)} target="_blank" rel="noopener noreferrer"><code title={row.commit}>{row.commit.slice(0,8)}</code></a></td>
        <td>{format(row.count)}</td>
        <td>{row.count?'已收录':'暂无素材'}</td>
      </tr>)}</tbody>
    </table>
  </>
}

function Rollback({data,updates,back}:{data:Update,updates:Controller,back:()=>void}){
  const [choice,select]=useState('')
  const available=data.snapshots.filter(row=>row.available&&row.id!==data.snapshot)
  const selected=available.find(row=>row.id===choice)
  return <section className="rollback">
    <h3>版本回滚</h3>
    <p>{available.length?'请选择要恢复的本地快照。回滚后会按当前检查间隔推迟下次自动更新。':'暂无可回滚的其他快照。成功切换到新版本后，可在这里恢复之前的版本。'}</p>
    <div className="rollback-actions">
      <button className="secondary" onClick={back}>返回更新管理</button>
      <button className="primary" disabled={updates.disabled||!selected}
        onClick={async()=>{if(selected&&await updates.submit({action:'rollback',snapshot:selected.id}))back()}}>
        <Icon name="history" size={16}/>确认回滚
      </button>
    </div>
    <fieldset disabled={updates.disabled}>
      <legend>本地快照</legend>
      {data.snapshots.map(row=>{
        const current=row.id===data.snapshot
        return <label key={row.id}>
          <input type="radio" name="snapshot" value={row.id} checked={choice===row.id}
            disabled={current||!row.available} onChange={()=>select(row.id)}/>
          <span>{date(row.time)} <code>{row.id}</code></span>
          <span>{current?'当前版本':!row.available?'不可用':format(row.total)+' 项素材'}</span>
        </label>
      })}
    </fieldset>
  </section>
}

function Updates({updates}:{updates:Controller}){
  const [history,showHistory]=useState(false)
  const {status:data,busy,sending,error,disabled,submit}=updates
  const last=data?.last
  const issue=error||(!busy&&(data?.phase||last?.error||data?.error))
  const current=data?.snapshots.find(row=>row.id===data.snapshot)
  return <>
    {issue&&<div className="error" role="alert"><Icon name="warning" size={16}/>{issue}
      {error&&<button onClick={updates.retry}>刷新状态</button>}
    </div>}
    {!data?!error&&<p className="loading" role="status">正在读取更新记录…</p>:
    history?<Rollback data={data} updates={updates} back={()=>showHistory(false)}/>:
    <>
      <div className="sync-overview">
        <div role="status" aria-live="polite">
          <h3>{busy?<><Icon name="sync"/>{data.phase||(sending?.action==='rollback'?'正在回滚…':'正在更新…')}</>:
            last?<>{last.action} · {last.result}</>:'尚无更新记录'}</h3>
          <p>{busy?'可关闭此面板继续浏览。':
            (last?.error?'最近尝试 ':'最近更新 ')+date(last?.time||current?.time)}</p>
        </div>
        <div className="sync-actions">
          <button className="secondary" disabled={disabled} onClick={()=>showHistory(true)}><Icon name="history" size={16}/>版本回滚</button>
          <button className="primary" disabled={disabled} onClick={()=>void submit({action:'sync'})}><Icon name="sync" size={16}/>立即更新</button>
        </div>
      </div>
      <dl className="sync-metrics">
        <div><dt>新增素材</dt><dd>{last?.added!=null?format(last.added):'—'}</dd></div>
        <div><dt>移除素材</dt><dd>{last?.removed!=null?format(last.removed):'—'}</dd></div>
        <div><dt>上次全量同步</dt><dd>{date(data.lastSuccess)}</dd></div>
      </dl>
      <div className="schedule">
        <label>自动检查
          <select disabled={disabled} value={sending?.action==='interval'?sending.days:data.interval}
            onChange={e=>void submit({action:'interval',days:Number(e.target.value)})}>
            {!intervals.has(data.interval)&&<option value={data.interval}>每 {data.interval} 天</option>}
            {Array.from(intervals,([days,title])=><option key={days} value={days}>{title}</option>)}
          </select>
        </label>
        <p>{!data.interval?'已关闭自动更新':data.nextDue?'下次到期 '+date(data.nextDue):'启动或运行期间检查'}</p>
      </div>
      <table className="repo-status">
        <thead><tr><th>仓库 · {data.repos.length}</th><th>当前提交</th><th>素材</th><th>新增</th><th>状态</th></tr></thead>
        <tbody>{data.repos.map(row=><tr key={row.name}>
          <th scope="row"><a href={repoUrl(row.name)} target="_blank" rel="noopener noreferrer">{row.name}</a></th>
          <td><code title={row.commit}>{row.commit?.slice(0,8)||'—'}</code></td>
          <td>{format(row.count)}</td>
          <td>{row.added==null?'—':row.added>0?'+'+format(row.added):'0'}</td>
          <td>{row.status}</td>
        </tr>)}</tbody>
      </table>
    </>}
  </>
}

export function LibraryPanel({panel,close,index,updates}:{panel:Panel,close:()=>void,index:Index,updates:Controller}){
  const dialog=useRef<HTMLDialogElement>(null)
  const title={help:'如何使用',sources:'收录仓库',updates:'更新管理'}[panel]
  useEffect(()=>{
    const el=dialog.current!
    el.showModal()
    return ()=>el.close()
  },[])
  return <dialog className={'library-panel '+panel} ref={dialog} aria-labelledby="panelTitle"
    onCancel={e=>{e.preventDefault();close()}} onClick={e=>{if(e.target===e.currentTarget)close()}}>
    <div className="panel-content">
      <header>
        <h2 id="panelTitle">{title}</h2>
        {panel==='sources'&&index.data&&<span>{index.data.repos.length} 个来源 · GitHub</span>}
        <button className="icon" aria-label={'关闭'+title} title="关闭 · Esc" onClick={close}><Icon name="close" size={20}/></button>
      </header>
      <div className="panel-scroll">
        {panel==='help'?<Help stats={index.data}/>:panel==='sources'?<Sources index={index}/>:
          online?<OnlineUpdates stats={index.data}/>:<Updates updates={updates}/>}
      </div>
    </div>
  </dialog>
}
