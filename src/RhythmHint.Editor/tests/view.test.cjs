// 谱面画布每帧画了什么：画布打桩只计数，不真的画。
const { test } = require('node:test');
const assert = require('node:assert/strict');

globalThis.window = globalThis;
globalThis.FingeringModel = require('../model.js');
globalThis.devicePixelRatio = 1;

/** 假的 2D 画布：每种调用记个数。 */
function fakeContext(counts) {
  return new Proxy({}, {
    get(target, key) {
      if (key in target) return target[key];
      if (key === 'createLinearGradient' || key === 'createRadialGradient') return () => ({ addColorStop() {} });
      if (key === 'createPattern') return () => ({ pattern: true });
      if (key === 'measureText') return () => ({ width: 40 });
      return () => { counts[key] = (counts[key] || 0) + 1; };
    },
    set(target, key, value) { target[key] = value; return true; },
  });
}
function fakeCanvas(w, h, counts) {
  const g = fakeContext(counts);
  return { getContext: () => g, getBoundingClientRect: () => ({ width: w, height: h, left: 0, top: 0 }), width: 0, height: 0 };
}
// 背景点阵的小图块画在离屏画布上
globalThis.document = { createElement: () => fakeCanvas(22, 22, {}) };
require('../view.js');

/** 长谱：perSec 个音符每秒，两种参考排法都和当前手序不一样。 */
function makeDoc(count, perSec) {
  const notes = [], regular = new Map(), alternate = new Map();
  for (let i = 0; i < count; i++) {
    const lanes = [[i % 4, 0]];
    notes.push({ id: i, time: i / perSec, tile: i + 1, lastTile: i + 1, lanes, orig: lanes.map(l => l.slice()), auto: false });
    regular.set(i + 1, { lastTile: i + 1, lanes: [[(i + 1) % 4, 0]] });
    alternate.set(i + 1, { lastTile: i + 1, lanes: [[(i + 2) % 4, 0]] });
  }
  const beats = [];
  for (let t = 0, k = 0; t < count / perSec; t += 0.3, k++) beats.push({ time: t, measure: k % 4 === 0 });
  return { keys: 4, keyLabels: ['D', 'F', 'J', 'K'], notes, refs: { accentRegular: regular, alternate }, beats, tempo: [{ time: 0, bpm: 200 }] };
}

function stateAt(doc, time) {
  return {
    doc, time, pxPerSec: 240, show: { beats: true, wave: false, gaps: true, ghost: true, accentRegular: true, alternate: true },
    leftInset: 0, rightInset: 312, refScale: 0.5, round: false, preview: null, selection: new Set(), hover: null, anims: new Map(), now: 0,
    playing: true, loop: { a: null, b: null, on: false }, flash: [], press: [], labels: doc.keyLabels, t: k => k, waveform: null, audioOffset: 0, box: null,
  };
}

test('reference columns skip notes that went past the judge line long ago', () => {
  const doc = makeDoc(6000, 30);
  // 参考排法里有一个长按：头在画面下面，尾巴还在画面里，要照常画
  doc.refs.accentRegular.set(3001, { lastTile: 3001, lanes: [[0, 6]] });
  const view = new globalThis.ChartView(fakeCanvas(1920, 1000, {}));
  view.resize();
  view.setDoc(doc);
  const state = stateAt(doc, 103);
  let hidden = 0, holds = 0;
  view.gameNote = function (x, lw, s, y, color) {
    if (y > this.geom.bottom + 30) hidden++; // 判定线下面、被裁掉看不见
    return globalThis.ChartView.prototype.gameNote.call(this, x, lw, s, y, color);
  };
  view.gameHold = function (...args) { holds++; return globalThis.ChartView.prototype.gameHold.apply(this, args); };
  view.draw(state);
  assert.equal(hidden, 1); // 只有那个长按的头
  assert.equal(holds, 1);
});

