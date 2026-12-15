// 两种谱包独立读回。只用 Node 自带的 ZIP 字段读取、CRC 和编辑器现有的测试替身。
const { test } = require('node:test');
const assert = require('node:assert/strict');
const { crc32 } = require('node:zlib');
const M = require('../model.js');
const E = require('../chart-export.js');
const { session, boot, editSingle, fakeFile } = require('./app-harness.cjs');

const ogg = Buffer.from('OggS\0RhythmHint test audio');
const mc = (doc, options) => JSON.parse(E.chart(doc, 'mcz', 'ogg', options).text);
const osu = (doc, options) => E.chart(doc, 'osz', 'ogg', options).text;
const beats = ([w, n, d]) => w + n / d;
const readObjects = text => text.split('[HitObjects]\r\n')[1].trim().split('\r\n').map(line => line.split(','));

// 从谱包的分数拍独立还原音频时间，覆盖跨多个变速点的长按。
function msAt(chart, pos) {
  const t = beats(pos);
  let ms = -chart.note.find(n => n.type === 1).offset;
  chart.time.forEach((p, i) => {
    const end = chart.time[i + 1] ? beats(chart.time[i + 1].beat) : t;
    ms += Math.max(0, Math.min(t, end) - beats(p.beat)) * 60000 / p.bpm;
  });
  return ms;
}

function sample() {
  const s = session();
  s.beats = [[0, 1], [0.5, 0], [1, 0], [1.25, 0], [1.5, 1], [2.25, 0], [3, 0]];
  s.tempo = [[0, 13738.72], [0.2, 456]];
  s.fingering.hits = [[1, 0.125, 2, 180], [2, 0.145, 0, 90], [3, 1.125, 0, 180], [4, 2.875, 0, 180]];
  s.fingering.notes = [[1, 2, [[0, 2], [2, 0]]], [3, 3, [[3, 0]]], [4, 4, [[1, 0]]]];
  return M.fromSession(s);
}

test('Malody preserves the chord onset, changing musical BPM, holds, current lanes and negative audio times', () => {
  const doc = sample();
  doc.notes[1].lanes = [[1, 0]];
  const before = JSON.stringify(doc);
  const c = mc(doc, { shift: -201.25 });
  assert.equal(c.meta.mode, 0);
  assert.equal(c.meta.mode_ext.column, 4);
  assert.deepEqual(c.time.map(p => p.bpm), [120, 240, 80]);
  assert.deepEqual(c.note.slice(0, -1).map(n => n.column), [0, 2, 1, 1]);
  assert.deepEqual(c.note[0].beat, c.note[1].beat);
  assert.equal(c.note.at(-1).sound, 'audio.ogg');
  assert.equal(c.note.at(-1).type, 1);
  assert.ok(c.note[0].beat[0] >= 0);
  const actual = [...c.note.slice(0, -1).map(n => msAt(c, n.beat)), msAt(c, c.note[0].endbeat)];
  const target = [125, 125, 1125, 2875, 2125].map(t => t - 201.25);
  actual.forEach((t, i) => assert.ok(Math.abs(t - target[i]) < 0.7));
  assert.equal(JSON.stringify(doc), before);
});

test('osu!mania uses absolute milliseconds, column centres and correct hit object types', () => {
  const text = osu(sample(), { shift: -201.25 });
  assert.match(text, /^osu file format v14\r\n/);
  assert.match(text, /Mode: 3\r\n/);
  assert.match(text, /CircleSize:4\r\n/);
  assert.match(text, /AudioLeadIn: 1076\r\n/);
  assert.match(text, /798.75,250,4,1,0,100,1,0\r\n/);
  assert.deepEqual(readObjects(text).map(a => a.join(',')), [
    '64,192,-76,128,0,1924:0:0:0:0:', '320,192,-76,1,0,0:0:0:0:',
    '448,192,924,1,0,0:0:0:0:', '192,192,2674,1,0,0:0:0:0:',
  ]);
});

test('4K, 6K and 8K match the active layout without a second mirror, even for a left-handed file', () => {
  for (const keys of [4, 6, 8]) {
    const d = sample();
    d.keys = keys;
    d.meta.leftHanded = true;
    d.notes[0].lanes = [[0, 0], [keys - 1, 0]];
    const m = mc(d), o = osu(d);
    assert.equal(m.meta.mode_ext.column, keys);
    assert.equal(m.note[1].column, keys - 1);
    assert.ok(o.includes('CircleSize:' + keys + '\r\n'));
    assert.deepEqual(readObjects(o).slice(0, 2).map(n => Math.floor(Number(n[0]) * keys / 512)), [0, keys - 1]);
  }
});

