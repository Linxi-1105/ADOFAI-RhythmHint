// 音频排程的时间单位是秒。这里的媒体和声卡时钟可各自指定，便于复现固定的输出延迟。
const { test } = require('node:test');
const assert = require('node:assert/strict');
require('../audio.js');
const near = (actual, expected) => assert.ok(Math.abs(actual - expected) < 0.002, actual + ' vs ' + expected);

function setup() {
  const el = { addEventListener() {}, pause() {}, currentTime: 0, readyState: 4, seekable: { length: 1, start: () => 0, end: () => 30 } };
  const p = new globalThis.EditorPlayer(el);
  p.ctx = {
    currentTime: 4.05, state: 'running',
    getOutputTimestamp: () => ({ contextTime: 4, performanceTime: performance.now() }),
  };
  p.hasAudio = true;
  p.playing = true;
  const starts = [];
  p.click = (strong, delay) => starts.push(delay);
  return { p, starts };
}
function schedule(p, visual, times, end) {
  const notes = times.map(time => ({ time, lanes: [[0, 0]] }));
  p.scheduleClicks(visual, notes, t => notes.filter(n => n.time < t).length, end);
}

test('a triple sounds once on its first tile, while an adjacent roll keeps every strike', () => {
  const { p } = setup();
  const doc = require('../model.js').fromFileText(JSON.stringify({
    format: 'rhythmhint-fingering', schemaVersion: 1, keys: 8,
    hits: [[1, 1.070, 0, 180], [2, 1.084, 0, 30], [3, 1.098, 0, 30],
      [4, 1.115, 0, 90], [5, 1.137, 0, 45], [6, 1.159, 0, 45]],
    notes: [[1, 3, [[4, 0], [5, 0], [6, 0]]], [4, 4, [[1, 0]]], [5, 5, [[2, 0]]], [6, 6, [[3, 0]]]],
  }));
  const clicks = [];
  p.click = (strong, delay) => clicks.push([strong, delay]);
  for (const time of [1, 1.01])
    p.scheduleClicks(time, doc.notes, t => doc.notes.filter(n => n.time < t).length);
  assert.deepEqual(clicks.map(c => c[0]), [true, false, false, false]);
  [0.020, 0.065, 0.087, 0.109].forEach((t, i) => near(clicks[i][1], t));
});

test('visual calibration moves the picture, and the click reaches the output on the musical beat', () => {
  const { p, starts } = setup();
  p.baseOffset = -1.5;
  p.calibration = 0.09;
  p.userOffsetMs = 30;
  near(p.offset, -1.38);
  // At 2x the picture is at 10.000, music at 10.090, and 50 ms of sound is queued.
  p.rate = 2;
  schedule(p, 10, [10.25]);
  assert.equal(starts.length, 1);
  near(starts[0], 0.030);
});

test('short seeks re-arm cancelled notes, small media clock fluctuations do not repeat them', () => {
  const { p, starts } = setup();
  schedule(p, 1, [1.09]);
  schedule(p, 0.996, [1.09]);
  assert.equal(starts.length, 1);
  p.seek(1.012);
  schedule(p, 1.012, [1.09]);
  assert.equal(starts.length, 1); // 等新位置开始播放
  p.el.currentTime = 1.014;
  p.time();
  schedule(p, 1.012, [1.09]);
  assert.equal(starts.length, 2);
});

test('lookahead excludes the loop end and advances in real seconds at slow rates', () => {
  const { p, starts } = setup();
  p.rate = 0.5;
  schedule(p, 1, [1.04, 1.06, 1.12], 1.06);
  assert.equal(starts.length, 1);
  near(starts[0], 0.03);
});

test('a seek or buffering stall freezes the picture at the media position', () => {
  const { p } = setup();
  p.el.currentTime = 3;
  p.lastAudio = 3;
  p.lastAudioAt = performance.now() - 220;
  p.el.seeking = true;
  near(p.time(), 3);
});

test('level pitch and practice speed multiply without changing the file position of a tile', () => {
  const { p, starts } = setup();
  p.baseOffset = -.4;
  for (const pitch of [.75, 1.25]) {
    p.setRate(.5, pitch);
    near(p.el.playbackRate, pitch * .5);
    p.seek(10);
    near(p.el.currentTime, 9.6);
    p.el.currentTime += .01;
    near(p.time(), 10.01);
    starts.length = 0;
    schedule(p, 10.01, [10.01 + pitch * .5 * .10]);
    near(starts[0], .05);
  }
});

