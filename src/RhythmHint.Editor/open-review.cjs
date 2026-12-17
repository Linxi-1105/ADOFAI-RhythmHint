#!/usr/bin/env node
// 本地调用 Mod 的手序编辑器。只读 Mod 导出的 JSON，不执行 session.js，不启动服务。
'use strict';
const fs = require('node:fs');
const path = require('node:path');
const os = require('node:os');
const { createHash } = require('node:crypto');
const { pathToFileURL } = require('node:url');
const { spawn } = require('node:child_process');
const M = require('./model.js');
const T = require('./training.js');
const Q = require('./questions.js');
const S = require('./songs.js');

const HELP = [
  'node open-review.cjs --list',
  'node open-review.cjs --catalog',
  'node open-review.cjs --record ID --tiles 100-108 --ask "这份手序怎样接？"',
  'node open-review.cjs --file "已审核.json" --tiles 100-108 --ask "这里怎样接？"',
  'node open-review.cjs [--session ID | --song "曲名"] [--keys 4|6|8] [--mode off|mid|high]',
  '  --tiles 100-108 --ask "这里如何起手？" [--time 1:23.5-1:25 --ask "这里呢？"]',
  '  [--editor "Mods/RhythmHint/Editor"] [--url]',
  '省略曲名时使用游戏最近导出的一关。--tiles 也可以只给一个砖号。--url 只打印本机链接。',
].join('\n');

function fail(text) { throw new Error(text); }
function time(value) {
  if (!/^(?:\d+:)?\d+(?:\.\d+)?$/.test(value)) fail('时间格式应为秒或 分:秒');
  const parts = value.split(':').map(Number);
  if (parts.length === 1) return parts[0];
  if (parts[1] >= 60) fail('分:秒 中的秒数应小于 60');
  return parts[0] * 60 + parts[1];
}

function parse(args) {
  const opts = { items: [] };
  const flags = new Set();
  for (let i = 0; i < args.length; i++) {
    const arg = args[i];
    if (arg === '--help' || arg === '-h') return { help: true };
    if (['--list', '--catalog', '--url'].includes(arg)) { opts[arg.slice(2)] = true; continue; }
    const value = args[++i];
    if (!value || value.startsWith('--')) fail('缺少参数 ' + arg);
    if (arg === '--tiles' || arg === '--time') {
      const tiles = arg === '--tiles';
      const parts = value.split('-');
      if (parts.length === 1 && tiles) parts.push(parts[0]);
      if (parts.length !== 2 || (tiles && parts.some(s => !/^\d+$/.test(s)))) fail('请使用 --tiles 100-108 或 --time 1:23.5-1:25');
      opts.items.push(tiles ? { tiles: parts.map(Number) } : { seconds: parts.map(time) });
    } else if (arg === '--ask') {
      const item = opts.items.at(-1);
      if (!item || item.question !== undefined) fail('每个 --ask 前需要一个独立的范围');
      item.question = value;
    } else {
      if (flags.has(arg)) fail('重复参数 ' + arg);
      flags.add(arg);
      if (arg === '--editor') opts.editor = path.resolve(value);
      else if (arg === '--file') opts.file = path.resolve(value);
      else if (arg === '--session') opts.id = value;
      else if (arg === '--record') opts.record = value;
      else if (arg === '--song') opts.song = value.trim();
      else if (arg === '--keys') {
        if (!['4', '6', '8'].includes(value)) fail('键数只能是 4、6 或 8');
        opts.keys = Number(value);
      } else if (arg === '--mode') {
        opts.mode = new Map([['off', 'standard'], ['mid', 'accentRegular'], ['high', 'accentHigh']]).get(value);
        if (!opts.mode) fail('强弱拍档位请用 off、mid、high');
      } else fail('不认识参数 ' + arg);
    }
  }
  if (opts.id && opts.song !== undefined) fail('请只指定会话编号或曲名中的一种');
  if ((opts.catalog || opts.record) && (opts.file || opts.id || opts.song || opts.keys || opts.mode || opts.list ||
      (opts.catalog && (opts.record || opts.items.length)))) fail('--catalog 单独使用，--record 固定使用选定的曲库版本');
  if (opts.file && (opts.id || opts.song || opts.keys || opts.mode || opts.list)) fail('--file 直接查看该文件的手序，不能同时指定关卡、键数、档位或清单');
  if (opts.song === '') fail('请指定曲名或改用会话编号');
  if (!opts.list && !opts.catalog && !opts.items.length) fail(HELP);
  return opts;
}