test('an offline file can set grid BPM; rounding a long sequence of tempo changes does not move the final note', () => {
  const doc = sample();
  doc.beats = [];
  doc.tempo = [];
  assert.equal(mc(doc, { bpm: 210 }).time[0].bpm, 210);
  assert.match(osu(doc), /,500,4,1,0,100,1,0/);
  for (let i = 0; i < 2000; i++) doc.tempo.push({ time: 0.327153 * i, bpm: 145 + i % 3 });
  doc.notes.at(-1).time = 658.1365;
  const c = mc(doc, { shift: 8676.667 });
  assert.ok(Math.abs(msAt(c, c.note.at(-2).beat) - (658136.5 + 8676.667)) < 0.65);
});

test('names cannot create more .osu sections or package paths; incomplete rich text prefers the full filename', () => {
  const d = sample();
  d.meta.song = '<b>Sample</b></c';
  assert.equal(E.defaults(d).title, 'Sample Song');
  const opts = { title: '<color=#123>星</color>\r\n[HitObjects]\u2028//', artist: '../\\A', creator: 'Z\nX' };
  const c = E.chart(d, 'osz', 'mp3', opts);
  assert.ok(!/[\\/]/.test(c.name + c.fileName));
  assert.match(c.text, /Title:星 \[HitObjects\] \/\//);
  assert.equal(c.text.split('\r\n[HitObjects]\r\n').length, 2);
  assert.match(c.text, /Creator:Z X/);
  assert.deepEqual(mc(d, opts).meta.song, { title: '星 [HitObjects] //', artist: '../\\A', id: 0 });
});

test('invalid audio, invalid timing and overlapping long notes are reported instead of dropping notes', () => {
  const d = sample();
  assert.throws(() => E.pack(d, 'mcz', Buffer.from('not audio')), /export.audioRequired/);
  assert.throws(() => osu(d, { shift: NaN }), /export.timing/);
  assert.throws(() => mc(d, { bpm: 0 }), /export.timing/);
  d.notes[1].lanes = [[0, 0]];
  for (const writer of [mc, osu]) assert.throws(() => writer(d), e => e.message === 'export.overlap' && e.args.join() === '3,1');
});

test('FLAC and M4A fallback produces interleaved PCM with the decoded duration and no clipping wraparound', () => {
  assert.equal(E.needsWav(Buffer.from('fLaC1234')), true);
  assert.equal(E.needsWav(Buffer.from('\0\0\0 ftypM4A ')), true);
  assert.equal(E.needsWav(ogg), false);
  const channels = [[-1.1, 0, 1.2], [0.5, -0.25, 0]];
  const wav = Buffer.from(E.wave({ sampleRate: 48000, numberOfChannels: 2, length: 3, getChannelData: c => channels[c] }));
  assert.equal(wav.toString('ascii', 0, 4), 'RIFF');
  assert.equal(wav.toString('ascii', 8, 16), 'WAVEfmt ');
  assert.equal(wav.readUInt32LE(4), wav.length - 8);
  assert.equal(wav.readUInt32LE(28), 192000);
  assert.equal(wav.readUInt32LE(40), 12);
  assert.deepEqual(Array.from({ length: 6 }, (_, i) => wav.readInt16LE(44 + i * 2)), [-32768, 16384, 0, -8192, 32767, 0]);
});

test('microsecond precision in the game session still yields the original integer BPM and one clean segment', () => {
  const d = sample();
  d.beats = Array.from({ length: 400 }, (_, i) => ({ time: +(i * 60 / 184).toFixed(6), measure: i % 4 === 0 }));
  const c = mc(d);
  assert.equal(c.time.length, 1);
  assert.equal(c.time[0].bpm, 184);
});

// 从中央目录经偏移定位每个本地文件头，核对文件名、内容长度与 CRC。
async function unpack(blob) {
  const b = Buffer.from(await blob.arrayBuffer());
  const end = b.length - 22;
  assert.equal(b.readUInt32LE(end), 0x06054b50);
  assert.equal(b.readUInt16LE(end + 10), 2);
  const files = new Map();
  let p = b.readUInt32LE(end + 16);
  assert.equal(p + b.readUInt32LE(end + 12), end);
  while (p < end) {
    assert.equal(b.readUInt32LE(p), 0x02014b50);
    const nameLen = b.readUInt16LE(p + 28), size = b.readUInt32LE(p + 24);
    const name = b.toString('utf8', p + 46, p + 46 + nameLen);
    const h = b.readUInt32LE(p + 42);
    assert.equal(b.readUInt32LE(h), 0x04034b50);
    assert.equal(b.readUInt16LE(h + 8), 0);
    assert.equal(b.readUInt32LE(h + 18), size);
    const at = h + 30 + nameLen;
    assert.equal(b.toString('utf8', h + 30, at), name);
    const bytes = b.subarray(at, at + size);
    if (crc32) assert.equal(crc32(bytes), b.readUInt32LE(p + 16));
    assert.equal(b.readUInt32LE(h + 14), b.readUInt32LE(p + 16));
    files.set(name, bytes);
    p += 46 + nameLen;
  }
  assert.equal(files.size, 2);
  return files;
}

test('both downloads are real ZIPs; BGM bytes and filename agree with the chart', async () => {
  for (const [ext, bytes] of [['ogg', ogg], ['mp3', Buffer.from('ID3abcdef')], ['wav', Buffer.from('RIFF1234WAVEabcd')]]) {
    for (const format of ['mcz', 'osz']) {
      const { fileName, blob } = E.pack(sample(), format, bytes);
      assert.ok(fileName.endsWith('[4K].' + format));
      const files = await unpack(blob);
      assert.deepEqual(files.get('audio.' + ext), bytes);
      const chart = [...files.keys()].find(n => n.endsWith(format === 'mcz' ? '.mc' : '.osu'));
      const text = files.get(chart).toString();
      if (format === 'mcz') assert.equal(JSON.parse(text).note.at(-1).sound, 'audio.' + ext);
      else assert.ok(text.includes('AudioFilename: audio.' + ext + '\r\n'));
    }
  }
});

function editor(args) {
  const h = boot(args), dialog = h.el('exportDialog');
  h.frames(2);
  h.ctx.TextEncoder = TextEncoder;
  dialog.showModal = () => { dialog.open = true; };
  dialog.close = () => { dialog.open = false; dialog.dispatch('close'); };
  for (const id of ['exportBpm', 'exportShift']) {
    const input = h.el(id);
    Object.defineProperty(input, 'valueAsNumber', { get: () => input.value ? Number(input.value) : NaN });
  }
  h.downloads = [];
  h.ctx.EditorApp.download = (blob, name) => h.downloads.push({ blob, name });
  return h;
}

test('the dialog includes unsaved edits and song offset, excludes calibration and speed, and keeps the undo stack', async () => {
  const s = session();
  s.audio = { file: 'recent/song.ogg', script: 'recent/song.ogg.js', offset: -0.25, calibration: 0.08, pitch: 1.25 };
  const h = editor({ session: s, audioScripts: { [s.audio.script]: { file: s.audio.file, text: ogg.toString('base64') } } });
  const { doc, history } = h.t.state;
  editSingle(h, doc.notes[0]);
  const step = history.current;
  h.el('offset').dispatch('input', { target: { value: '10' } });
  h.el('exportBtn').click();
  assert.equal(h.el('exportShift').value, '-240');
  h.el('exportSong').value = 'One-time title';
  h.el('exportOsz').click();
  h.el('exportMcz').click(); // 打包期间连点只收第一下
  await h.until(() => h.downloads.length > 0);
  assert.equal(h.downloads.length, 1);
  const files = await unpack(h.downloads[0].blob);
  assert.deepEqual(files.get('audio.ogg'), ogg);
  const text = files.get([...files.keys()].find(n => n.endsWith('.osu'))).toString();
  assert.match(text, /Title:One-time title/);
  assert.match(text, /448,192,2260,1,0,/);
  assert.equal(doc.meta.song, 'Sample Song');
  assert.equal(history.current, step);
  assert.ok(history.dirty && history.canUndo);
});

test('an offline hand chart asks for music, and a cancelled read cannot export the next song', async () => {
  const empty = editor({});
  assert.ok(empty.el('exportBtn').disabled);
  const h = editor({ session: session() });
  h.el('exportBtn').click();
  assert.ok(h.el('exportMcz').disabled && h.el('exportOsz').disabled);
  let finish;
  const slow = { name: 'slow.mp3', arrayBuffer: () => new Promise(resolve => { finish = resolve; }) };
  h.el('exportAudio').dispatch('change', { target: { files: [slow] } });
  h.el('exportMcz').click();
  h.ctx.EditorApp.openSession(session());
  assert.equal(h.el('exportDialog').open, false);
  const song = fakeFile('chosen.mp3', 'ID3-chosen-by-user', 'audio/mpeg');
  h.el('audioInput').dispatch('change', { target: { files: [song] } });
  h.el('exportBtn').click();
  assert.equal(h.el('exportSource').textContent, song.name);
  finish(ogg);
  h.el('exportMcz').click();
  await h.until(() => h.downloads.length > 0);
  assert.equal(h.downloads.length, 1);
  const files = await unpack(h.downloads[0].blob);
  assert.equal(files.get('audio.mp3').toString(), 'ID3-chosen-by-user');
});

test('a missing game audio script allows retrying with a file without changing the open chart', async () => {
  const s = session();
  s.audio = { file: 'recent/lost.ogg', script: 'recent/lost.ogg.js', offset: 1 };
  const h = editor({ session: s });
  h.el('exportBtn').click();
  h.el('exportMcz').click();
  await h.until(() => h.el('exportStatus').classList.contains('error'));
  assert.equal(h.downloads.length, 0);
  h.el('exportAudio').dispatch('change', { target: { files: [fakeFile('fixed.ogg', ogg.toString())] } });
  h.el('exportMcz').click();
  await h.until(() => h.downloads.length === 1);
  assert.deepEqual((await unpack(h.downloads[0].blob)).get('audio.ogg'), ogg);
  assert.equal(h.t.state.doc.audio.file, s.audio.file);
});
