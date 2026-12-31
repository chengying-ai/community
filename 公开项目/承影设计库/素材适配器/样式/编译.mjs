/**
 * 仅从指定版本的 HTML 读取静态 class，禁止载入上游配置、插件与脚本。
 * 用本地锁定版本纯 JS 编译，保留成品，避免同版本反复扫描。
 */
import {readFileSync as read, writeFileSync as write, readdirSync, renameSync, existsSync} from 'node:fs';
import {createHash} from 'node:crypto';
import {join, resolve} from 'node:path';
import {compile} from 'tailwindcss';
import forms from '@tailwindcss/forms';
import typography from '@tailwindcss/typography';

const here = import.meta.dirname;
const engine = join(here, 'node_modules', 'tailwindcss');
const hash = data => createHash('sha256').update(data).digest('hex');
const version = hash(read(import.meta.filename, 'utf8') + read(join(here, 'package-lock.json'), 'utf8'));
const entries = [
  ['markmead/hyperui', '界面', 'public/examples'],
  ['uiverse-io/galaxy', '银河', '.'],
];
function* htmlFiles(folder) {
  for (const f of readdirSync(folder, {withFileTypes: true})) {
    const target = join(folder, f.name);
    if (f.isDirectory()) yield* htmlFiles(target);
    else if (f.isFile() && f.name.endsWith('.html')) yield target;
  }
}
function save(path, contents) {
  write(path + '.写入中', contents);
  renameSync(path + '.写入中', path);
}
for (const [repo, name, folder] of entries) {
  if (process.argv[2] && process.argv[2] !== repo) continue;
  const base = resolve(here, '../../原始仓库', repo.replace('/', '__'));
  const status = join(base, '当前.json');
  if (!existsSync(status)) continue;
  const {commit} = JSON.parse(read(status, 'utf8'));
  if (!/^[0-9a-f]{40}$/.test(commit)) throw new Error('当前版本不合法');
  const meta = join(here, name + '.json'), target = join(here, name + '.css');
  if (existsSync(meta) && existsSync(target)) {
    const old = JSON.parse(read(meta, 'utf8'));
    if (old.commit === commit && old.version === version && old.sha256 === hash(read(target))) {
      console.log(repo, '复用', commit);
      continue;
    }
  }
  const hyper = name === '界面';
  const candidates = new Set();
  let count = 0, rejected = 0;
  for (const file of htmlFiles(join(base, '版本', commit, folder))) {
    const html = read(file, 'utf8');
    if (!hyper && /<style\b/i.test(html)) continue;
    count++;
    for (const [, , classes] of html.matchAll(/\bclass\s*=\s*(["'])(.*?)\1/gs)) {
      for (const token of classes.trim().split(/\s+/)) {
        if (!token || token.length > 360 || /[{};\\]|url\(|image-set|expression\(|@import|javascript:|data:|https?:/i.test(token)) {
          rejected++;
          continue;
        }
        candidates.add(token);
      }
    }
  }
  if (!count || !candidates.size) throw new Error(repo + ' 未发现样式类');
  const source = read(join(engine, 'index.css'), 'utf8')
    + '\n@custom-variant dark (&:where(.dark, .dark *));\n'
    + (hyper ? '@plugin "@tailwindcss/forms";\n@plugin "@tailwindcss/typography";\n' : '');
  const compiler = await compile(source, {
    base: engine,
    async loadModule(name) {
      const module = ({'@tailwindcss/forms': forms, '@tailwindcss/typography': typography})[name];
      if (!module) throw new Error('未授权插件');
      return { module, base: engine, path: name };
    },
    async loadStylesheet() {throw new Error('拒绝外部样式');},
  });
  const css = compiler.build([...candidates].sort());
  if (/<\/style|@import|expression\(|image-set\(|url\(\s*['"]?(?!['"#]|data:image\/svg\+xml)/i.test(css)) {
    throw new Error(repo + ' 样式含外部资源');
  }
  const data = {repo, commit, version, sha256: hash(css), count, classes:candidates.size, rejected};
  save(target, css);
  save(meta, JSON.stringify(data, null, 2) + '\n');
  console.log(name, JSON.stringify(data));
}