test('the background dots are one pattern fill, not thousands of tiny squares', () => {
  const counts = {};
  const view = new globalThis.ChartView(fakeCanvas(1920, 1000, counts));
  view.resize();
  view.drawDots(stateAt(makeDoc(10, 10), 12.345));
  assert.ok((counts.fillRect || 0) <= 1, String(counts.fillRect));
});

test('right-side reference pages expose every enabled file and keep the current lanes in place', () => {
  const doc = makeDoc(12, 10), state = stateAt(doc, 0);
  for (const id of ['steady', 'grouped', 'reviewed', 'workbench', 'file:A.json', 'file:B.json']) {
    doc.refs[id] = doc.refs.alternate;
    state.show[id] = true;
  }
  const view = new globalThis.ChartView(fakeCanvas(940, 800, {}));
  view.resize();
  view.setDoc(doc);
  const first = view.layout(state), seen = new Set();
  assert.ok(first.refPage.count < first.refPage.total);
  for (let start = 0; start < first.refPage.total; start += first.refPage.count) {
    state.refStart = start;
    const page = view.layout(state);
    assert.deepEqual(page.main, first.main);
    for (const col of page.references) { // 参考列都在当前手序右边
      assert.ok(col.x >= page.main.x + page.main.w);
      seen.add(col.id);
    }
  }
  assert.deepEqual(seen, new Set(Object.keys(doc.refs)));
  state.show['file:B.json'] = false;
  assert.ok(view.layout(state).references.every(col => col.id !== 'file:B.json'));
});

test('reference chords use the midpoint of their own tiles in every key layout', () => {
  const doc = makeDoc(3, 5);
  doc.hits = doc.notes.map(n => ({ tile: n.tile, time: n.time }));
  doc.refs.groupedWide = new Map([[1, { lastTile: 2, lanes: [[3, 0], [4, 0]] }]]);
  const view = new globalThis.ChartView(fakeCanvas(1280, 800, {}));
  for (const keys of [6, 8]) {
    doc.keys = keys;
    view.setDoc(doc);
    assert.equal(view.referenceTracks.get('groupedWide').rows[0].time, (doc.hits[0].time + doc.hits[1].time) / 2);
  }
});

test('a reference can show a separate tap on a tile grouped into a chord in the current order', () => {
  const doc = makeDoc(3, 5);
  doc.hits = doc.notes.map(n => ({ tile: n.tile, time: n.time }));
  doc.notes.splice(1, 1);
  doc.notes[0].lastTile = 2;
  doc.notes[0].lanes = [[0, 0], [1, 0]];
  const view = new globalThis.ChartView(fakeCanvas(1280, 800, {}));
  view.resize();
  view.setDoc(doc);
  const state = stateAt(doc, 0), geo = view.layout(state), draws = [];
  view.gameNote = (_x, _w, _s, y) => draws.push(y);
  view.drawReference(geo.references.find(c => c.id === 'alternate'), 'alternate', state, 0, 1);
  assert.deepEqual(draws, doc.hits.map(h => view.yAt(h.time, state)));
});

test('switching key counts eases the lane width instead of jumping', () => {
  // 2026-12-13 用户：编辑器切换 4K、6K、8K 加过渡动画
  const four = makeDoc(40, 10), six = { ...makeDoc(40, 10), keys: 6, keyLabels: ['S', 'D', 'F', 'J', 'K', 'L'] };
  const view = new globalThis.ChartView(fakeCanvas(1600, 900, {}));
  view.resize();
  view.setDoc(four);
  const state = stateAt(four, 0);
  const before = view.layout(state).main.w;
  view.setDoc(six);
  state.doc = six;
  state.now = 1000;
  assert.ok(Math.abs(view.layout(state).main.w - before) < 1e-6, 'the first frame keeps the old width');
  state.now = 1160;
  const middle = view.layout(state);
  state.now = 1400;
  const after = view.layout(state);
  assert.ok(middle.main.w > before && middle.main.w < after.main.w, `${before} < ${middle.main.w} < ${after.main.w}`);
  assert.equal(after.lane, Math.floor(after.lane), 'it settles on the normal whole-pixel lane width');
  assert.equal(view.keySwitch, null);
});
