import {useEffect, useState} from 'react'
import {online, readOnline} from './在线数据'

export type Counted = {name: string, count: number}
export type Stats = {
  total: number, variants: number, snapshot: string, updated: string, previewable?: number
  sections?: Counted[], categories: Counted[], tags: Counted[], groups: Counted[], repos: Counted[], previews: Counted[]
}
export type Preview = '交互' | '播放' | '静态' | '源码'
export type Item = {
  id: string, variant: string, title: string, description: string, category: string, tags: string[]
  repo: string, group: string, preview: Preview, variants: number, entry: string, excerpt?: string, cover?:boolean, posterOnly?:boolean
}
export type License = {
  name: string, group: string, path: string, attribution: string, commercial: string,
  redistribution: string, notes: string, text?: string
}
export type Implementation = {
  id: string, label: string, repo: string, commit: string, entry: string, group: string,
  preview: Preview, license: License, dependencies: string[], reason: string, hash: string,
  files: string[], evidence?:string, rule?:string, cover?:boolean, posterOnly?:boolean
}
export type Detail = Item & {
  implementations: Implementation[], similar: {id: string, title: string, reason: string}[]
}
export type Results = {items: Item[], total: number, page: number}
export type Filters = {q: string, category: string, tag: string, group: string, repo: string, preview: string}
export const empty: Filters = {q:'', category:'', tag:'', group:'', repo:'', preview:''}
export type Route = Filters & {page: number, id: string, section:string, view:string}
export const pageSize = 24
export const format = new Intl.NumberFormat('zh-CN').format
export const label = {交互:'可交互', 播放:'可播放', 静态:'静态参考', 源码:'仅源码'}
export function readRoute(): Route {
  const params = new URLSearchParams(location.hash.slice(1))
  const fields = {...empty}
  for(const key of Object.keys(fields) as (keyof Filters)[]) fields[key] = params.get(key) || ''
  const section=params.get('section') || '组件'
  const view=params.get('view') || (Object.values(fields).some(Boolean)||params.has('page')?'library':'home')
  return {...fields, section,view,page: Math.min(999999, Math.max(1, parseInt(params.get('page') || '1') || 1)), id: params.get('id') || ''}
}
export function query(fields: Partial<Route>){
  const params = new URLSearchParams()
  for(const [key,val] of Object.entries(fields)){
    if(val && !(key === 'page' && val === 1)) params.set(key, String(val))
  }
  return params.toString()
}
export function searchUrl(route: Route) {
  const {id: _id, view:_view, ...rest} = route
  return '/api/search?' + new URLSearchParams({...Object.fromEntries(new URLSearchParams(query(rest))),page:String(route.page),limit:String(pageSize)})
}
export function sourceUrl(id: string, file: string){
  return '/api/source/' + encodeURIComponent(id) + '?' + new URLSearchParams({file})
}
export function repoUrl(repo: string){
  if(/^[A-Za-z0-9_-]+\/[A-Za-z0-9_.-]+$/.test(repo)&&!/^\.{1,2}$/.test(repo.split('/')[1])) return 'https://github.com/'+repo
}
export function github(repo: string, commit: string, path?: string){
  if(!repoUrl(repo) || !/^[\da-f]{7,64}$/i.test(commit)) return
  if(path?.startsWith('https://github.com/' + repo + '/')) return path
  if(path && (/^[a-z]+:/i.test(path) || path.split(/[\\/]/).includes('..'))) return
  return 'https://github.com/' + repo + (path ? '/blob/' : '/tree/') + commit +
    (path ? '/' + path.replaceAll('\\','/').split('/').map(encodeURIComponent).join('/') : '')
}
type Resource<T> = {url: string, data?: T, error?: string}
export function useRequest<T>(url: string, plain = false, revision?:string) {
  const [state, setState] = useState<Resource<T>>({url:''})
  const [attempt, setAttempt] = useState(0)
  useEffect(() => {
    if(!url) return
    const controller = new AbortController()
    const timer = window.setTimeout(()=> controller.abort('timeout'), online ? 30000 : 18000)
    async function load(){
      try{
        if(online){
          const data = await readOnline<T>(url,controller.signal)
          if(!controller.signal.aborted) setState({url,data})
          return
        }
        const res = await fetch(url, {signal: controller.signal, cache:'no-cache', redirect:'error', credentials:'omit'})
        if(!res.ok) throw Error(res.status===404 ? '索引里没有这条记录，可能已切换版本。' : '服务返回错误 ' + res.status)
        const data = plain ? await res.text() : await res.json()
        if(!controller.signal.aborted) setState({url, data})
      }catch(e){
        if(controller.signal.reason==='timeout') setState({url, error:online?'网络响应超时，请稍后重试。':'本地服务响应超时。'})
        else if(!controller.signal.aborted) setState({url, error: e instanceof TypeError ? (online?'网络连接失败，请稍后重试。':'请检查本地设计库服务是否正在运行。') : (e as Error).message})
      }finally{ clearTimeout(timer) }
    }
    void load()
    return () => {clearTimeout(timer);controller.abort()}
  }, [url, plain, attempt, revision])
  const retry = () => { setState({url}); setAttempt(n=>n+1) }
  return {...(state.url === url ? state : {url, data:undefined, error:undefined}), retry}
}