// ---------- 2026-11-19 用户录屏：暂停、滚动之后音画不同步 ----------
// 浏览器在 OGG、VBR MP3 里跳播放位置不准（Edge 实测：播放中连续跳转后 OGG 差 0.08–0.9 秒，VBR MP3 差 0.5–2.3 秒；WAV 准）。
// 修法：暂停后原地继续不再跳转；有 Mod 另存的歌曲数据时整首解码，用 Web Audio 从采样里直接跳。

test('pausing and resuming in place does not move the music', () => {
  const { p } = setup();
  let sets = 0, position = 12.3;
  Object.defineProperty(p.el, 'currentTime', { get: () => position, set: v => { sets++; position = v; }, configurable: true });
  p.el.play = () => Promise.resolve();
  p.el.pause = () => { p.el.paused = true; };
  p.el.paused = false;
  p.lastAudio = 12.3;
  p.lastAudioAt = performance.now() - 30; // 媒体时钟 30 毫秒没更新，画面按经过的时间往前推
  p.pause();
  p.seek(p.time()); // 界面：暂停时记下 player.time()，再按播放时先 seek 到它
  p.play();
  assert.equal(sets, 0);
});

/** 已经解码好的整首歌：假的 AudioContext 记下每个声源从哪开始放。输出延迟 20 毫秒。decoded 为 false 时还没解码好，先按自己的时钟走。 */
function decodedSetup({ decoded = true } = {}) {
  const el = { addEventListener() {}, pause() {}, play: () => Promise.resolve(), load() {}, removeAttribute() {}, currentTime: 0, readyState: 4,
    seekable: { length: 1, start: () => 0, end: () => 30 } };
  const p = new globalThis.EditorPlayer(el);
  const sources = [];
  const ctx = {
    currentTime: 10, state: 'running', destination: {},
    getOutputTimestamp() { return { contextTime: this.currentTime - 0.02, performanceTime: performance.now() }; },
    createBufferSource() {
      const s = { playbackRate: { value: 1 }, connect: n => n, disconnect() {}, start(when, offset) { this.when = when; this.offset = offset; }, stop() { this.stopped = true; } };
      sources.push(s);
      return s;
    },
    createGain: () => ({ gain: { value: 1 }, connect: n => n }),
    resume() {},
  };
  p.ctx = ctx;
  if (decoded) p.useBuffer({ duration: 120 });
  p.baseOffset = -1; // 音乐里的位置 = 谱面时间 − 1
  return { p, ctx, sources };
}
const live = sources => sources.filter(s => !s.stopped);

test('decoded music starts exactly where the picture is, and the picture follows what is heard', () => {
  const { p, ctx, sources } = decodedSetup();
  p.seek(5);
  p.play();
  const s = live(sources)[0];
  near(s.offset, 4);
  near(p.time(), 5); // 声音还没出来：画面停在起点
  ctx.currentTime = s.when + 1.02; // 开始放 1 秒后（加上 20 毫秒输出延迟）
  near(p.time(), 6);
});

test('decoded music: wheel seeks while playing land exactly on the last position', () => {
  const { p, ctx, sources } = decodedSetup();
  p.seek(20);
  p.play();
  for (let k = 9; k >= 0; k--) { ctx.currentTime += 0.03; p.seek(40 + k * 0.08); }
  assert.equal(live(sources).length, 1);
  const s = live(sources)[0];
  near(s.offset, 39);
  ctx.currentTime = s.when + 0.52;
  near(p.time(), 40.5);
});

test('decoded music: pause and resume continue from the same sample', () => {
  const { p, ctx, sources } = decodedSetup();
  p.seek(5);
  p.play();
  ctx.currentTime = live(sources)[0].when + 2.02;
  p.pause();
  near(p.time(), 7);
  assert.equal(live(sources).length, 0);
  p.seek(p.time());
  p.play();
  near(live(sources)[0].offset, 6);
});

test('decoded music: a speed change keeps the position and changes the pitch', () => {
  const { p, ctx, sources } = decodedSetup();
  p.seek(5);
  p.play();
  ctx.currentTime = live(sources)[0].when + 1.02;
  p.setRate(0.5, 1);
  const s = live(sources)[0];
  near(s.offset, 5);
  near(s.playbackRate.value, 0.5);
  ctx.currentTime = s.when + 1.02;
  near(p.time(), 6.5);
});

test('decoded music: before the song begins the picture runs and the music is scheduled to start on time', () => {
  const { p, ctx, sources } = decodedSetup();
  p.seek(-1); // 音乐位置 −2：两秒后才开始
  p.play();
  const s = live(sources)[0];
  near(s.offset, 0);
  near(s.when, 10 + 0.02 + 2); // 排在两秒后从头放
  ctx.currentTime = s.when - 1 + 0.02; // 再过一秒（加上输出延迟）才放到音乐开头
  near(p.time(), 0);
});