// 会话和历史是 Mod 写的固定赋值语句。只解析赋值右边的 JSON。
function readData(file, name) {
  const text = fs.readFileSync(file, 'utf8').trim();
  const prefix = 'window.RHYTHMHINT_' + name + ' = ';
  if (!text.startsWith(prefix)) fail('无法识别 ' + path.basename(file));
  return JSON.parse(text.slice(prefix.length).replace(/;$/, ''));
}

function library(dir) {
  const session = path.join(dir, 'session.js'), index = path.join(dir, 'recent', 'index.js');
  const current = fs.existsSync(session) ? readData(session, 'SESSION') : null;
  const archive = path.join(dir, 'catalog', 'imports.js');
  const extra = fs.existsSync(archive) ? readData(archive, 'IMPORTS') : null;
  const recent = M.librarySessions(fs.existsSync(index) ? readData(index, 'RECENT') : null, extra);
  const rows = current ? [{ ...current.fingering, fileName: current.fileName, id: current.id },
    ...recent.filter(s => s.id !== current.id)] : recent;
  return { current, rows, extra, recent };
}

// 只读取 Mod 明确写入的曲库索引。浏览器内的草稿、手动导入的文件和训练语料库不对外枚举。
function records(dir) {
  const { current, recent, extra } = library(dir);
  const file = path.join(dir, 'catalog', 'index.js');
  const index = fs.existsSync(file) ? readData(file, 'LIBRARY') : null;
  return S.collect({ session: current, recent, catalogs: [index, extra] });
}

function recordLink(dir, opts) {
  const request = { v: 1, record: opts.record, items: opts.items };
  const hash = Q.encode(request);
  const row = records(dir).find(r => S.recordId(r) === opts.record);
  if (!row) fail('找不到这个曲库版本，可能已更新。请用 --catalog 重新查看。');
  let doc;
  if (row.item) {
    const s = readData(path.join(dir, 'catalog', 'archive', row.item.session), 'SESSION');
    if (s.id !== row.item.id || s.levelPath !== row.levelPath) fail('预览与曲库索引不符');
    doc = M.fromSession(s, row.keys);
  } else {
    const script = fs.readFileSync(path.join(dir, 'catalog', row.id + '.js'), 'utf8').trim();
    const prefix = 'window.RHYTHMHINT_CHARTS["' + row.id + '"] = ';
    if (!script.startsWith(prefix)) fail('无法识别曲库数据');
    const text = JSON.parse(script.slice(prefix.length).replace(/;$/, ''));
    doc = row.type === 'native' ? M.fromSession(JSON.parse(text), row.keys) : M.fromFileText(text, []);
  }
  if (doc.keys !== row.keys) fail('曲库键数已改变，请从游戏中重新打开');
  Q.resolve(doc, opts.items);
  return pathToFileURL(editorPage(dir).page).href + hash;
}

function title(s) {
  return [M.plain(s.artist || ''), M.plain(s.song || '')].filter(Boolean).join(' – ') || s.fileName || '—';
}

function editorPage(dir) {
  const page = path.join(dir, 'index.html');
  const html = fs.readFileSync(page, 'utf8');
  if (!html.includes('src="app-questions.js"')) fail('这里的编辑器还不支持提问链接，请先更新。');
  return { page, html };
}

function link(dir, opts, { current, rows }) {
  let id = opts.id || current?.id;
  if (opts.song) {
    const matches = rows.filter(s => [M.plain(s.song || ''), title(s), s.fileName]
      .some(value => value && value.toLowerCase() === opts.song.toLowerCase()));
    if (matches.length > 1) fail('有多份同名谱。请用 --session 指定 ' + matches.map(s => s.id).join(' 或 '));
    id = matches[0]?.id;
  }
  const entry = rows.find(s => s.id === id);
  if (!entry) fail('找不到关卡。请用 --list 确认编号，或在游戏里点「编辑本关手序」。');
  const request = { v: 1, session: id, keys: opts.keys, mode: opts.mode, items: opts.items };
  const hash = Q.encode(request);
  const data = current?.id === id ? current : readData(path.join(dir, entry.restored ? 'catalog/archive' : 'recent', entry.session), 'SESSION');
  Q.checkSession(request, data);
  const { page } = editorPage(dir);
  return pathToFileURL(page).href + hash;
}

