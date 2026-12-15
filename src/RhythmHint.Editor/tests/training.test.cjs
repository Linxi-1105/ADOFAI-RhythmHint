const { test } = require('node:test');
const assert = require('node:assert/strict');
const M = require('../model.js');
const T = require('../training.js');
const { session, allLanes } = require('./app-harness.cjs');

function auto() {
  const s = session();
  s.fromAuto = []; s.usedFile = '';
  s.references.accentRegular[0][2][0][0] = 1;
  s.references.accentHigh[0][2][0][0] = 0;
  s.references.accentHigh[1][2][0][0] = 1;
  return M.fromSession(s);
}

test('grade switches take the real game references as origins, including duplicate layouts and unsupported grades', () => {
  const doc = auto();
  assert.equal(T.detect(doc), 'standard');
  assert.deepEqual(T.modes(doc), ['standard', 'accentRegular', 'accentHigh']);
  const high = T.fork(doc, 'accentHigh'), mid = T.fork(doc, 'accentRegular');
  assert.equal(T.detect(high), 'accentHigh');
  assert.deepEqual(allLanes(high).slice(0, 2), [[0], [1]]);
  assert.deepEqual(allLanes(mid).slice(0, 2), [[1], [2]]);
  assert.equal(T.progress(high, T.review('accentHigh')).status, 'draft');
  high.notes[0].lanes[0][0] = 3;
  assert.equal(doc.notes[0].lanes[0][0], 2);
  assert.equal(doc.refs.accentHigh.get(1).lanes[0][0], 0);
  const diffs = T.differences(doc, T.MODES);
  assert.deepEqual(diffs.list, [0, 1]);
  assert.deepEqual({ ...diffs.counts }, { standard: 0, accentRegular: 1, accentHigh: 2 });
  const same = M.fromSession(session());
  assert.equal(T.detect(same), 'source');
  assert.equal(T.modes(same).length, 3);
  assert.deepEqual(T.differences(same, T.MODES).list, []);
  assert.deepEqual(T.modes(M.fromSession(session(), 6)), ['standard']);
  doc.refs.accentRegular.delete(1);
  doc.refs.accentHigh.get(1).lastTile = 2;
  assert.deepEqual(T.modes(doc), ['standard']);
  assert.throws(() => T.fork(doc, 'accentHigh'));
});

test('training samples and plain game files stay separate. A copy gets its own valid lane/hold baseline', () => {
  const d = auto();
  const seed = d.notes.map(n => n.lanes);
  const copy = T.fork(d, 'accentRegular', 'a/../b:*', seed);
  assert.ok(copy.fileName.includes('4K [regular]'));
  assert.doesNotMatch(copy.fileName, /[\\/:*?]/);
  assert.equal(T.progress(copy, T.review('accentRegular')).labels.length, 0);
  seed[0] = [[0, 9]];
  assert.throws(() => T.fork(d, 'accentHigh', '', seed));
  const review = T.review('accentRegular', { marked: [1], name: '2nd' });
  const x = T.capture(copy, review, d.refs, '1.0');
  assert.equal(x.strength, 'regular');
  assert.equal(x.name, '2nd');
  assert.equal(x.status, 'partial');
  assert.equal(x.fingering.format, M.FILE_FORMAT);
  assert.ok(!('strength' in x.fingering) && !('training' in x.fingering));
  assert.ok(!('saveFolder' in x) && !('audio' in x));
  assert.equal(T.validate(JSON.parse(JSON.stringify(x))).chartId, T.chartId(d));
  const mirror = auto();
  mirror.hits[0].angle = 45;
  assert.notEqual(T.chartId(mirror), T.chartId(d));
  assert.deepEqual(T.trainingRow(x).target.map(n => n[0]), [1]);
  assert.equal(T.trainingRow(x).metadata.version, '2nd');
  assert.equal(T.trainingRow(x).metadata.song, M.plain(copy.meta.song));
});

