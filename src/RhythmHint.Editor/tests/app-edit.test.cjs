const { test } = require('node:test');
const assert = require('node:assert/strict');
const { boot, session, otherLevel, lanesOf, allLanes, hasToast, flush } = require('./app-harness.cjs');

function editor(s = session(), prefs = {}) {
  const h = boot({ session: s, prefs: { wayBackTold: true, ...prefs } });
  h.frames(2);
  h.pick = (...ids) => {
    h.t.state.selection = new Set(ids);
    h.ctx.EditorApp.renderInspector();
  };
  h.action = name => h.el('inspector').querySelector('[data-insp="' + name + '"]');
  h.ctrl = key => h.key(key, { ctrlKey: true });
  return h;
}

test('two notes always measure first-tile onsets in time order, even with a chord, skips and hidden lines', () => {
  const s = session();
  s.fingering.hits[3][1] = 3.05; // the second tile of the chord is delayed
  const h = editor(s, { language: 'zh-Hans', beats: false, gaps: false, beatGrid: '16', speed: 0.5 });
  const insp = h.el('inspector');
  h.pick(2, 0);
  assert.match(insp.textContent, /#1 → #3/);
  assert.equal(insp.querySelector('[data-gap]').textContent, '500 ms');
  assert.equal(insp.querySelector('[data-beats]').textContent, '1 拍 · 1/4');
  assert.equal(insp.querySelector('[data-spacing]'), null);
  h.pick(5, 2);
  assert.equal(insp.querySelector('[data-gap]').textContent, '750 ms');
  assert.equal(insp.querySelector('[data-beats]').textContent, '1.5 拍 · 3/8');
  h.pick(6, 5);
  assert.equal(insp.querySelector('[data-beats]').textContent, '0.25 拍 · 1/16');
  h.pick(6);
  assert.equal(insp.querySelector('[data-beats]'), null);
  assert.match(insp.textContent, /前 125 ms/);
  assert.equal(h.t.state.history.dirty, false);
});

test('pair measurement follows the active tempo source and preview BPM immediately, with no change to the document', () => {
  const s = session();
  s.beats = [[1, 0], [1, 0]]; // unusable lines
  s.tempo = [[1, 32352]]; // extreme tile BPM
  const h = editor(s), { doc } = h.t.state;
  const beats = () => h.el('inspector').querySelector('[data-beats]').textContent;
  h.pick(1, 0);
  assert.equal(h.el('inspector').querySelector('[data-gap]').textContent, '250 ms');
  h.action('bpm').click();
  assert.equal(h.ctx.EditorApp.openPanel, 'view');
  assert.equal(h.document.activeElement, h.el('vBpm'));
  const setBpm = value => { h.el('vBpm').value = value; h.el('vBpm').dispatch('input'); };
  setBpm('120');
  assert.equal(beats(), '0.5 beats · 1/8');
  setBpm('240');
  assert.equal(beats(), '1 beat · 1/4');
  setBpm('');
  assert.ok(h.action('bpm'));
  assert.equal(doc.tempo[0].bpm, 32352);
  assert.equal(h.t.state.history.dirty, false);
});

test('multi-select spacing is opt-in, persisted and compares selected starts, not unselected notes or chord centers', () => {
  const s = session();
  s.fingering.hits[3][1] = 3.05;
  const h = editor(s, { language: 'zh-Hans' }), insp = h.el('inspector'), toggle = h.el('vEvenSpacing');
  h.pick(3, 0, 2); // starts 2.5, 3.0, 3.5
  assert.equal(toggle.checked, false);
  assert.equal(insp.querySelector('[data-spacing]'), null);
  toggle.checked = true;
  toggle.dispatch('change');
  assert.equal(insp.querySelector('[data-spacing]').textContent, '匀速');
  assert.equal(insp.querySelector('[data-gap]').textContent, '500 ms');
  const reload = boot({ session: s, storage: h.storage });
  assert.equal(reload.el('vEvenSpacing').checked, true);
  h.pick(0, 1, 2, 3);
  assert.equal(insp.querySelector('[data-spacing]').textContent, '不匀速');
  assert.equal(insp.querySelector('[data-gap]').textContent, '250 – 500 ms');
  h.pick(2, 3);
  assert.equal(insp.querySelector('[data-spacing]'), null);
  assert.equal(insp.querySelector('[data-beats]').textContent, '1 拍 · 1/4');
  h.pick(6, 5, 4);
  assert.equal(insp.querySelector('[data-spacing]').textContent, '匀速');
  toggle.checked = false;
  toggle.dispatch('change');
  assert.equal(insp.querySelector('[data-spacing]'), null);
  assert.equal(insp.querySelector('[data-gap]'), null);
  assert.equal(h.t.state.history.dirty, false);
});

test('showing timing information does not clear the pending fingers during a multi-chord edit', () => {
  const s = session();
  s.beats = []; s.tempo = [];
  for (const id of [0, 1, 2]) s.fingering.notes[id][2] = [[0, 0], [1, 0]];
  const h = editor(s), { doc, history } = h.t.state;
  const lane = key => h.el('inspector').querySelector('[data-lane="' + key + '"]').click();
  h.pick(0, 1, 2);
  lane(3);
  h.el('vEvenSpacing').checked = true;
  h.el('vEvenSpacing').dispatch('change');
  assert.match(h.el('inspector').querySelector('[data-pick-hint]').textContent, /1\/2/);
  lane(2);
  assert.deepEqual(allLanes(doc).slice(0, 3), [[2, 3], [2, 3], [2, 3]]);
  h.pick(0, 1);
  lane(0);
  h.el('vBpm').value = '120';
  h.el('vBpm').dispatch('input');
  lane(1);
  assert.deepEqual(allLanes(doc).slice(0, 3), [[0, 1], [0, 1], [2, 3]]);
  assert.equal(history.undoStack.length, 2);
});

test('copy snapshots the current fingering in time order, including when source and destination overlap', () => {
  const h = editor(), { doc, history } = h.t.state;
  h.pick(5, 3, 4);
  assert.ok(h.ctrl('c').prevented);
  assert.equal(history.dirty, false);
  h.pick(3);
  h.key('d'); // edit the source after copying
  const before = allLanes(doc);
  h.pick(4);
  assert.ok(h.ctrl('v').prevented);
  assert.deepEqual(allLanes(doc).slice(3, 8), [[0], [2], [1], [2], [2]]);
  assert.deepEqual([...h.t.state.selection], [4, 5, 6]);
  assert.equal(history.undoStack.length, 2);
  const after = allLanes(doc);
  h.ctrl('v'); // no-op
  assert.equal(history.undoStack.length, 2);
  assert.ok(hasToast(h, 'toast.samePattern'));
  h.ctrl('z');
  assert.deepEqual(allLanes(doc), before);
  h.ctrl('y');
  assert.deepEqual(allLanes(doc), after);
  flush(h);
  const reload = boot({ session: session(), storage: h.storage });
  assert.deepEqual(allLanes(reload.t.state.doc), after);
});

test('inspector paste only edits the explicit selection and keeps target times, grouping and hold lengths', () => {
  const s = session();
  s.fingering.notes[2][2] = [[0, 0], [1, 0.25]];
  s.fingering.notes[10][2] = [[2, 0.8], [3, 0]];
  const h = editor(s), { doc, history } = h.t.state;
  const timing = () => Array.from(doc.notes, n => [n.tile, n.lastTile, n.time, n.start, Array.from(n.lanes, p => p[1]).sort()]);
  const original = timing();
  h.pick(2, 4);
  assert.ok(h.action('paste').disabled);
  h.action('copy').click();
  h.pick(11, 10);
  h.action('paste').click();
  assert.equal(history.undoStack.length, 1);
  assert.equal(JSON.stringify(doc.notes[10].lanes), '[[0,0],[1,0.8]]');
  assert.equal(JSON.stringify(doc.notes[11].lanes), '[[1,0.75]]');
  assert.deepEqual(timing(), original);
  h.pick(5, 6);
  h.ctrl('c');
  h.pick(13, 9);
  h.ctrl('v');
  assert.deepEqual(allLanes(doc).slice(9, 14), [[2], [0, 1], [1], [1], [1]]);
  assert.deepEqual(timing(), original);
});

test('paste rejects a mismatched chord or length atomically, including past the end of the song', () => {
  const h = editor(), { doc, history } = h.t.state, original = allLanes(doc);
  h.ctrl('c');
  assert.ok(hasToast(h, 'toast.selectNotes'));
  h.pick(0, 1, 2);
  h.ctrl('v');
  assert.ok(hasToast(h, 'toast.copyFirst'));
  h.ctrl('c');
  h.pick(4);
  h.ctrl('v');
  assert.ok(hasToast(h, 'toast.pasteChord', doc.notes[6].tile, 1, 2));
  assert.deepEqual([...h.t.state.selection], [4]);
  h.pick(13);
  h.ctrl('v');
  assert.ok(hasToast(h, 'toast.pasteLength', 3, 2));
  h.pick(3, 4, 5, 6);
  h.ctrl('v');
  assert.ok(hasToast(h, 'toast.pasteLength', 3, 4));
  assert.deepEqual(allLanes(doc), original);
  assert.equal(history.canUndo, false);
});

test('native text shortcuts stay native and opening another song clears the fingering clipboard', () => {
  const h = editor();
  h.pick(4);
  h.ctrl('c');
  h.pick(5);
  for (const key of ['c', 'v']) assert.equal(h.key(key, { ctrlKey: true, target: h.el('fAuthor') }).prevented, false);
  assert.equal(h.t.state.history.dirty, false);
  h.ctx.EditorApp.openSession(otherLevel('second', 1));
  h.pick(5);
  h.ctrl('v');
  assert.ok(hasToast(h, 'toast.copyFirst'));
  assert.ok(h.action('paste').disabled);
  assert.equal(h.t.state.history.dirty, false);
});

test('4K to 6K pastes onto the same tiles across gaps with holds intact, as one undo step', () => {
  const s = session(), six = s.variants[0].fingering;
  s.fingering.notes[2][2] = [[0, 0.7], [1, 0]];
  s.fingering.notes[8][2] = [[0, 0], [1, 0], [3, 0]];
  six.notes[2][2] = [[4, 0], [5, 0.2]];
  six.notes[4][2] = [[0, 0]]; // deselected outer lane must survive
  six.notes[11][2] = [[5, 0.75]];
  const h = editor(s), { state } = h.t;
  h.pick(11, 2, 8);
  h.ctrl('c');
  h.el('fKeys').querySelector('[data-keys="6"]').click();
  assert.equal(state.doc.keys, 6);
  const before = allLanes(state.doc);
  assert.equal(state.history.dirty, false);
  assert.equal(state.selection.size, 0);
  assert.match(h.el('inspector').textContent, /4K → 6K · #3 … #13/);
  h.action('paste').click();
  assert.deepEqual([...state.selection], [2, 8, 11]);
  assert.equal(JSON.stringify(state.doc.notes[2].lanes), '[[1,0.2],[2,0]]');
  assert.equal(JSON.stringify(state.doc.notes[11].lanes), '[[3,0.75]]');
  assert.deepEqual(lanesOf(state.doc.notes[8]), [1, 2, 4]);
  assert.deepEqual(lanesOf(state.doc.notes[4]), [0]);
  assert.equal(state.history.undoStack.length, 1);
  const after = allLanes(state.doc);
  h.ctrl('z');
  assert.deepEqual(allLanes(state.doc), before);
  h.ctrl('y');
  assert.deepEqual(allLanes(state.doc), after);
  h.ctrl('v');
  assert.equal(state.history.undoStack.length, 1);
  assert.ok(hasToast(h, 'toast.samePattern'));
});

test('switching 4K → 6K → 8K always maps the original finger slots, even with custom labels', () => {
  const s = session(), eight = JSON.parse(JSON.stringify(s.variants[0]));
  eight.id = s.id + '-8k';
  eight.fingering.keys = 8;
  eight.keyLabels = ['A', 'S', 'D', 'F', 'J', 'K', 'L', ';'];
  s.variants.push(eight);
  const h = editor(s, { laneKeys: ['Q', 'W', 'O', 'P'] }), { state } = h.t;
  h.pick(3, 4, 5);
  h.ctrl('c');
  const changeKeys = k => h.el('fKeys').querySelector('[data-keys="' + k + '"]').click();
  changeKeys(6);
  h.pick(5);
  h.ctrl('v');
  assert.deepEqual(allLanes(state.doc).slice(5, 8), [[3], [2], [3]]);
  changeKeys(8);
  h.pick(4, 6, 7);
  h.ctrl('v');
  assert.deepEqual(allLanes(state.doc).slice(4, 8), [[4], [3], [3], [4]]);
  changeKeys(4);
  h.pick(4);
  h.ctrl('v');
  assert.deepEqual(allLanes(state.doc).slice(4, 7), [[2], [1], [2]]);
});

test('same-level 6K file accepts 4K paste and allows the middle four keys to be copied back', async () => {
  const s = session(), h = editor(s), { state } = h.t;
  h.pick(4, 5);
  h.ctrl('c');
  h.openFile('six.json', JSON.stringify(s.variants[0].fingering));
  await h.until(() => state.source === 'file' && state.doc.keys === 6);
  h.pick(3);
  h.ctrl('v');
  assert.deepEqual(allLanes(state.doc).slice(3, 5), [[2], [3]]);
  h.ctrl('c');
  h.ctx.EditorApp.openSession(s, 4);
  h.ctrl('v');
  assert.deepEqual(allLanes(state.doc).slice(3, 5), [[1], [2]]);
});

test('reducing key count cancels the entire paste if even one outer finger is needed', () => {
  const s = session();
  s.variants[0].fingering.notes[5][2] = [[5, 0]];
  const h = editor(s), { state } = h.t;
  h.ctx.EditorApp.openSession(s, 6);
  h.pick(4, 5);
  h.ctrl('c');
  h.ctx.EditorApp.openSession(s, 4);
  const before = allLanes(state.doc);
  h.pick(3);
  h.ctrl('v');
  assert.ok(hasToast(h, 'toast.pasteLayout', 6, 4));
  assert.deepEqual(allLanes(state.doc), before);
  assert.equal(state.history.canUndo, false);
  assert.deepEqual([...state.selection], [3]);
});

test('original-tile paste rejects regrouped tiles, explicit targets can still use the snapshot', () => {
  const s = session(), six = s.variants[0].fingering;
  six.notes.splice(2, 1, [3, 3, [[4, 0]]], [4, 4, [[2, 0]]]);
  const h = editor(s), { state } = h.t;
  h.pick(0, 2);
  h.ctrl('c');
  h.ctx.EditorApp.openSession(s, 6);
  h.ctrl('v');
  assert.ok(hasToast(h, 'toast.pasteGroup', 3));
  assert.equal(state.history.canUndo, false);
  assert.equal(state.selection.size, 0);
  h.pick(0, 1);
  h.ctrl('v');
  assert.ok(hasToast(h, 'toast.pasteChord', 2, 1, 2));
  assert.equal(state.history.canUndo, false);
});

test('DF to KJ waits for both keys, ignores auto-repeat and advances only once', () => {
  const s = session();
  s.fingering.notes[2][2] = [[0, 0.5], [1, 0]];
  const h = editor(s), { doc, history } = h.t.state;
  h.pick(2);
  h.key('k');
  h.key('k', { repeat: true });
  assert.match(h.el('inspector').querySelector('[data-pick-hint]').textContent, /1\/2/);
  assert.equal(history.canUndo, false);
  assert.deepEqual(lanesOf(doc.notes[2]), [0, 1]);
  h.key('j');
  h.key('j', { repeat: true });
  h.keyUp('j');
  h.keyUp('k');
  assert.deepEqual([...h.t.state.selection], [3]);
  assert.equal(JSON.stringify(doc.notes[2].lanes), '[[2,0.5],[3,0]]');
  assert.equal(history.undoStack.length, 1);
  h.ctrl('z');
  assert.equal(JSON.stringify(doc.notes[2].lanes), '[[0,0.5],[1,0]]');
  h.ctrl('y');
  assert.deepEqual(lanesOf(doc.notes[2]), [2, 3]);
});

test('three-key input handles remapping, blur, changed selections, cancellation and mouse completion', () => {
  const h = editor(session(), { laneKeys: ['A', 'S', 'L', ';'], autoNext: false });
  const { doc, history } = h.t.state;
  h.pick(8);
  h.key('a');
  h.key('ArrowUp');
  h.key('ArrowDown');
  h.key('a');
  h.fire('blur', {});
  h.key('a');
  h.key('a'); // cancel this key
  h.key(';');
  h.key('s');
  assert.equal(history.canUndo, false);
  h.el('inspector').querySelector('[data-lane="2"]').click();
  assert.deepEqual(lanesOf(doc.notes[8]), [1, 2, 3]);
  h.key('a');
  h.key('s');
  h.key('l');
  assert.deepEqual(lanesOf(doc.notes[8]), [0, 1, 2]);
  assert.deepEqual([...h.t.state.selection], [8]);
  assert.equal(history.undoStack.length, 2);
});

test('eight lanes support four-key batches, without changing unrelated notes or using extra undo steps', () => {
  const s = session();
  s.fingering.keys = 8;
  s.keyLabels = ['A', 'S', 'D', 'F', 'J', 'K', 'L', ';'];
  for (const id of [2, 8]) s.fingering.notes[id][2] = [0, 1, 2, 3].map(i => [i, 0]);
  const h = editor(s), { doc, history } = h.t.state, original = allLanes(doc);
  h.pick(2, 8);
  for (const key of [';', 'l', 'k']) h.key(key);
  assert.equal(history.dirty, false);
  h.key('j');
  for (const id of [2, 8]) assert.deepEqual(lanesOf(doc.notes[id]), [4, 5, 6, 7]);
  assert.deepEqual([...h.t.state.selection], [2, 8]);
  h.ctrl('z');
  assert.deepEqual(allLanes(doc), original);
});

test('confirming a generated chord without changing it counts only after the last key', () => {
  const s = session();
  s.fromAuto[2] = 1;
  const h = editor(s), { doc, history } = h.t.state;
  h.pick(2);
  h.key('j');
  assert.equal(doc.notes[2].auto, true);
  h.key('k');
  assert.equal(doc.notes[2].auto, false);
  assert.equal(history.canUndo, false);
  assert.deepEqual([...h.t.state.selection], [3]);
});

test('keyboard entry pages when the next center reaches the chosen line, not before or once per animation frame', () => {
  const h = editor(), { view, state, seek, player } = h.ctx.EditorApp;
  const height = view.geom.playY - view.geom.noteTop;
  const offset = height * 0.7 / state.pxPerSec, target = state.doc.notes[1].time;
  assert.equal(h.el('pageLineOut').textContent, '70%');
  assert.equal(view.geom.pageGrip, undefined);
  h.pick(0);
  seek(target - offset + 0.001);
  h.key('j'); // the current lane is already correct, the selection still advances
  assert.deepEqual([...state.selection], [1]);
  assert.equal(state.timeTarget, null);
  h.pick(0);
  seek(target - offset);
  h.key('j');
  const firstPage = target - height * 0.2 / state.pxPerSec;
  assert.equal(state.timeTarget, firstPage);
  h.key('j');
  assert.deepEqual([...state.selection], [2]);
  assert.equal(state.timeTarget, firstPage, 'rapid entry uses the pending view');
  h.frames(50);
  assert.equal(state.timeTarget, null);
  assert.equal(state.time, firstPage);
  assert.equal(player.time(), firstPage);
  assert.ok(Math.abs(view.geom.playY - view.yAt(target, state) - height * 0.2) < 1e-6);
});

test('the line can be dragged by its percentage, snaps to limits and never captures a lane or changes the chart', () => {
  const h = editor(), { view, state } = h.ctx.EditorApp;
  const canvas = h.el('chart');
  h.railButton('keys').click();
  h.frames(1);
  const g = view.geom, grip = g.pageGrip, x = grip.x - 24, time = state.time;
  const at = percent => g.playY - (g.playY - g.noteTop) * percent / 100;
  assert.equal(grip.y, at(70));
  assert.equal(view.hit(x, grip.y, state).kind, 'pageGrip');
  assert.notEqual(view.hit(g.main.x + 1, grip.y, state).kind, 'pageGrip');
  assert.equal(view.hit(x, grip.y + 25, state).kind, 'ruler');
  canvas.dispatch('mousedown', { clientX: x, clientY: grip.y + 4, button: 0 });
  assert.equal(state.box, null);
  for (const [percent, expected] of [[105, 95], [0, 20], [45, 45]]) {
    h.fire('mousemove', { clientX: x, clientY: at(percent) + 4, target: canvas });
    h.frames(1);
    assert.equal(state.pageLine, expected);
    assert.equal(h.el('pageLine').value, String(expected));
    assert.equal(view.geom.pageGrip.y, at(expected));
  }
  h.fire('mouseup', {});
  assert.equal(state.pageDrag, null);
  assert.equal(state.time, time);
  assert.equal(state.timeTarget, null);
  assert.equal(state.history.dirty, false);
  assert.equal(state.selection.size, 0);
  const reopened = boot({ session: session(), storage: h.storage });
  assert.equal(reopened.t.state.pageLine, 45);
  reopened.el('pageReset').click();
  assert.equal(reopened.t.state.pageLine, 70);
});

test('hiding the line leaves early paging active, disabling auto-advance keeps selection and position fixed', () => {
  const h = editor(session(), { showPageLine: false, pageLine: 35 }), { state, view, seek } = h.ctx.EditorApp;
  h.pick(0); h.frames(1);
  const height = view.geom.playY - view.geom.noteTop;
  seek(state.doc.notes[1].time - 0.36 * height / state.pxPerSec);
  assert.equal(view.geom.pageGrip, undefined);
  h.key('j');
  assert.equal(state.timeTarget, state.doc.notes[1].time - height * 0.175 / state.pxPerSec);
  h.frames(50);
  const time = state.time;
  h.el('autoNext').checked = false;
  h.el('autoNext').dispatch('change');
  assert.equal(h.el('pageOptions').hidden, true);
  assert.equal(state.pageLine, null);
  h.key('f'); h.frames(1);
  assert.deepEqual([...state.selection], [1]);
  assert.equal(state.timeTarget, null);
  assert.equal(state.time, time);
  h.el('autoNext').checked = true;
  h.el('autoNext').dispatch('change');
  assert.equal(state.pageLine, 35);
  assert.equal(h.el('pageOptions').hidden, false);
});

test('a chord turns the page only after all keys, with stable landing even at maximum zoom', () => {
  const h = editor(session(), { pxPerSec: 2000 }), { state, view, seek } = h.ctx.EditorApp;
  h.pick(2);
  seek(state.doc.notes[2].time - 0.05);
  h.key('k');
  assert.equal(state.timeTarget, null);
  assert.deepEqual([...state.selection], [2]);
  h.key('j');
  h.frames(60);
  const g = view.geom, y = view.yAt(state.doc.notes[3].time, state);
  assert.deepEqual([...state.selection], [3]);
  assert.ok(y > g.pageGrip.y && y < g.playY);
  assert.ok(Math.abs((g.playY - y) / (g.playY - g.noteTop) - 0.2) < 1e-6);
});

test('the trigger stays at its percentage on resize, hides in playback and never seeks while playing', () => {
  const h = editor(), { view, state, togglePlay, seek } = h.ctx.EditorApp;
  h.pick(0);
  h.el('pageLine').value = '52';
  h.el('pageLine').dispatch('input');
  for (const size of [530, 1200]) {
    h.page.size = () => [1600, size];
    h.fire('resize', {});
    h.frames(1);
    const g = view.geom;
    assert.ok(Math.abs((g.playY - g.pageGrip.y) / (g.playY - g.noteTop) - 0.52) < 1e-9);
  }
  seek(-5);
  togglePlay();
  h.frames(1);
  const time = state.time;
  assert.equal(view.geom.pageGrip, undefined);
  h.key('j');
  assert.deepEqual([...state.selection], [1]);
  assert.equal(state.timeTarget, null);
  assert.equal(state.time, time);
  togglePlay(); h.frames(1);
  assert.ok(view.geom.pageGrip);
});

test('editing during cursor zoom keeps the page target, and an interrupted drag releases the handle', () => {
  const h = editor(), { view, state, seek } = h.ctx.EditorApp;
  h.pick(0);
  seek(1.5);
  h.frames(1);
  const g = view.geom, { x, y } = g.pageGrip;
  h.el('chart').dispatch('mousedown', { button: 0, clientX: x, clientY: y });
  h.fire('blur', {});
  assert.equal(state.pageDrag, null);
  assert.equal(h.el('chart').classList.contains('page-line'), false);
  h.el('chart').dispatch('wheel', { ctrlKey: true, clientX: x, clientY: g.playY, deltaY: -600 });
  assert.ok(state.zoomAnchor);
  const targetZoom = state.zoomTarget;
  h.key('j');
  assert.equal(state.zoomAnchor, null);
  assert.ok(state.timeTarget !== null);
  h.frames(60);
  assert.equal(state.pxPerSec, targetZoom);
  const ratio = (state.doc.notes[1].time - state.time) * targetZoom / (g.playY - g.noteTop);
  assert.ok(Math.abs(ratio - 0.2) < 1e-6);
});

test('grid controls remember the division, respect visibility and leave the chart untouched', () => {
  const h = editor(), { doc, history } = h.t.state;
  const beats = JSON.stringify(doc.beats);
  assert.equal(h.t.state.beatGrid, 'auto');
  assert.equal(h.el('vBpmField').hidden, true);
  h.el('vBeats').checked = false;
  h.el('vBeats').dispatch('change');
  assert.equal(h.t.state.show.beats, false);
  h.el('vBeatGrid').value = '8';
  h.el('vBeatGrid').dispatch('change');
  assert.equal(h.t.state.show.beats, true);
  assert.equal(h.el('vBeats').checked, true);
  assert.equal(h.t.state.beatGrid, '8');
  assert.equal(history.dirty, false);
  assert.equal(JSON.stringify(doc.beats), beats);
  const reload = boot({ session: session(), storage: h.storage });
  assert.equal(reload.t.state.beatGrid, '8');
  assert.equal(reload.el('vBeatGrid').value, '8');
  assert.equal(editor(session(), { beatGrid: 'broken' }).t.state.beatGrid, 'auto');
});

test('temporary BPM starts at the first note, is view-only and resets on chart change', () => {
  const s = session();
  s.beats = s.tempo = [];
  const h = editor(s), { view } = h.ctx.EditorApp;
  assert.equal(h.el('vBpmField').hidden, false);
  const bpm = h.el('vBpm');
  bpm.value = '150';
  bpm.dispatch('input');
  assert.equal(view.beats[0].time, h.t.state.doc.notes[0].time);
  assert.equal(view.beats[1].time, view.beats[0].time + 0.4);
  assert.equal(h.t.state.doc.beats.length, 0);
  assert.equal(h.t.state.doc.tempo.length, 0);
  for (const value of ['', '0', '1001']) {
    bpm.value = value;
    bpm.dispatch('input');
    assert.equal(view.beats.length, 0);
  }
  h.ctx.EditorApp.openSession(otherLevel('second', 1));
  assert.equal(h.el('vBpmField').hidden, true);
  assert.equal(bpm.value, '');
  assert.equal(view.beats, h.t.state.doc.beats);
});

test('upward scrolling mirrors the editable page grip and keyboard landing, including arrow notes', () => {
  const h = editor({ ...session(), notesUpward: true, arrowNotes: true });
  const { view, state, seek } = h.ctx.EditorApp;
  h.pick(0);
  h.frames(2);
  const g = view.geom, height = g.far - g.playY;
  assert.ok(g.up && g.arrow && height > 100);
  assert.ok(Math.abs(g.pageGrip.y - g.playY - height * 0.7) < 1e-6);
  const x = g.pageGrip.x, canvas = h.el('chart'), y = g.playY + height * 0.4;
  canvas.dispatch('mousedown', { clientX: x, clientY: g.pageGrip.y, button: 0 });
  h.fire('mousemove', { clientX: x, clientY: y, target: canvas });
  h.fire('mouseup', { clientX: x, clientY: y, target: canvas });
  h.frames(1);
  assert.equal(state.pageLine, 40);
  const target = state.doc.notes[1].time;
  seek(target - height * 0.44 / state.pxPerSec);
  h.key('j');
  h.frames(50);
  assert.ok(Math.abs(view.yAt(target, state) - g.playY - height * 0.2) < 1e-6);
});
