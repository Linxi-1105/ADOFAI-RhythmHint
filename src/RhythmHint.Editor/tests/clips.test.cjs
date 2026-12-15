const { test } = require('node:test');
const assert = require('node:assert/strict');
const M = require('../model.js');
const T = require('../training.js');
const { session } = require('./app-harness.cjs');

function setup(keys = 6) {
  const s = session(), v = s.variants[0];
  if (keys === 8) {
    v.fingering.keys = 8;
    for (const list of [v.fingering.notes, v.trainingBaseline]) {
      for (const [, , pairs] of list) for (const p of pairs) p[0]++;
    }
  }
  const doc = M.fromSession(s, keys), r = T.review('standard');
  const four = T.fourKeyReference(doc, s);
  const mark = (ids, mode = 'standard', add = true) => T.editClips(doc, r, new Set(ids), mode, four, add);
  const snap = () => T.validate(JSON.parse(JSON.stringify(T.capture(doc, r, doc.refs))));
  return { s, doc, four, r, mark, snap };
}

test('6K and 8K clips translate only the center fingers, preserve chord and hold data and keep original time and geometry', () => {
  for (const keys of [6, 8]) {
    const { doc, s, r, mark, snap } = setup(keys);
    const initial = M.toFileText(doc, new Date(0));
    mark([11, 1, 2]); mark([2, 3, 11]);
    const x = snap(), row = T.trainingRow(x, 1, 'off');
    assert.equal(x.status, 'draft');
    assert.deepEqual(x.reviewedTiles, []);
    assert.throws(() => T.trainingRow(x));
    assert.equal(row.parent, x.id);
    assert.equal(row.keys, 4);
    assert.equal(row.status, 'partial');
    assert.equal(row.strength, 'off');
    assert.equal(row.metadata.sourceKeys, keys);
    assert.equal(row.metadata.groupScope, 'clips');
    assert.deepEqual(row.metadata.ranges, [[2, 5], [13, 13]]);
    assert.deepEqual(row.target, [1, 2, 3, 11].map(i => s.fingering.notes[i]));
    assert.deepEqual(row.input.groups, [[2, 2, 1], [3, 4, 2], [5, 5, 1], [13, 13, 1]]);
    assert.deepEqual(row.input.hits, x.fingering.hits);
    assert.deepEqual(row.input.path, x.path);
    assert.deepEqual(row.input.tempo, x.tempo);
    assert.deepEqual(row.input.beats, x.beats);
    assert.equal(row.chartId, x.chartId);
    assert.equal(row.splitGroup, x.splitGroup);
    assert.equal('fingering' in row || 'references' in row || 'audio' in row.input, false);
    assert.equal(M.toFileText(doc, new Date(0)), initial);
    r.full = true;
    const full = snap();
    assert.equal(T.trainingRow(full).target.length, doc.notes.length);
    assert.deepEqual(T.trainingRow(full, 1, 'off').target, row.target);
    assert.equal(T.trainingRow(full).keys, keys);
    assert.equal(T.trainingRow(full).strength, 'na');
    assert.equal(T.trainingRow(full).id, full.id);
    assert.notEqual(row.id, x.id);
    assert.throws(() => T.trainingRow(full, 1, 'regular'));
  }
});

test('adding an incompatible selection fails atomically for outer fingers, split chords and mismatched holds', () => {
  const { doc, r, four, mark } = setup();
  mark([4]);
  const before = JSON.stringify(r.clips4K);
  doc.notes[2].lanes[1][0] = 5;
  assert.deepEqual(mark([0, 1, 2, 3]), { error: 'outer', tile: 3 });
  assert.equal(JSON.stringify(r.clips4K), before);
  doc.notes[2].lanes[1][0] = 4;
  four.groups.get(3).lastTile = 3;
  assert.equal(T.inspectClip(doc, doc.notes[2], four, 'standard').error, undefined, 'ignore custom 4K grouping');
  four.refs.standard.get(3).lastTile = 3;
  assert.deepEqual(mark([0, 2]), { error: 'group', tile: 3 });
  assert.equal(JSON.stringify(r.clips4K), before);
  four.refs.standard.get(13).lanes[0][1] = 0;
  assert.deepEqual(mark([0, 11]), { error: 'group', tile: 13 });
  four.refs.standard.get(1).lastTile = 2;
  assert.deepEqual(mark([0]), { error: 'group', tile: 1 });
  assert.equal(JSON.stringify(r.clips4K), before);
  assert.equal(T.centralLanes(8, [[1, 0]]), null);
  assert.equal(T.centralLanes(8, [[6, 0]]), null);
  assert.equal(T.centralLanes(4, [[0, 0]]), null);
});

