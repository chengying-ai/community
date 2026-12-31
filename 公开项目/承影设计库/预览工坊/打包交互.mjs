import {build} from 'esbuild';
import {createHash} from 'node:crypto';
import fs from 'node:fs';
import path from 'node:path';
import {recipe} from './平台配方.mjs';
import {fileURLToPath} from 'node:url';
const base=fileURLToPath(new URL('.',import.meta.url));
const read = key=>fs.readFileSync(path.join(base,key),'utf8');
const white=JSON.parse(read('审查白名单.json'));
const dist='已编译';
fs.mkdirSync(path.join(base,dist),{recursive:true});
const hash=b=>createHash('sha256').update(b).digest('hex');
function write(key,data) {
  const p=path.join(base,key);
  if(fs.existsSync(p)&&read(key)===data)return;
  const tmp=p+'.更新中';
  fs.writeFileSync(tmp,data);fs.renameSync(tmp,p);
}
function save(prefix,src,ext) {
  // 防止 HTML 解析器提前截断内联资源。
  const data=src.replace(/<\/(script|style)/gi,'<\\/$1');
  const p=`${dist}/${prefix}_${hash(data).slice(0,20)}.${ext}`;
  write(p,data);return p;
}
const options={bundle:true,format:'iife',minify:true,charset:'utf8',write:false,platform:'browser',target:'chrome110',jsx:'automatic',define:{'process.env.NODE_ENV':'"production"'},absWorkingDir:base,tsconfigRaw:{},legalComments:'inline',outfile:'包.js',logLevel:'silent'};
const kits={};
for(const [name,mods] of Object.entries({基础:[],微动:['motion/react','clsx','tailwind-merge'],视频:['@remotion/player','remotion']})){
  const libs=['react','react-dom/client','react/jsx-runtime',...mods];
  const contents=`window.__packages={${libs.map(m=>`'${m}':require('${m}')`).join(',')}};`;
  const built=await build({...options,stdin:{contents,resolveDir:base}});
  kits[name]={libs,path:save('共享'+name,built.outputFiles[0].text,'js')};
}
const css=`html,body,#root{margin:0!important;padding:0!important;width:100%!important;height:100%!important;overflow:hidden;box-sizing:border-box}#root{display:flex;justify-content:center;align-items:center;color:#f3f3fa;background:#11111a;font-family:Inter,"Segoe UI","Microsoft Yahei",sans-serif;line-height:1.2;font-weight:600;font-size:clamp(17px,6vw,36px)}
#root.letter{font-size:clamp(18px,10vw,56px);font-weight:760;letter-spacing:-.045em}#root.letter p{margin:0}#root .glyph{padding:20px;display:grid;place-items:center;color:var(--tone);cursor:pointer}#root .glyph svg{display:block;overflow:visible}#root .pill,#root .pad,#root .slab{display:flex;align-items:center;padding:.85em 1.35em;line-height:1.1}
#root .pill{border-radius:80px;background:var(--tone);color:#141422;font-size:.8em}#root .slab{background:linear-gradient(128deg,#506aff,var(--tone) 40%,#ffba74);border-radius:18px;font-size:1.15em;gap:1.3em;height:2.4em;text-shadow:0 2px 10px #0004}
#root .relative{position:relative}#root .absolute{position:absolute}#root .inline-block{display:inline-block}#root .sr-only{position:absolute;clip:rect(0,0,0,0);width:1px;height:1px;overflow:hidden}#root .tabular-nums{font-variant-numeric:tabular-nums}#root [class~="left-1/2"]{left:50%}#root [class~="top-1/2"]{top:50%}#root .whitespace-nowrap{white-space:nowrap}#root .pixel-card{width:58vw;max-width:260px;height:67vh}`;
const rows=[],errors=[];
const jobs=[];
repositories:
for(const [repo,{commit,digests}] of Object.entries(white)){
  if(!/^[\w.-]+\/[\w.-]+$/.test(repo)||!/^[a-f0-9]{40}$/.test(commit))throw Error('仓库标识错误');
  const root=path.join(base,'..','原始仓库',repo.replace('/','__'));
  const pointer=path.join(root,'当前.json');
  const current=fs.existsSync(pointer)?JSON.parse(fs.readFileSync(pointer,'utf8')):null;
  const version=path.join(root,'版本',commit);
  // 不将旧提交的文件用于新版本。缺少固定版本时其余仓库仍可独立打包。
  if(current?.repo!==repo||current.commit!==commit||!fs.existsSync(version)){
    console.warn(repo,'当前版本与审查基线不匹配或尚未下载，跳过该仓库。');
    continue;
  }
  const files=new Map();
  for(const [p,d] of Object.entries(digests)){
    if(!/^[\w./-]+$/.test(p)||p.includes('..')||p.startsWith('/'))throw Error('文件路径错误');
    const file=path.join(version,p);
    if(!fs.existsSync(file)){
      console.warn(repo,'缺少已审文件，跳过该仓库。',p);
      continue repositories;
    }
    if(!fs.realpathSync(file).startsWith(fs.realpathSync(version)+path.sep))throw Error('文件离开上游版本');
    const bytes=fs.readFileSync(file);
    if(hash(bytes)!==d) throw Error('审查后文件变更，拒绝编译 '+p);
    files.set(p,bytes.toString('utf8'));
  }
  for(const [entry,source] of files){
    const spec=recipe(repo,entry,source);
    if(spec)jobs.push({repo,commit,files,entry,spec});
  }
}
async function pack({repo,commit,files,entry,spec}){
  const kit=kits[spec.type]??kits.基础;
  const plugin={name:'audited',setup(builder){
    builder.onResolve({filter:/.*/},({path:p,importer})=>{
      if(kit.libs.includes(p))return {path:p,namespace:'kit'};
      if(p==='@paper-design/shaders')return {path:'便捷导出',namespace:'paper'};
      let key=p==='original'?entry:p==='@/lib/utils'?'lib/utils.ts':p.startsWith('@/remotion/lib/')?p.replace('@/remotion/','apps/web/registry/bases/default/'):p.startsWith('.')?path.posix.join(path.posix.dirname(importer),p):p;
      key=key.replace(/\.js$/,'');
      for(const suffix of ['','.ts','.tsx'])if(files.has(key+suffix))return {path:key+suffix,namespace:'originals'};
      throw new Error('未核准导入 '+p);
    });
    builder.onLoad({filter:/.*/,namespace:'originals'},({path:p})=>({contents:files.get(p),loader:path.posix.extname(p).slice(1)}));
    builder.onLoad({filter:/.*/,namespace:'kit'},({path:p})=>({contents:`module.exports=window.__packages['${p}'];`}));
    builder.onLoad({filter:/.*/,namespace:'paper'},()=>({contents:['empty-pixel','get-shader-color-from-string','shader-mount','shader-sizing','shaders/'+path.posix.basename(spec.legacy,'.ts')].map(n=>`export * from 'packages/shaders/src/${n}.ts';`).join('\n')}));
  }};
  const contents=`import React,{useState,useEffect} from 'react';
    import {createRoot} from 'react-dom/client';
    import ${spec.name?'{'+spec.name+' as View}':'View'} from 'original';
    const speed=Math.max(.25,Math.min(3,Number(window.__speed)||1));
    const tone=/^#[0-9a-f]{6}$/i.test(window.__color)?window.__color:'#86a5ff';
    const root=document.getElementById('root'); root.className='${spec.attr||''}';root.style.setProperty('--tone',tone);
    ${spec.extra||''}
    function App(){
      ${spec.jsx.includes('tick')?'const [tick,setTick]=useState(0); useEffect(()=>{const h=setInterval(()=>setTick(n=>n+1),2550/speed);return()=>clearInterval(h)},[]);':''}
      return (${spec.jsx})
    }
    createRoot(root).render(<App/>);`;
  const result=await build({...options,stdin:{contents,loader:'tsx'},plugins:[plugin]});
  const js=result.outputFiles.find(p=>p.path.endsWith('.js')).text;
  const style=result.outputFiles.find(p=>p.path.endsWith('.css'))?.text??'';
  const item={repo,commit,entry,preview:spec.mode,script:save('组件',js,'js'),runtime:kit.path,css:save('排版',css+style,'css'),reason:spec.why};
  rows.push(item);
  if(spec.legacy) rows.push({...item,entry:spec.legacy});
}
let at=0;
await Promise.all(Array.from({length:5},async()=>{
  while(at<jobs.length){
    const job=jobs[at++];
    try{await pack(job)}catch(e){errors.push([job.entry,e.message]);}
  }
}));
rows.sort((a,b)=>(a.repo+a.entry).localeCompare(b.repo+b.entry,'en'));
console.log('编译完成',rows.length, Object.fromEntries(Object.keys(white).map(repo=>[repo,rows.filter(x=>x.repo===repo).length])));
if(errors.length){console.error(errors.length,'个错误',errors.slice(0,10));process.exitCode=1}
else write('候选清单.json',JSON.stringify(rows,null,2)+'\n');