// file:// 下网页不能读取任意路径。只有明确指定 --file 时，在临时目录放一份带纯数据的入口页。
// 页面和资源仍取自已安装的编辑器，导入沿用原来的 openFromText。链接里不放文件内容或原始路径。
function fileLink(dir, opts, temp = os.tmpdir()) {
  const file = opts.file, name = path.basename(file);
  if (!/\.json$/i.test(name) || fs.statSync(file).size > M.MAX_FILE_BYTES) fail('请选择 20 MB 以内的手序或训练稿 JSON。');
  const text = fs.readFileSync(file, 'utf8').replace(/^\uFEFF/, '');
  const raw = JSON.parse(text);
  const doc = raw?.format === T.FORMAT ? M.parseFingering(T.validate(raw).fingering) : M.parseFingering(raw);
  Q.resolve(doc, opts.items);
  const { page, html } = editorPage(dir);
  const base = new URL('.', pathToFileURL(page)).href;
  const id = createHash('sha256').update(JSON.stringify([base, html, name, text])).digest('hex');
  const hash = Q.encode({ v: 1, file: id, items: opts.items });
  const payload = JSON.stringify({ id, name, text }).replace(/</g, '\\u003c');
  const template = '<meta charset="utf-8">';
  if (!html.includes(template)) fail('编辑器页面格式不合适，请更新编辑器。');
  const content = html.replace(template, () => template + '\n<base href="' + base.replace(/&/g, '&amp;') + '">\n<script type="application/json" id="questionData">' + payload + '</script>');
  const target = path.join(temp, 'RhythmHint-review-' + id + '.html');
  try { fs.writeFileSync(target, content, { flag: 'wx', mode: 0o600 }); }
  catch (e) {
    if (e.code !== 'EEXIST' || fs.readFileSync(target, 'utf8') !== content) throw e;
  }
  return pathToFileURL(target).href + hash;
}

function launch(url) {
  // 直接传 URL 给浏览器，避免 Windows 文件关联去掉 # 后的定位信息。
  let program = process.platform === 'darwin' ? 'open' : 'xdg-open';
  if (process.platform === 'win32') {
    const roots = [process.env['ProgramFiles(x86)'], process.env.ProgramFiles, process.env.LOCALAPPDATA].filter(Boolean);
    const browsers = ['Microsoft/Edge/Application/msedge.exe', 'Google/Chrome/Application/chrome.exe', 'Mozilla Firefox/firefox.exe'];
    program = browsers.flatMap(exe => roots.map(root => path.join(root, exe))).find(f => fs.existsSync(f));
    if (!program) fail('没有找到桌面浏览器。用 --url 生成链接并在浏览器中打开。');
  }
  const child = spawn(program, [url], { detached: true, stdio: 'ignore', shell: false });
  child.once('error', e => { console.error(e.message); process.exitCode = 1; });
  child.unref();
}

function main(args) {
  const opts = parse(args);
  if (opts.help) { console.log(HELP); return; }
  const dir = opts.editor || __dirname;
  if (opts.catalog) {
    for (const row of records(dir)) {
      const locator = row.type === 'session' ? '--session ' + row.item.id : S.recordId(row) && '--record ' + S.recordId(row);
      if (locator) console.log([locator, row.keys + 'K', row.item?.offline ? 'preview' : row.type, row.title, row.fileName].join('\t'));
    }
    return;
  }
  if (opts.list) {
    const data = library(dir);
    if (!data.rows.length) fail('没有历史关卡。请先在游戏里点「编辑本关手序」。');
    for (const row of data.rows) console.log([row.id, (row.keys || 4) + 'K', title(row)].join('\t'));
    return;
  }
  const url = opts.record ? recordLink(dir, opts) : opts.file ? fileLink(dir, opts) : link(dir, opts, library(dir));
  if (opts.url) console.log(url);
  else launch(url);
}

if (require.main === module) {
  try { main(process.argv.slice(2)); }
  catch (e) {
    const reasons = { empty: '第 ' + (e.index + 1) + ' 段没有要按的音符', missing: '关卡编号不符', invalid: '请核对编号、范围和问题长度',
      version: '关卡不包含指定键数或档位', long: '请分批提问，链接过长' };
    console.error(e instanceof Q.QuestionError ? reasons[e.message] : e.message);
    process.exitCode = 1;
  }
}
module.exports = { library, parse, link, fileLink, records, recordLink };
