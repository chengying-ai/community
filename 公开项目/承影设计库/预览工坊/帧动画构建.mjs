/**
 * 离线编排已审查的 HyperFrames 原生单合成。构建阶段仅解析固定内容，
 * 不在 Node 中加载上游代码。播放只在宿主的无同源、无网络 iframe 中发生。
 * 若提交变化，仅内容逐字不变的条目可重新构建；其他条目必须重新审查。
 */
import { createHash } from 'node:crypto'
import { existsSync, readFileSync, writeFileSync, mkdirSync, renameSync } from 'node:fs'
import { dirname, join } from 'node:path'
import { fileURLToPath } from 'node:url'

const home = dirname(fileURLToPath(import.meta.url))
const src = join(home, '..', '原始仓库', 'heygen-com__hyperframes')
const repo = 'heygen-com/hyperframes'
const pointer = join(src, '当前.json')
if (!existsSync(pointer)) {
  console.warn(repo, '尚未下载，跳过帧动画。')
  publish('帧动画清单.json', '[]\n')
  process.exit(0)
}
const current = JSON.parse(readFileSync(pointer, 'utf8'))
if (current.repo !== repo || !/^[0-9a-f]{40}$/.test(current.commit)) throw Error('上游提交无效')
const root = join(src, '版本', current.commit)

// 首次审查基线 28237ed7e82f60b412720f2ec8e76fe97b20c9ff。
// 下列 Git 对象 ID 绑定整个 HTML，包括样式、内联脚本、引入的运行库版本。
// 仅 DOM、GSAP、数学计算与本地 SVG。网格和遮罩只以固定数字及颜色生成 div。
const audited = {
  'yt-prism-title': ['棱镜标题', 'fd26b6193fbb3301cee311c57e1fec9822055e69'],
  'transitions-grid': ['网格转场', 'c6e9503120579c6ba3e8be9cb0333f2be1385e29'],
  'transitions-blur': ['模糊转场', 'ed50af942f013a2b3ae44190a599b36818bbf14f'],
  'transitions-scale': ['缩放转场', '797c6b7edf3cf33530e74cab6c569ff7fa5b5ab0'],
  'transitions-push': ['推移转场', 'bb96cb3fa8c6e0d03b21a2db94c0d9a78ff89c9f'],
  'transitions-cover': ['遮罩转场', '7a551e09573b38060bf9f40a0528dce37f784523'],
  'mk-line-graph': ['折线图', '6ff9487b3b9f755bda680e7fba3dd627e399de04'],
  'mk-progress-stat': ['数字进度', 'a1c0852a7ef0d85832867fe9911cb456f488babe'],
  'mk-background': ['柔光背景', '66eac9304fbe8dc4ff6e5d1595f403328efeedf0'],
  'lt-bold-block': ['字幕粗色块', 'c5a7a32b1f59920492337701956d3890a4c25658'],
  'lt-dark-card': ['字幕暗色卡片', '1b9d2e74af3709fff4134060f899188d2dd7c528'],
  'lt-clean-bar': ['字幕简洁横条', '143fe94dc38115cc7776e0b14dd85ca673494612'],
  'lt-mask-reveal': ['字幕遮罩揭示', '13ce8def3ed937342f8ea2a5255492c428eb8f8c'],
  'lt-stack-bars': ['字幕堆叠横条', 'c5ac05d4099db317e66ea0b49e76d7298f5700ea'],
  'lt-soft-pill': ['字幕圆角胶囊', '940a13f096c47c09fc13850eaf90fda8f784c6da'],
}

const gsap = readFileSync(join(home, 'node_modules/gsap/dist/gsap.min.js'))
if (createHash('sha256').update(gsap).digest('hex') !==
    'c174bfce53a729418d57a8ad8625e7247c793a22fef8e2851e3cfa3de9cd8280') {
  throw Error('GSAP 与已核查的 3.14.2 不符')
}

// 16:9 画布等比缩放，保持字幕相对于画面的真实位置。宿主传入的速度只改变时钟。
function playComposition() {
  const scene = document.querySelector('[data-composition-id]')
  const tl = window.__timelines[scene.dataset.compositionId]
  const duration = Number(scene.dataset.duration)
  const speed = Math.max(.25, Math.min(3, Number(window.__speed) || 1))
  if (!tl || !(duration > 0)) throw Error('缺少 HyperFrames 时间轴')
  function fit() {
    const k = Math.min(innerWidth / 1920, innerHeight / 1080)
    document.body.style.transform = 'translate(-50%, -50%) scale(' + k + ')'
  }
  fit()
  addEventListener('resize', fit)
  tl.pause(0)
  const start = performance.now()
  function tick(now) {
    tl.seek((Math.max(0, now - start) * speed * .001) % duration, false)
    requestAnimationFrame(tick)
  }
  requestAnimationFrame(tick)
}