test('only edited and accepted tiles are supervised, full review labels the whole chart and opt-out never trains', () => {
  const d = auto(), r = T.review('standard', { marked: [3] });
  const history = new M.History(d);
  history.apply(new Map([[0, [[0, 0]]]]));
  const x = T.capture(d, r, d.refs);
  assert.deepEqual(x.editedTiles, [1]);
  assert.deepEqual(x.reviewedTiles, [1, 3]);
  assert.equal(T.trainingRow(x).target.length, 2);
  assert.equal(T.trainingRow(x).input.groups.length, d.notes.length);
  assert.equal(T.trainingRow(x).input.hits.length, d.hits.length);
  assert.ok(!('references' in T.trainingRow(x).input));
  r.full = true;
  assert.equal(T.trainingRow(T.capture(d, r, d.refs)).target.length, d.notes.length);
  r.exclude = true;
  assert.throws(() => T.trainingRow(T.capture(d, r, d.refs)));
  assert.throws(() => T.trainingRow(T.capture(d, T.review('source', { full: true }), d.refs)));
  history.undo();
  r.full = false; r.exclude = false;
  assert.deepEqual(T.progress(d, r).labels, [3]);
  assert.deepEqual(T.trainingRow(x).target.map(n => n[0]), [1, 3]);
});

test('reopening without a game session preserves geometry, exact holds and reviewed scope across a second round', () => {
  const d = auto();
  d.notes[0].orig = [[2, 0.123456789]];
  d.notes[0].lanes = [[0, 0.123456789]];
  d.hits[0].hold = 0.123456789;
  d.hits[0].time = 2.50049999;
  d.hits[0].angle = 179.99555;
  d.signature = M.signature(d.hits);
  d.path = [{ x: -1, y: 3, time: 2, tile: 1, hit: true, entry: null, exit: 0 }];
  d.otherFields = [['audio', { script: 'untrusted.js' }]];
  const x = T.validate(JSON.parse(JSON.stringify(T.capture(d, T.review('standard'), d.refs))));
  assert.ok(!('audio' in x.fingering));
  const back = T.attach(M.fromFileText(JSON.stringify(x.fingering)), x);
  assert.deepEqual(back.path, d.path);
  assert.equal(back.audio, null);
  const y = T.capture(back, T.review('standard'), back.refs);
  assert.equal(y.chartId, x.chartId);
  assert.deepEqual(y.reviewedTiles, [1]);
  assert.deepEqual(y.baseline, x.baseline);
  assert.deepEqual(y.fingering.hits, x.fingering.hits);
});

test('invalid labels, grades, duplicates, group boundaries, holds, lane numbers and forged complete flags are rejected', () => {
  const d = auto(), sample = T.capture(d, T.review('accentHigh', { marked: [1, 2] }), d.refs);
  for (const corrupt of [
    s => { s.keys = 6; }, s => { s.strength = 'na'; }, s => { s.reviewedTiles = [1, 1]; },
    s => { s.reviewedTiles = [1, 3]; }, s => { s.editedTiles = [2]; }, s => { s.fullReview = true; },
    s => { s.baseline[2][1]--; }, s => { s.references.standard[1][2][0][1] = 0.5; },
    s => { s.fingering.notes[0][2][0][0] = 4; }, s => { s.status = 'complete'; },
    s => { s.references.file = s.references.standard; }, s => { s.id = '../x'; },
    s => { s.path = [[0,0]]; }, s => { s.fingering.hits[0][1] -= 1; },
  ]) {
    const bad = structuredClone(sample);
    corrupt(bad);
    assert.throws(() => T.validate(bad), String(corrupt));
  }
});

test('recommendation groups per chart, hand, key count and strength, with one shared song split across levels', () => {
  const d = auto(), multi = M.fromSession(session(), 6);
  const version = (doc, mode, full, n) => T.capture(doc, T.review(mode, { marked: [1], full }), doc.refs, 'test', new Date(n));
  const a = version(d, 'standard', true, 1), b = version(d, 'standard', true, 2), c = version(d, 'standard', false, 3);
  const r = version(d, 'accentRegular', false, 4), h = version(d, 'accentHigh', false, 5);
  const six = version(multi, 'standard', true, 6), unknown = version(d, 'source', true, 7);
  const left = version(d, 'standard', false, 8);
  left.fingering.leftHanded = true;
  assert.equal(six.strength, 'na');
  assert.equal(h.splitGroup, six.splitGroup);
  assert.equal(h.chartId, b.chartId);
  assert.deepEqual(T.preferred([c, b, r, six, unknown, a, h, left]), new Set([b.id, r.id, h.id, six.id, left.id]));
  assert.equal(T.trainingRow(b, 0.5).weight, 0.5);
});
