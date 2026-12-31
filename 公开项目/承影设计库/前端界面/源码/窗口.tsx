import {useEffect, useState} from 'react'
import {Icon} from './符号'

type Bridge = {
  postMessage:(command:string)=>void
  addEventListener:(event:'message',handler:(e:MessageEvent)=>void)=>void
  removeEventListener:(event:'message',handler:(e:MessageEvent)=>void)=>void
}
const bridge=(window as Window & {chrome?:{webview?:Bridge}}).chrome?.webview
export const desktop=Boolean(bridge&&window.top===window&&new URLSearchParams(location.search).get('desktop')==='1')
if(desktop)document.documentElement.classList.add('desktop')
function send(cmd:string){ if(desktop)bridge?.postMessage(cmd) }

export function useDesktop(dark:boolean){
  useEffect(()=>{send(dark?'dark':'light')},[dark])
  useEffect(()=>{
    if(!desktop)return
    send('ready')
    const refresh=(e:KeyboardEvent)=>{
      if(e.key==='F5'&&!e.repeat&&!e.isComposing){e.preventDefault();location.reload()}
    }
    window.addEventListener('keydown',refresh)
    return ()=>window.removeEventListener('keydown',refresh)
  },[])
}
export function HistoryTools(){
  const [can,set]=useState('00')
  useEffect(()=>{
    if(!desktop)return
    function update(e:MessageEvent){
      if(typeof e.data==='string'&&/^nav:[01]{2}$/.test(e.data))set(e.data.slice(4))
    }
    bridge?.addEventListener('message',update)
    return ()=>bridge?.removeEventListener('message',update)
  },[])
  if(!desktop)return null
  return <div className="desktop-history">
    <button className="icon" aria-label="后退" title="后退" disabled={can[0]==='0'} onClick={()=>send('back')}><Icon name="left" size={18}/></button>
    <button className="icon" aria-label="前进" title="前进" disabled={can[1]==='0'} onClick={()=>send('forward')}><Icon name="right" size={18}/></button>
  </div>
}
export function WindowTools(){
  const [maximized,set]=useState(()=>document.documentElement.dataset.zoom==='yes')
  useEffect(()=>{
    if(!desktop)return
    function handle(e:MessageEvent){
      if(e.data!=='normal'&&e.data!=='maximized')return
      const on=e.data==='maximized'
      document.documentElement.dataset.zoom=on?'yes':'no'
      set(on)
    }
    bridge?.addEventListener('message',handle)
    return ()=>bridge?.removeEventListener('message',handle)
  },[])
  if(!desktop)return null
  const zoom=maximized?'还原窗口':'最大化'
  return <div className="window-tools" role="group" aria-label="窗口控制">
    <button aria-label="最小化" title="最小化" onClick={()=>send('minimize')}>
      <svg aria-hidden="true" viewBox="0 0 16 16"><path d="M2.5 8.5h11"/></svg>
    </button>
    <button aria-label={zoom} title={zoom} onClick={()=>send('maximize')}>
      <svg aria-hidden="true" viewBox="0 0 16 16">{maximized?<path d="M5.5 4V2.5h8v8H12M2.5 5.5h8v8h-8z"/>:<rect x="3" y="3" width="10" height="10" rx="1.6"/>}</svg>
    </button>
    <button className="quit" aria-label="关闭窗口" title="关闭窗口" onClick={()=>send('close')}>
      <svg aria-hidden="true" viewBox="0 0 16 16"><path d="M3 3l10 10M13 3 3 13"/></svg>
    </button>
  </div>
}