test('clip grade masks are independent and no unselected labels or unrelated wide chord sizes leak into a 4K example', () => {
  const { doc, r, mark, snap } = setup();
  doc.notes[0].lanes = doc.notes[0].orig = [[0,0],[1,0],[2,0],[3,0],[4,0],[5,0]];
  r.marked.add(1);
  mark([1, 2, 3]); mark([11], 'accentHigh'); mark([2], 'standard', false);
  const x = snap();
  assert.deepEqual(T.trainingRow(x).target.map(n => n[0]), [1]);
  assert.deepEqual(T.trainingRow(x, 1, 'off').target.map(n => n[0]), [2, 5]);
  assert.deepEqual(T.trainingRow(x, 1, 'off').metadata.ranges, [[2, 2], [5, 5]]);
  const hi = T.trainingRow(x, 0.5, 'high');
  assert.equal(hi.weight, 0.5);
  assert.deepEqual(hi.target.map(n => n[0]), [13]);
  assert.deepEqual(hi.input.groups, [[13, 13, 1]]);
  assert.notEqual(hi.id, T.trainingRow(x, 1, 'off').id);
  r.exclude = true;
  assert.throws(() => T.trainingRow(snap(), 1, 'off'));
  assert.throws(() => T.trainingRow(snap(), 1, 'high'));
  assert.throws(() => T.trainingRow(snap()));
  mark([11], 'accentHigh', false);
  assert.equal(snap().clips4K.high, undefined);
});

test('old snapshots stay valid while invented lanes, group boundaries, times, grades and duplicate marks are rejected', () => {
  const { mark, snap } = setup(8);
  assert.equal(snap().clips4K, undefined);
  mark([0, 2, 11]);
  const x = snap();
  for (const corrupt of [
    s => s.clips4K.off[0][2][0][0] = 1,
    s => s.clips4K.off[0][2][0][0] = 4,
    s => s.clips4K.off[1][1] = 3,
    s => s.clips4K.off[2][2][0][1] = 0.25,
    s => s.clips4K.off.push(s.clips4K.off[2]),
    s => s.clips4K.off.reverse(),
    s => s.clips4K.off.length = 0,
    s => s.clips4K.na = s.clips4K.off,
    s => s.fingering.notes[0][2][0][0] = 7,
    s => s.clips4K = [],
  ]) {
    const bad = structuredClone(x);
    corrupt(bad);
    assert.throws(() => T.validate(bad), String(corrupt));
  }
  const four = M.fromSession(session());
  const wrong = T.capture(four, T.review('standard'), four.refs);
  assert.throws(() => T.validate({ ...wrong, clips4K: x.clips4K }));
});

test('reference matching checks exact chart geometry and handedness, standalone labels are still explicit', () => {
  const { s, doc, r, snap } = setup();
  assert.ok(T.fourKeyReference(doc, s));
  s.fingering.leftHanded = true;
  assert.equal(T.fourKeyReference(doc, s), null);
  s.fingering.leftHanded = false;
  s.fingering.hits[0][3] = 90;
  assert.equal(T.fourKeyReference(doc, s), null);
  assert.equal(T.fourKeyReference(doc, null), null);
  doc.meta.leftHanded = true;
  T.editClips(doc, r, new Set([11]), 'accentRegular', null, true);
  const row = T.trainingRow(snap(), 1, 'regular');
  assert.equal(row.leftHanded, true);
  assert.deepEqual(row.target[0], [13, 13, [[2, 0.75]]]);
});