function publish(relative, data) {
  const path = join(home, relative)
  if (existsSync(path) && readFileSync(path, 'utf8') === data) return
  mkdirSync(dirname(path), { recursive: true })
  writeFileSync(path + '.写入中', data, 'utf8')
  renameSync(path + '.写入中', path)
}

// 以下 57 份官方 demo 只在「组件 + 演示页」同时匹配审查时启用。
// 静态复核了脚本 AST 的调用、动态下标、赋值、循环条件与 GSAP 属性。
// 除时间轴、日期无关的数学计算、Intl.Segmenter、DOM 创建/样式/文本操作、
// 可选的局部 __hyperframes 变量读取外，不含网络、存储、导航或外域调用。
const demos = JSON.parse(readFileSync(join(home, '帧动画样例审查.json'), 'utf8'))
const targets = [
  ...Object.entries(audited).map(([key, [label, oid]]) => ({ key, label, oid })),
  ...Object.entries(demos).map(([key, [oid, demo]]) => ({ key, label: '官方示例', oid, demo })),
]

function approved(entry, oid) {
  const path = join(root, entry)
  const data = existsSync(path) ? readFileSync(path) : Buffer.alloc(0)
  const actual = createHash('sha1').update('blob ' + data.length + '\0').update(data).digest('hex')
  if (actual !== oid) {
    console.warn(entry, '缺失或有变化，停止编入预览，等待复核。')
    return null
  }
  return data.toString('utf8')
}

const records = []
for (const { key, label, oid, demo } of targets) {
  if (!/^[a-z0-9-]+$/.test(key)) throw Error('样例名称无效')
  const folder = 'registry/' + (demo ? 'components' : 'blocks') + '/' + key + '/'
  const entry = folder + key + '.html'
  const original = approved(entry, oid)
  if (!original) continue
  const source = demo ? approved(folder + 'demo.html', demo) : original
  if (!source) continue
  // 仅在整个文件精确匹配已审查白名单后拆出固定结构，不将本逻辑用作通用净化器。
  const styleTag = /<style\b[^>]*>([\s\S]*?)<\/style>/gi
  const scriptTag = /<script>([\s\S]*?)<\/script>/gi
  const styles = Array.from(source.matchAll(styleTag), m => m[1]).join('\n')
  const markup = source.match(/<body>([\s\S]*?)<\/body>/i)?.[1]
  if (!styles || !markup || !source.includes('gsap@3.14.2/dist/gsap.min.js')) throw Error(entry)
  const body = Array.from(markup.matchAll(scriptTag), m => m[1]).join('\n;\n')
  const html = markup.replace(scriptTag, '').replace(styleTag, '').replace(/<!--[\s\S]*?-->/g, '')
  if (!body.includes('window.__timelines') || !html.includes('data-composition-id=')) throw Error(entry)
  if (/<(?:script|iframe|object|link|img|video|audio|a|form|input)\b|\son\w+\s*=|(?:src|href)\s*=|url\(|@import/i.test(html + styles)) {
    throw Error('发现额外资源 ' + entry)
  }
  const bg = key === 'yt-prism-title' || key === 'lt-mask-reveal' ? '#151620' :
    key.startsWith('transitions-') ? '#000' : '#f1f3f7'
  const base = '帧动画成品/' + label + '-' + (demo || oid).substring(0, 8)
  const script = base + '.js', css = base + '.css'
  const host = 'html { width:100%; height:100%; overflow:hidden; background:' + bg + ' }\n' +
    'body { display:block; position:absolute; left:50%; top:50%; width:1920px; height:1080px; ' +
    'min-height:0; overflow:hidden; transform-origin:50% 50%; margin:0; padding:0 }\n' +
    'body [data-composition-id] { width:1920px; height:1080px }\n'
  publish(css, styles + '\n' + host)
  publish(script, gsap.toString('utf8') + '\n;(function(){\n' + body + '\n})();\n;(' + playComposition.toString() + ')();\n')
  records.push({
    repo, commit: current.commit, entry, preview: '播放', script, css, html: html.trim(),
    reason: (demo ? 'HyperFrames 同目录官方 demo.html 时间轴' : 'HyperFrames 原始时间轴') +
      ' · 本机 GSAP 3.14.2 · 16:9 静音循环，透明图层铺纯色底，缺少字体时用系统字体。',
  })
}
publish('帧动画清单.json', JSON.stringify(records, null, 2) + '\n')
console.log('HyperFrames 已按审核内容打包', records.length, '项，共核对', targets.length, '项')
