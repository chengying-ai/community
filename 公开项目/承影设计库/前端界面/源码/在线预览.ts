// 预览资源只作为 JSON 文本取回。第三方 HTML 和脚本只在不具备同源权限的 iframe 中加载。
type Fragment = {html?:string,css?:string,script?:string,sheet?:string,runtime?:string}
const fragments = new Map<string,Promise<Record<string,Fragment>>>()
const resources = new Map<string,Promise<string>>()

// 共享正在传输的依赖。失败时不保留结果，重试可直接重新请求。
function memo<T>(cache:Map<string,Promise<T>>, key:string, load:()=>Promise<T>){
  const existing=cache.get(key)
  if(existing){
    cache.delete(key)
    cache.set(key,existing)
    return existing
  }
  const result=load().catch(e=>{
    if(cache.get(key)===result)cache.delete(key)
    throw e
  })
  cache.set(key,result)
  if(cache.size>64)cache.delete(cache.keys().next().value!)
  return result
}

async function read<T>(relative:string):Promise<T>{
  const response=await fetch(relative,{mode:'same-origin',redirect:'error',credentials:'omit',
    signal:AbortSignal.timeout(20000)})
  if(!response.ok)throw Error('预览资源暂不可用')
  return response.json()
}

function loadResource(key?:string){
  if(!key)return ''
  if(!/^[a-f0-9]{64}$/.test(key))throw Error('预览资源标识无效')
  return memo(resources,key,async()=>{
    const value=await read<string>('./资源/'+key+'.json')
    if(typeof value!=='string')throw Error('预览资源类型错误')
    const hash=await crypto.subtle.digest('SHA-256',new TextEncoder().encode(value))
    const digest=Array.from(new Uint8Array(hash),n=>n.toString(16).padStart(2,'0')).join('')
    if(digest!==key)throw Error('预览资源与已审查的版本不一致')
    return value
  })
}

export function coverUrl(id:string,snapshot?:string){
  return './封面/'+encodeURIComponent(id)+'.webp'+(snapshot?'?v='+encodeURIComponent(snapshot):'')
}

function retime(css:string,speed:number){
  if(speed===1)return css
  return css.replace(/(?:^|[;{])\s*(?:-webkit-)?(?:animation|transition)[^;{}]*/gi,match=>
    match.replace(/(\d*\.?\d+)(ms|s)\b/g,(_,n:string,unit:string)=>String(Number(n)/speed)+unit))
}

export async function previewDocument(id:string,rate=1,accent='',snapshot?:string){
  if(!/^[a-f0-9]{24}$/.test(id))throw Error('预览标识无效')
  const url='./预览/'+id.slice(0,3)+'.json'+(snapshot?'?v='+encodeURIComponent(snapshot):'')
  const data=await memo(fragments,url,()=>read<Record<string,Fragment>>(url))
  const item=data[id]
  if(!item)throw Error('此版本未提供预览')
  const [sheet,runtime,js]=await Promise.all([
    loadResource(item.sheet),loadResource(item.runtime),loadResource(item.script)])
  const speed=Number.isFinite(rate)?Math.max(.25,Math.min(3,rate)):1
  const color=/^#[0-9a-f]{6}$/i.test(accent)?accent:''
  const tone=color||'#24272d'
  const css=js?(item.css||''):retime(item.css||'',speed)
  if(/<\/style/i.test(sheet+css)||/<\/script/i.test(runtime+js))throw Error('预览边界无效')
  const nonce=btoa(String.fromCharCode(...crypto.getRandomValues(new Uint8Array(18))))
  const policy="default-src 'none'; base-uri 'none'; form-action 'none'; connect-src 'none'; "+
    "object-src 'none'; frame-src 'none'; worker-src 'none'; img-src data:; style-src 'unsafe-inline'; "+
    "script-src "+(js?"'nonce-"+nonce+"'":"'none'")
  const script=js?'<script nonce="'+nonce+'">window.__speed='+speed+';window.__color="'+color+'";\n'+
    runtime+'\n;\n'+js+'\n</script>':''
  return '<!doctype html><html lang="zh-CN"><head><meta charset="utf-8">'+
    '<meta http-equiv="Content-Security-Policy" content="'+policy+'">'+
    '<meta name="referrer" content="no-referrer"><meta name="viewport" content="width=device-width,initial-scale=1">'+
    '<style>html,body{width:100%;height:100%;margin:0}body{display:grid;place-items:center;overflow:hidden;'+
    'font-family:system-ui,"Microsoft Yahei",sans-serif;color:'+tone+';accent-color:'+tone+'}'+
    ':root{--accent:'+tone+';--speed:'+speed+'}\n'+sheet+'\n'+css+
    '\n</style></head><body>'+(item.html||'')+script+'</body></html>'
}
