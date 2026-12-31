// 仅登记本项目已核过 SHA256 的脚本，不为新提交自动放行。独立实测只记录当时已测到的样本。
// 主程序还会执行完整端点质检，实际验收结果以“同步与质检报告”中的端点质检记录为准。
import {readFileSync,writeFileSync,renameSync,existsSync} from 'node:fs';
import {createHash} from 'node:crypto';
const p=s=>new URL(s,import.meta.url);
const load=s=>JSON.parse(readFileSync(p(s),'utf8'));
const candidates=load('候选清单.json');
const tests=existsSync(p('沙箱实测.json'))?load('沙箱实测.json'):{};
const white=load('审查白名单.json');
const out=[],seen=new Set();
let measured=0;
for(const row of candidates){
 const group=white[row.repo];
 if(!group||group.commit!==row.commit||!Object.hasOwn(group.digests,row.entry))throw Error('未审核版本 '+row.entry);
 for(const item of [row.runtime,row.script,row.css]) {
   if(seen.has(item))continue;
   if(!/^已编译\/[\u4e00-\u9fff]+_[0-9a-f]{20}\.(?:css|js)$/.test(item))throw Error('错误资源路径');
   const digest=createHash('sha256').update(readFileSync(p(item))).digest('hex');
   if(!item.includes(digest.slice(0,20)))throw Error('编译产物已改变 '+item);
   seen.add(item);
 }
 const t=tests[[row.runtime,row.script,row.css].join('|')];
 if(t){
   if(t.errors.length||!t.hostOffline||t.requests!==0||!t.box){
     console.log('沙箱未通过',row.entry,t.errors);continue;
   }
   measured++;
 }
 if(row.repo==='DavidHDev/react-bits')row.reason+=' 遵循系统的减少动态效果偏好，部分动效可能暂停。';
 out.push(row);
}
const payload=JSON.stringify(out,null,2)+'\n';
if(!existsSync(p('交互清单.json'))||readFileSync(p('交互清单.json'),'utf8')!==payload){
 writeFileSync(p('交互清单.更新中'),payload);
 renameSync(p('交互清单.更新中'),p('交互清单.json'));
}
console.log('登记',out.length,'项；独立沙箱实测',measured,'项（包含共用同一脚本的实现）。');
