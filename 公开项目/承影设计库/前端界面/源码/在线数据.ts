/// <reference types="vite/client" />
import type {Detail, Implementation, Item, License, Results, Stats} from './接口'

export const online = import.meta.env.MODE === 'online'
type Home = {
  stats:Stats, parts:number, featured:Item[], sections:Record<string, Item[]>
  facets:Record<string, Record<string, Results>>
}
type Alternative = Pick<Item, 'repo'|'group'|'preview'|'variant'|'entry'|'cover'|'posterOnly'>
type Row = [Item, string, string, Alternative[]]
type Indexed = {card:Item, section:string, alternatives:Alternative[], title:string, keywords:string}
const known = new Map<string,Implementation>()

// 多个组件同时取首页、分面计数或检索分片时共用下载，网络失败后允许重试。
function shared<T>(read:()=>Promise<T>){
  let pending:Promise<T>|undefined
  return ()=>pending??=read().catch(error=>{pending=undefined;throw error})
}
async function file<T>(name:string,snapshot?:string,signal?:AbortSignal):Promise<T>{
  const url=new URL('./索引/'+name+'.json',document.baseURI)
  if(snapshot)url.searchParams.set('v',snapshot)
  const response=await fetch(url,{cache:snapshot?'default':'no-store',credentials:'omit',signal:signal??AbortSignal.timeout(26000)})
  if(!response.ok)throw Error('在线索引读取失败，请刷新页面后重试。')
  return response.json()
}
const home=shared(()=>file<Home>('首页'))
const laws=shared(async()=>file<Record<string,License>>('许可',(await home()).stats.snapshot))
const normalize=(text:string)=>text.normalize('NFKC').toLowerCase().replace(/[^\p{L}\p{N}]+/gu,' ').trim()

const index=shared(async()=>{
  const {stats,parts}=await home()
  const chunks=await Promise.all(Array.from({length:parts},(_,i)=>file<Row[]>('列表'+i,stats.snapshot)))
  return chunks.flat().map(([card,section,keys,alternatives]):Indexed=>({
    card,section,alternatives,title:normalize(card.title),
    keywords:normalize([keys,card.category,...card.tags,card.description,card.repo,
      ...alternatives.map(v=>v.repo)].join(' '))
  }))
})

function rank(row:Indexed, terms:string[]){
  let score=0
  for(const t of terms){
    if(row.title===t)score+=8
    else if(row.title.startsWith(t))score+=5
    else if(row.title.includes(t))score+=3
    else if(row.keywords.includes(t))score+=1
    else return -1
  }
  return score
}
async function search(q:URLSearchParams,signal?:AbortSignal):Promise<Results>{
  const value=(key:string)=>q.get(key)||''
  const section=value('section'), category=value('category'), tag=value('tag')
  const repo=value('repo'), group=value('group'), preview=value('preview')
  const terms=normalize(value('q').slice(0,128)).split(' ').filter(Boolean)
  const ids=value('ids')?new Set(value('ids').split(',')):null
  const limit=Math.min(100, Math.max(1,parseInt(value('limit'))||24))
  const page=Math.max(1,parseInt(value('page'))||1)
  const pageOf=(items:Item[],total=items.length):Results=>({page,total,items:items.slice((page-1)*limit,page*limit)})
  const manifest=await home()
  signal?.throwIfAborted()
  if(ids&&value('featured')==='1')return pageOf(manifest.featured.filter(c=>ids.has(c.id)))
  if(page===1&&!terms.length&&!ids&&!repo&&!group&&!tag&&Object.hasOwn(manifest.sections,section)){
    if(limit<=24&&!category&&!preview){
      const total=manifest.stats.sections?.find(row=>row.name===section)?.count
      return pageOf(manifest.sections[section],total)
    }
    if(limit===1&&(!category||!preview)){
      const key=category?'category:'+category:'preview:'+preview
      return manifest.facets[section][key]||pageOf([])
    }
  }
  const rows=await index()
  signal?.throwIfAborted()
  const matches:{card:Item,score:number}[]=[]
  const fits=(v:Alternative)=>(!repo||repo===v.repo)&&(!group||group===v.group)&&(!preview||preview===v.preview)
  for(const row of rows){
    const card=row.card
    if((section&&row.section!==section)||(ids&&!ids.has(card.id))||(category&&card.category!==category)||
      (tag&&!card.tags.includes(tag))||(preview&&preview!==card.preview))continue
    const score=rank(row,terms)
    if(score<0)continue
    const variant=fits(card)?card:row.alternatives.find(fits)
    if(variant)matches.push({score,card:variant===card?card:{...card,...variant}})
  }
  if(terms.length)matches.sort((a,b)=>b.score-a.score)
  return pageOf(matches.map(row=>row.card))
}

async function detail(id:string,signal?:AbortSignal){
  const {stats}=await home()
  const [batch,licenses]=await Promise.all([
    file<Record<string,Detail>>('详情/'+id.slice(0,2),stats.snapshot,signal),laws()
  ])
  const item=batch[id]
  if(!item)throw Error('此素材已更新或移除，请返回列表。')
  for(const impl of item.implementations){
    const law=licenses[impl.repo]
    if(!law||law.group!==impl.group)throw Error('许可记录已变化，请刷新页面。')
    const author=impl.repo==='uiverse-io/galaxy'?impl.entry.split('/').pop()?.match(/^(.+)_/u)?.[1]:''
    impl.license=author?{...law,attribution:author+' · '+law.attribution}:law
    known.set(impl.id,impl)
  }
  return item
}
async function source(id:string,filename:string,signal?:AbortSignal){
  const impl=known.get(id)
  if(!impl||impl.group!=='宽松开源'||impl.license.group!=='宽松开源')throw Error('请在原仓库查看此实现。')
  const name=filename||impl.entry
  const parts=name.split('/')
  if(!impl.files.includes(name)||parts.some(p=>!p||p==='.'||p==='..'||p.includes('\\'))||
    !/^[\w.-]+\/[\w.-]+$/.test(impl.repo)||impl.repo.includes('..')||!/^[a-f0-9]{40}$/.test(impl.commit))
    throw Error('文件不属于当前实现。')
  const url='https://raw.githubusercontent.com/'+impl.repo+'/'+impl.commit+'/'+parts.map(encodeURIComponent).join('/')
  const result=await fetch(url,{credentials:'omit',redirect:'error',referrerPolicy:'no-referrer',signal})
  if(!result.ok)throw Error('无法载入该版本的源码，请打开 GitHub 原文。')
  return result.text()
}

export async function readOnline<T>(url:string,signal?:AbortSignal):Promise<T>{
  const {pathname,searchParams:q}=new URL(url,document.baseURI)
  signal?.throwIfAborted()
  if(pathname==='/api/updates')return file<T>('更新',undefined,signal)
  if(pathname==='/api/stats')return (await home()).stats as T
  if(pathname==='/api/search')return await search(q,signal) as T
  const route=pathname.match(/^\/api\/(item|source)\/([a-f0-9]{24})$/)
  if(!route)throw Error('未找到对应素材。')
  return (route[1]==='item'?await detail(route[2],signal):await source(route[2],q.get('file')||'',signal)) as T
}