test('decoded music: the song end stops playback', () => {
  const { p, sources } = decodedSetup();
  p.seek(100);
  p.play();
  near(p.end, 121);
  live(sources)[0].onended();
  assert.equal(p.playing, false);
});

// ---------- 开始放之后的头几下打拍声（评审在模拟环境里复现，真浏览器未测） ----------
// 整首解码：新声源要过「起播提前量 + 输出延迟」才出声，旧版在这段时间取打拍声的对齐基准，头几下早 40–60 毫秒，约 1 秒才收敛。
// <audio>：从音乐开头之前开始播时，旧版按画面时钟排好了音乐开头之后的打拍声，play() 的启动延迟全算成了提前。

const notesEvery = (from, to, step) => Array.from({ length: Math.round((to - from) / step) + 1 }, (_, i) => ({ time: from + i * step, lanes: [[0, 0]] }));

/** 像界面那样一帧帧往前走（每帧 1/64 秒），每帧先取画面时间再排打拍声；返回每一下排在 AudioContext 时间轴上的哪一刻。 */
function runFrames(p, advance, notes, frames) {
  const at = [];
  p.click = (strong, delay) => at.push(p.ctx.currentTime + Math.max(0, delay));
  for (let f = 0; f < frames; f++) {
    p.scheduleClicks(p.time(), notes, t => notes.filter(n => n.time < t).length);
    advance(1 / 64);
  }
  return at;
}

test('decoded music: the first clicks after play, a seek, a speed change or the takeover sound with the music', () => {
  const notes = notesEvery(0.05, 60, 0.1);
  // 打拍声和音乐走同一条输出：排在声源放到那个位置的同一刻，就同时听到
  const onBeat = ({ p, ctx, sources }, from) => {
    const clicks = runFrames(p, dt => { ctx.currentTime += dt; }, notes, 96);
    const s = live(sources)[0], due = notes.filter(n => n.time >= from).slice(0, 8);
    assert.ok(clicks.length >= due.length, clicks.length + ' clicks');
    due.forEach((n, i) => near(clicks[i], s.when + (n.time - 1 - s.offset) / s.playbackRate.value));
  };
  const music = decodedSetup();
  music.p.seek(5);
  music.p.play();
  onBeat(music, 5);
  music.p.seek(20); // 播放中跳转；循环绕回起点也是这样
  onBeat(music, 20);
  const t = music.p.time();
  music.p.setRate(0.5, 1);
  onBeat(music, t);

  const late = decodedSetup({ decoded: false });
  late.p.seek(5);
  late.p.play(); // 解码还没好：先按自己的时钟走
  const t2 = late.p.time();
  late.p.useBuffer({ duration: 120 });
  onBeat(late, t2);
});

/** 假的 performance.now()：跟着测试里的时钟走，测完换回来。 */
function withFakeClock(fn) {
  const saved = Object.getOwnPropertyDescriptor(globalThis, 'performance');
  const clock = { now: 20 };
  Object.defineProperty(globalThis, 'performance', { value: { now: () => clock.now * 1000 }, configurable: true, writable: true });
  try { fn(clock); } finally { Object.defineProperty(globalThis, 'performance', saved); }
}

/** <audio>：play() 之后 delay 秒才真正开始走；currentTime 是此刻听到的位置。 */
function slowStartAudio(clock, delay) {
  return {
    addEventListener() {}, paused: true, seeking: false, readyState: 4, playbackRate: 1, src: 'song.wav',
    seekable: { length: 1, start: () => 0, end: () => 300 },
    from: 0, startedAt: null,
    get currentTime() { return this.startedAt === null ? this.from : this.from + Math.max(0, clock.now - this.startedAt) * this.playbackRate; },
    set currentTime(v) { this.from = v; },
    play() { this.paused = false; this.startedAt = clock.now + delay; return Promise.resolve(); },
    pause() { this.from = this.currentTime; this.paused = true; this.startedAt = null; },
  };
}

