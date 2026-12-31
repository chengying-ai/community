// 所有名称均来自审查白名单，不扫描新文件。示例文案、配色和图表数据只供本机预览。
const camel = s => s.split('-').map(w=>w[0].toUpperCase()+w.slice(1)).join('');
const video = {
  'aurora-bg':'colors={[tone,"#2bc6ae","#7355ef"]}',
  'particle-field':'color={tone} count={45} size={18}',
  'topographic-lines-bg':'indexColor={tone} lineColor="#61b4ba99" lineWidth={2.1}',
  'caustics-bg':'color={tone}',
  'voice-note-bubble':'durationInFrames={150} playedColor={tone} sender="声纹示例"',
  'audio-scrubber':'durationInFrames={150} playedColor={tone}',
  'badge-stamp':'size={315} color={tone} label="MADE" ringText="STUDIO" ringTextBottom="DESIGN"',
  'confetti-burst':'count={84} durationInFrames={55}',
  'dynamic-grid':'sweepColor={tone} spacing={42}',
  'gauge-dial':'value={84} color={tone} unit="%"',
  'globe-arc':'size={410} arcColor={tone}',
  'heatmap-grid':'cells={Array.from({length:7},(_,i)=>Array.from({length:15},(_,j)=>(i*3+j*j+2*j)%17))} cellSize={38} color={tone}',
  'connector-lines':'stroke={tone} width={600} height={340}',
  'orbit-motion':'showPath center={<span style={{font:"800 58px Arial"}}>Orbit</span>} children={["#ffb474",tone,"#ce78fb","#52eabb"].map(x=><div key={x} style={{width:52,height:52,background:x,borderRadius:"50%"}}/>)}',
  'radar-chart':'axes={["A","B","C","D","E","F"]} series={[{label:"A",values:[6,9,3,7,5,4],color:tone},{label:"B",values:[9,4,7,4,8,3],color:"#fd926f"}]}',
  'arrow-annotate':'',
  'glow-pulse':'color={tone} children={<span style={{font:"900 96px Arial",color:tone}}>Glow.</span>}',
  'gantt-timeline':'width={800} columns={["01","02","03","04","05"]} tasks={["Idea","Design","Build","Share"].map((label,i)=>({label,start:i,end:i+1.6,progress:.65}))}',
  'caption-emoji-beat':'text="Ideas in motion" beats={[{emoji:"💡",x:26,y:24,atInFrames:9},{emoji:"✨",x:80,y:38,atInFrames:24},{emoji:"🚀",x:55,y:74,atInFrames:46}]}',
};
const motion = {
  'animated-number':'<View value={tick%2?21445:8643}/>',
  magnetic:'<View actionArea="global" range={230}><div className="pill">Move closer ↗</div></View>',
  'spinning-text':'<View duration={10/speed} radius={6.3} fontSize={1.1}>{"MOTION · STUDIO · MOTION · STUDIO · "}</View>',
  'text-loop':'<View interval={1.4/speed}><span>Design.</span><span>Motion.</span><span>Stories.</span></View>',
  'text-morph':'<View>{tick%2?"Motion":"Emotion"}</View>',
  'text-scramble':'<View key={tick} duration={1/speed}>MOTION</View>',
  tilt:'<View rotationFactor={24}><div className="slab">Studio <small>↗</small></div></View>'
};
const bits = {
  SquishSwitch:'<View trackOnColor={tone} label="动效" defaultChecked />',
  LatticeLoader:'<View label="生成中" color={tone} cellSize={8}/>',
  StatusMark:'<View color={tone} size={52} spinDuration={1100/speed}/>',
  SignalOrb:'<View color={tone} size={Math.min(innerHeight*.78,200)} speed={speed}/>',
  WakeSlider:'<div style={{width:"66%"}}><View fillColor={tone}/></div>',
  SloshGauge:'<View interactive height={Math.min(innerHeight*.8,234)} liquidColor={tone}/>',
  RubberSegment:'<View items={["原图","暖调","冷调"].map(x=>({value:x,label:x}))} thumbColor={tone}/>',
  FoldSend:'<View label="试飞" pendingLabel="起飞中" successLabel="已抵达"/>',
  ScrubField:'<View label="圆角"/>',
  Magnet:'<View><div className="pill">Explore ↗</div></View>',
  GlareHover:'<View width="210px" height="108px" background="#312d57" borderColor="#8377ba"><b>Glare</b></View>',
  ClickSpark:'<View style={{display:"grid",placeItems:"center",cursor:"pointer"}} sparkColor={tone}>点亮星火</View>',
  StarBorder:'<View color={tone}>Star Border</View>',
  ElectricBorder:'<View color={tone} speed={speed}><div className="pad">Electric</div></View>',
  GradientText:'<View colors={[tone,"#ff95b9","#b497ff"]} animationSpeed={4/speed} followPointer>Flow.</View>',
  ShinyText:'<View text="Glimmer" shineColor={tone} speed={1.5/speed}/>',
  BlurText:'<View key={tick} text="In motion" delay={120/speed}/>',
  DecryptedText:'<View text="Resolve" speed={52/speed}/>',
  GlitchText:'<View speed={.65*speed}>GLITCH</View>',
  TrueFocus:'<View sentence="In Focus" borderColor={tone}/>',
  CountUp:'<View key={tick} to={1280} separator="," duration={1.5/speed}/>',
  CircularText:'<View text="DESIGN · MOTION · LIGHT · " size={Math.min(innerHeight*.8,200)} fontSize={15} color={tone} spinDuration={15/speed}/>',
  RotatingText:'<View texts={["Ideas","Motion","Stories"]} rotationInterval={1800/speed}/>',
  SpecularButton:'<View>Reflect ↗</View>',
  BorderGlow:'<View animated><div className="pad">Glow</div></View>',
  Counter:'<View value={tick%2?196:540} fontSize={58}/>',
  PixelCard:'<View><b>Pixel</b></View>'
};
const interactive = new Set(['SquishSwitch','JellyRadio','SignalOrb','WakeSlider','SloshGauge','ScrubField','FoldSend','RubberSegment','Magnet','GlareHover','ClickSpark','StarBorder','ElectricBorder','GradientText','DecryptedText','CircularText','SpecularButton','BorderGlow','PixelCard']);
export function recipe(repo,entry,source) {
  const slug = entry.split('/').pop().split('.')[0];
  const opt={jsx:'<View/>',fixture:entry,mode:'播放',type:'基础',why:'上游组件，示例参数。'};
  if(repo==='pqoqubbw/icons' && entry.startsWith('icons/')){
    const name=source.match(/export \{ (?:\w+ as )?(\w+) \}/)?.[1] || source.match(/export const (\w+)/)?.[1];
    if(!name) throw Error('缺图标导出 '+slug);
    return {...opt,name,jsx:'<View size={64} className="glyph"/>',mode:'交互',type:'微动',why:'移入和移出图标，触发原组件动画。'};
  }
  if(repo==='ibelick/motion-primitives' && motion[slug]) return {...opt,name:camel(slug),jsx:motion[slug],mode:['magnetic','tilt'].includes(slug)?'交互':'播放',type:'微动',why:'原组件搭配示例排版和内容。'};
  if(repo==='riaz37/remotion-ui' && slug in video) {
    const frames=slug==='confetti-burst'?48:['badge-stamp','arrow-annotate','glow-pulse','heatmap-grid','radar-chart','gauge-dial','gantt-timeline'].includes(slug)?90:150;
    const props=video[slug];
    return {...opt,name:camel(slug),type:'视频',why:'Remotion Player 本地渲染，30 帧/秒，无音轨。图表和波形均为演示数据。',
      extra:`import {Player} from '@remotion/player';
      function Scene(){return <div style={{width:"100%",height:"100%",display:"flex",alignItems:"center",justifyContent:"center",background:"#0c1120",color:"white"}}><View ${props}/></div>}`,
      jsx:`<Player component={Scene} compositionWidth={960} compositionHeight={540} durationInFrames={${frames}} fps={30} playbackRate={speed} loop controls autoPlay initiallyMuted numberOfSharedAudioTags={0} allowFullscreen={false} showVolumeControls={false} doubleClickToFullscreen={false} browserMediaControlsBehavior={{mode:'do-nothing'}} style={{width:"100%",height:"100%"}}/>`};
  }
  if(repo==='paper-design/shaders' && entry.includes('/src/shaders/') && entry.endsWith('.tsx')){
    return {...opt,name:camel(slug),type:'着色',why:'原 WebGL 2 着色器及官方 React 封装，需浏览器支持 WebGL 2。',legacy:'packages/shaders/src/shaders/'+slug+'.ts',
      extra:`import {defaultPreset} from 'original';const v=defaultPreset.params;const colors=v.colors ? {colors:[...v.colors.slice(0,-1),tone]}:{};`,
      jsx:'<View width="100%" height="100%" minPixelRatio={1} maxPixelCount={580000} speed={v.speed*speed} {...colors}/>'};
  }
  if(repo==='DavidHDev/react-bits' && /\.[jt]sx$/.test(entry)){
    const text=entry.includes('/TextAnimations/');
    const webgl=entry.includes('/Backgrounds/');
    return {...opt,type:webgl?'背景':source.includes('motion/react')?'微动':'基础',mode:interactive.has(slug)?'交互':'播放',
      jsx:bits[slug]??(webgl && /\bspeed\s*=\s*[\d.]+/.test(source)?'<View speed={speed}/>':'<View/>'),
      attr:text?'letter':'',why:webgl?'本地加载上游着色器，需浏览器图形加速。':'原组件与原 CSS 直接编译，使用示例参数。'};
  }
}