test('<audio> started before the song: clicks after the music begins wait until it really plays', () => {
  withFakeClock(clock => {
    const L = 0.04, D = 0.1; // 输出延迟 40 毫秒，play() 之后 100 毫秒才出声
    const p = new globalThis.EditorPlayer(slowStartAudio(clock, D));
    p.ctx = { get currentTime() { return clock.now; }, state: 'running',
      getOutputTimestamp: () => ({ contextTime: clock.now - L, performanceTime: clock.now * 1000 }) };
    p.hasAudio = true;
    p.baseOffset = -1; // 画面走到 1 秒时音乐开头
    p.seek(0);
    p.play(); // 画面在 20 秒时从 0 起走，21 秒时调 play()，21.1 秒才出声
    const times = [0.5, 0.98, 1.1, 1.2, 1.3, 1.4];
    const clicks = runFrames(p, dt => { clock.now += dt; }, times.map(time => ({ time, lanes: [[0, 0]] })), 128);
    assert.equal(clicks.length, times.length);
    // 音乐开头之前跟着画面，之后跟着真正放出来的音乐
    times.forEach((n, i) => near(clicks[i] + L, n < 1 ? 20 + n : 21 + D + (n - 1)));
  });
});

test('the song script written by the Mod decodes to the same bytes', () => {
  const fs = require('node:fs'), path = require('node:path'), vm = require('node:vm');
  const sandbox = { window: {} };
  vm.runInNewContext(fs.readFileSync(path.join(__dirname, 'fixtures', 'audio-script.js'), 'utf8'), sandbox);
  const bytes = globalThis.EditorPlayer.bytesFromBase64(sandbox.window.RHYTHMHINT_AUDIO['recent/sample.ogg']);
  assert.deepEqual(Array.from(bytes), Array.from({ length: 256 }, (_, i) => i));
});

// ---------- 2026-11-19 评审 D：循环、暂停、解码和波形 ----------

test('a loop shorter than LOOP_MIN never wraps: start == end used to jump back every frame and never sound', () => {
  const { p, ctx, sources } = decodedSetup();
  p.seek(10);
  p.play();
  let t = 0;
  for (let f = 0; f < 60; f++) { ctx.currentTime += 1 / 60; t = p.wrapLoop(p.time(), 10, 10); }
  assert.equal(sources.length, 1); // 声源只在开始播放时建了一次
  assert.ok(t > 10.9, String(t));
});

test('a loop wraps once each time the picture passes its end', () => {
  const { p, ctx, sources } = decodedSetup();
  p.seek(5);
  p.play();
  let wraps = 0;
  for (let f = 0; f < 150; f++) { // 2.5 秒放 1 秒长的循环
    ctx.currentTime += 1 / 60;
    const before = sources.length;
    const t = p.wrapLoop(p.time(), 5, 6);
    if (sources.length > before) { wraps++; assert.equal(t, 5); }
  }
  assert.equal(wraps, 2);
});

test('the loop end passed to the clicks is a picture time: with visual calibration the clicks run on to the matching beat', () => {
  const { p, starts } = setup();
  p.calibration = 0.09;
  // 画面 9.95 = 音乐 10.04；循环终点画面 10.00 = 音乐 10.09：10.05、10.08 两拍在绕回之前就听到了，10.12 不排
  schedule(p, 9.95, [10.05, 10.08, 10.12], 10);
  assert.equal(starts.length, 2);
});

test('pausing right after the song begins, before the next frame, keeps the <audio> silent', () => {
  withFakeClock(clock => {
    const el = slowStartAudio(clock, 0.1);
    let plays = 0;
    const play = el.play;
    el.play = function () { plays++; return play.call(this); };
    const p = new globalThis.EditorPlayer(el);
    p.hasAudio = true;
    p.baseOffset = -1; // 画面走到 1 秒时音乐开头
    p.seek(0);
    p.play();
    clock.now += 1.01; // 刚越过音乐开头，下一帧还没来得及取画面时间
    p.pause();
    assert.equal(plays, 0);
    assert.equal(el.paused, true);
    near(p.time(), 1.01);
  });
});

test('decoding hands the whole byte buffer over without another copy', () => {
  const seen = [];
  globalThis.OfflineAudioContext = class { decodeAudioData(data) { seen.push(data); return Promise.resolve({}); } };
  try {
    const bytes = globalThis.EditorPlayer.bytesFromBase64(Buffer.from([1, 2, 3, 4, 5]).toString('base64'));
    globalThis.EditorPlayer.decode(bytes, 48000);
    assert.equal(seen[0], bytes.buffer);
    globalThis.EditorPlayer.decode(new Uint8Array([9, 8, 7, 6, 5, 4]).subarray(1, 5)); // 只占缓冲的一段：只取这一段
    assert.deepEqual(Array.from(new Uint8Array(seen[1])), [8, 7, 6, 5]);
  } finally {
    delete globalThis.OfflineAudioContext;
  }
});

test('long song scripts decode in pieces to the same bytes', () => {
  const raw = Buffer.alloc(2.5 * 1024 * 1024 + 2);
  for (let i = 0; i < raw.length; i++) raw[i] = (i * 7919) >> 3 & 255;
  for (const n of [raw.length, 1, 2, 3]) {
    const bytes = globalThis.EditorPlayer.bytesFromBase64(raw.subarray(0, n).toString('base64'));
    assert.equal(bytes.length, n);
    assert.ok(Buffer.from(bytes.buffer, bytes.byteOffset, bytes.length).equals(raw.subarray(0, n)), String(n));
  }
  // 浏览器自带的换法（node 里没有，借 Buffer 装一个）
  Uint8Array.fromBase64 = s => new Uint8Array(Buffer.from(s, 'base64'));
  try {
    assert.deepEqual(Array.from(globalThis.EditorPlayer.bytesFromBase64(Buffer.from([7, 8, 9]).toString('base64'))), [7, 8, 9]);
  } finally {
    delete Uint8Array.fromBase64;
  }
});

/** 原来的整首算法（每个采样开方再取最大）：分段算出来要和它一样。 */
function wholePeaks(buffer, perSecond) {
  const frames = Math.max(1, Math.floor(buffer.sampleRate / perSecond));
  const out = new Uint8Array(Math.ceil(buffer.length / frames));
  for (let c = 0; c < buffer.numberOfChannels; c++) {
    const data = buffer.getChannelData(c);
    for (let i = 0; i < data.length; i++) {
      const k = (i / frames) | 0, v = Math.round(Math.sqrt(Math.min(1, Math.abs(data[i]))) * 255);
      if (v > out[k]) out[k] = v;
    }
  }
  return out;
}

test('the waveform is built in slices: a step stops at its deadline and the finished part is already right', () => {
  const sampleRate = 4400, length = sampleRate * 40 + 123;
  const channels = [new Float32Array(length), new Float32Array(length)];
  for (let i = 0; i < length; i++) {
    channels[0][i] = Math.sin(i / 7) * ((i >> 9) % 5) / 4;
    channels[1][i] = i % 997 === 0 ? -1.5 : Math.cos(i / 3) * 0.1;
  }
  const buffer = { sampleRate, length, numberOfChannels: 2, getChannelData: c => channels[c] };
  const expected = wholePeaks(buffer, 100);
  const wave = globalThis.EditorPlayer.waveform(buffer, 100);
  assert.equal(wave.perSecond, 100);
  assert.equal(wave.peaks.length, expected.length);
  assert.equal(wave.step(-Infinity), false); // 期限已过：只算一段就交还
  assert.ok(wave.done > 0 && wave.done < expected.length, String(wave.done));
  assert.deepEqual(Array.from(wave.peaks.subarray(0, wave.done)), Array.from(expected.subarray(0, wave.done)));
  assert.ok(wave.peaks.subarray(wave.done).every(v => v === 0)); // 没算到的先画成没有声音
  while (!wave.step(-Infinity));
  assert.deepEqual(Array.from(wave.peaks), Array.from(expected));
});

// ---------- 2026-11-19 第二轮评审：第一次播放时画面跳到 −offset ----------

test('right after a seek or a start, the picture stays on the target while <audio> is not ready, even if currentTime reads 0', () => {
  // 画面跳到 −(关卡 offset − 一拍) = 音乐文件第 0 秒：只有 <audio> 后备给得出。跳转刚发出、元素还没准备好时 currentTime 读成 0，
  // 原来照读，而且把读回的 0 记成跳转目标
  const el = { addEventListener() {}, paused: true, seeking: false, readyState: 4, playbackRate: 1, seekable: { length: 1, start: () => 0, end: () => 300 } };
  let stored = 0;
  Object.defineProperty(el, 'currentTime', { get: () => (el.seeking ? 0 : stored), set: v => { stored = v; el.seeking = true; el.readyState = 1; } });
  el.play = () => { el.paused = false; return Promise.resolve(); };
  el.pause = () => { el.paused = true; };
  const p = new globalThis.EditorPlayer(el);
  p.hasAudio = true;
  p.baseOffset = 6.9;
  p.seek(1.3);
  p.play();
  near(p.time(), 1.3); // 跳转中：停在目标上
  el.seeking = false; // 跳好了，但还没缓冲够
  near(p.time(), 1.3);
  el.readyState = 4; // 开始走
  stored += 0.2;
  near(p.time(), 1.5);
  p.pause();
  near(p.time(), 1.5);
});
