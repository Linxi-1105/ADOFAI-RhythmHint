// 从本机链接或当前文档定位，真实脚本与命令行经过同一套校验。
const { test } = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const os = require('node:os');
const path = require('node:path');
const { fileURLToPath } = require('node:url');
const Q = require('../questions.js');
const M = require('../model.js');
const cli = require('../open-review.cjs');
const { boot, session, otherLevel, recentOf, allLanes, lanesOf, hasToast, ED } = require('./app-harness.cjs');

const prompt = '这里用右手，还是左手？ #4 & <b>J+K</b> 100%';
const request = (s, opts = {}) => ({ v: 1, session: s.id, items: [
  { tiles: [4, 6], question: prompt }, { seconds: [4.5, 5.25], question: 'B' },
], ...opts });
const linked = (s = session(), extra = {}, opts = {}) => boot({ session: s, hash: Q.encode(request(s, opts)), ...extra });
const ids = h => [...h.t.state.selection];
const tiles = h => ids(h).map(i => h.t.state.doc.notes[i].tile);

test('local URI round-trips Unicode and reserved characters, validates endpoints, schema, shape and size', () => {
  const data = request(session(), { keys: 4, mode: 'accentHigh' });
  assert.deepEqual(Q.decode(Q.encode(data)), data);
  assert.equal(Q.decode('#other'), null);
  for (const bad of [{ v: 2 }, { session: '../session' }, { session: 'https://x' }, { keys: 7 }, { mode: '__proto__' },
    { items: [] }, { items: [{ tiles: [2, 1] }] }, { items: [{ tiles: ['1', 2] }] }, { items: [{ seconds: [0, Infinity] }] },
    { items: [{ seconds: [0, 1], tiles: [1, 1] }] }, { items: [{ tiles: [1, 1], question: 'a'.repeat(501) }] },
    { items: Array(25).fill({ tiles: [1, 2] }) }]) {
    assert.throws(() => Q.encode({ ...data, ...bad }), /invalid/);
  }
  assert.throws(() => Q.decode('#review=%xx'), /invalid/);
  assert.throws(() => Q.decode('#review=' + 'x'.repeat(24000)), /long/);
  assert.throws(() => Q.encode({ ...data, file: 'f'.repeat(64) }), /invalid/);
  assert.throws(() => Q.encode({ v: 1, file: '../chart.json', items: data.items }), /invalid/);
});

test('tile lookup includes the entire chord and excludes a missing midspin, time lookup uses chart milliseconds and hold tails', () => {
  const doc = M.fromSession(session());
  const [chord, hold] = Q.resolve(doc, [{ tiles: [4, 4] }, { seconds: [5.2504, 5.2504] }]);
  assert.deepEqual([chord.tile, chord.lastTile, chord.first, chord.last], [3, 4, 2, 2]);
  assert.deepEqual([hold.tile, hold.end, hold.tail], [13, 5.25, 6]);
  const gap = M.fromSession(session());
  for (const h of gap.hits) if (h.tile >= 4) h.tile++;
  for (const n of gap.notes) {
    if (n.tile >= 4) n.tile++;
    if (n.lastTile >= 4) n.lastTile++;
  }
  assert.throws(() => Q.resolve(gap, [{ tiles: [4, 4] }]), /empty/);
  assert.throws(() => Q.resolve(doc, [{ seconds: [4.2, 4.3] }]), /empty/);
});

test('starting with a link selects the range, frames both ends, keeps question text inert and does not mark or save notes', () => {
  const h = linked(), { state, view } = h.ctx.EditorApp;
  h.frames(3);
  assert.equal(h.el('questionBar').hidden, false);
  assert.equal(h.el('questionPrompt').textContent, prompt);
  assert.equal(h.el('questionPrompt').children.length, 0);
  assert.deepEqual(tiles(h), [3, 5, 6]);
  assert.equal(h.el('questionCount').textContent, '1 / 2');
  assert.equal(h.el('questionPrev').disabled, true);
  assert.equal(state.doc.reviewed.size, 0);
  assert.equal(state.history.canUndo, false);
  assert.equal(state.playing, false);
  assert.ok(view.yAt(state.question.from, state) < view.geom.playY);
  assert.ok(view.yAt(state.question.to, state) > view.geom.noteTop);
  assert.equal(h.ctx.EditorApp.prefs.pxPerSec, 240);
  assert.deepEqual([...h.storage.keys()].filter(k => k.includes('draft.')), []);
});

test('ordinary selection is independent, navigation and refocus preserve edits, closing restores the user zoom', () => {
  const h = linked(session(), { prefs: { pxPerSec: 350 } }), { state } = h.t;
  h.key('Escape');
  assert.deepEqual(ids(h), []);
  assert.equal(state.question.tile, 3);
  h.el('questionFocus').click();
  assert.deepEqual(tiles(h), [3, 5, 6]);
  h.key('d');
  assert.deepEqual(lanesOf(state.doc.notes[3]), [0]);
  h.el('questionNext').click();
  assert.deepEqual(tiles(h), [10, 11, 12, 13]);
  assert.equal(h.el('questionNext').disabled, true);
  h.el('questionPrev').click();
  assert.deepEqual(tiles(h), [3, 5, 6]);
  assert.deepEqual(lanesOf(state.doc.notes[3]), [0]);
  h.el('questionClose').click();
  assert.ok(h.el('questionBar').hidden);
  assert.equal(state.pxPerSec, 350);
  assert.equal(state.question, null);
  assert.deepEqual(ids(h), []);
  assert.equal(state.history.dirty, true);
  h.key('z', { ctrlKey: true });
  assert.deepEqual(lanesOf(state.doc.notes[3]), [2]);
});

test('another question in the same tab retains the working copy and the original undo stack', () => {
  const s = session(), h = linked(s), { state } = h.t;
  const original = state.doc;
  h.key('d');
  h.ctx.location.hash = Q.encode(request(s, { items: [{ tiles: [10, 11] }] }));
  h.fire('hashchange');
  assert.deepEqual(tiles(h), [10, 11]);
  assert.equal(state.doc, original);
  assert.equal(state.history.dirty, true);
  h.key('z', { ctrlKey: true });
  assert.deepEqual(lanesOf(state.doc.notes[3]), [2]);
  h.ctx.location.hash = '';
  h.fire('hashchange');
  assert.equal(state.question, null);
});

test('loop preview is opt-in, covers holds, restores a manual loop and does not override a new manual one', () => {
  const h = linked(), { state } = h.t, a = h.ctx.EditorApp;
  const prior = state.loop = { a: 1, b: 2, on: true };
  h.el('questionNext').click();
  h.el('questionLoop').click();
  assert.ok(state.loop.on && state.playing && state.loop.a < 4.5 && state.loop.b > 6);
  assert.equal(h.el('questionLoop').getAttribute('aria-pressed'), 'true');
  h.el('questionPrev').click();
  assert.equal(state.playing, false);
  assert.equal(state.loop, prior);
  h.el('questionLoop').click();
  a.seek(2);
  a.setLoop('a');
  h.el('questionClose').click();
  assert.equal(state.loop.a, 2);
});

test('copy includes the current edit, chord and question without adding metadata to exports', async () => {
  const h = linked();
  let copied;
  h.ctx.navigator.clipboard.writeText = async x => { copied = x; };
  h.key('d');
  h.el('questionCopy').click();
  await h.until(() => hasToast(h, 'ask.copied'));
  assert.ok(copied.includes(prompt));
  assert.ok(copied.includes('#3') && copied.includes('#6') && copied.endsWith('[J+K] D D'));
  assert.ok(!M.toFileText(h.t.state.doc).includes(prompt));
  h.ctx.navigator.clipboard.writeText = () => Promise.reject(new Error('permission'));
  h.el('questionCopy').click();
  await h.until(() => hasToast(h, 'ask.copyFailed'));
});

test('requesting a grade uses its existing draft without overwriting the base and remaps selected tiles across key counts', () => {
  const s = session();
  const h = linked(s, {}, { keys: 4, mode: 'accentHigh' });
  const a = h.ctx.EditorApp;
  assert.ok(a.state.doc.draftKey.endsWith('.grade.accentHigh'));
  h.key('d');
  assert.equal(a.switchMode('standard'), true);
  assert.deepEqual(lanesOf(a.state.doc.notes[3]), [2]);
  assert.deepEqual(tiles(h), [3, 5, 6]);
  a.switchKeys(6);
  assert.equal(a.state.doc.keys, 6);
  assert.equal(a.state.question.tile, 3);
  assert.equal(a.state.question.lastTile, 6);
  a.switchKeys(4);
  const again = linked(s, { storage: h.storage }, { keys: 4, mode: 'accentHigh' });
  assert.deepEqual(lanesOf(again.t.state.doc.notes[3]), [0]);
  assert.deepEqual(tiles(again), [3, 5, 6]);
});

test('a historical session opens directly even with another current song and clears when an unrelated song opens', async () => {
  const s = session(), alt = otherLevel('88-beef', 145);
  const h = linked(alt, { session: s, recent: recentOf(alt, s), sessions: { [alt.id]: { data: alt } } }, { items: [{ tiles: [4, 6] }] });
  assert.equal(h.t.state.doc, null);
  await h.until(() => h.t.state.question);
  assert.equal(h.t.state.doc.sessionId, alt.id);
  assert.equal(h.t.state.question.start, 148);
  h.ctx.EditorApp.openSession(s);
  assert.equal(h.t.state.question, null);
  assert.equal(h.el('questionBar').hidden, true);
  assert.equal(h.t.state.selection.size, 0);
});

test('slow history cannot take over a later manual open and stale or malformed requests never target another chart', async () => {
  const s = session(), alt = otherLevel('88-beef', 33), recent = recentOf(alt);
  const h = linked(alt, { session: s, recent, sessions: { [alt.id]: { data: alt, delay: 25 } } });
  h.ctx.EditorApp.openSession(s);
  await h.wait(50);
  assert.equal(h.t.state.doc.sessionId, s.id);
  assert.ok(!h.t.state.question);
  const bad = linked(alt, { session: s, recent, sessions: { [alt.id]: { data: s } } });
  await bad.until(() => hasToast(bad, 'ask.missing'));
  assert.equal(bad.t.state.doc, null);
  for (const entry of [linked(alt, { session: s }), linked(s, { hash: '#review=%zz' }), linked(s, {}, { keys: 8 }),
    linked(s, {}, { keys: 6, mode: 'accentHigh' }), linked(s, {}, { items: [{ tiles: [555, 560] }] })]) {
    assert.equal(entry.t.state.doc, null);
    assert.ok(entry.el('questionBar').hidden);
    assert.ok(entry.toasts.some(t => t.kind.includes('error')));
  }
});

test('the current-document API validates all items before touching a manually opened file or its selection', async () => {
  const h = boot();
  const a = h.ctx.EditorApp;
  await a.openFromText(JSON.stringify(session().fingering), 'example.json');
  const before = allLanes(a.state.doc);
  a.focusQuestions([{ tiles: [10, 11] }]);
  assert.deepEqual(tiles(h), [10, 11]);
  assert.throws(() => a.focusQuestions([{ tiles: [1, 3] }, { tiles: [42, 67] }]), /empty/);
  assert.deepEqual(tiles(h), [10, 11]);
  assert.deepEqual(allLanes(a.state.doc), before);
  assert.equal(a.state.history.dirty, false);
});

test('launcher resolves an exact title, pins its session ID, parses ordered mixed units and rejects ambiguous titles', () => {
  const current = session(), row = { id: current.id, song: current.fingering.song };
  const opts = cli.parse(['--song', 'Sample Song', '--tiles', '4', '--ask', prompt, '--time', '0:04.5-5.25', '--keys', '4', '--mode', 'mid']);
  const url = new URL(cli.link(ED, opts, { current, rows: [row] }));
  const data = Q.decode(url.hash);
  assert.equal(url.protocol, 'file:');
  assert.equal(data.session, current.id);
  assert.equal(data.mode, 'accentRegular');
  assert.deepEqual(data.items, [{ tiles: [4, 4], question: prompt }, { seconds: [4.5, 5.25], question: '' }]);
  assert.throws(() => cli.link(ED, opts, { current, rows: [row, { ...row, id: '12-abcdef' }] }), /--session/);
  for (const args of [['--ask', '??'], ['--time', '1:64-2:00'], ['--tiles', 'bad'], ['--keys', '5'], ['--mode', 'wrong']]) {
    assert.throws(() => cli.parse(args));
  }
});

test('local preview carries inert data, matches its own file, and accepts a training sample or standalone fingering', async t => {
  const tmp = fs.mkdtempSync(path.join(os.tmpdir(), 'rh-question-'));
  const created = new Set();
  t.after(() => {
    for (const f of created) fs.unlinkSync(f);
    fs.rmdirSync(tmp);
  });
  const raw = session().fingering;
  raw.comment = '</script><script>window.scriptExecuted=true</script> $&';
  const sample = linked().ctx.EditorApp.snapshot();
  for (const [name, data] of [['测试 #12.json', raw], ['Sample.rht.json', sample]]) {
    const file = path.join(tmp, name);
    const original = '\uFEFF' + JSON.stringify(data);
    fs.writeFileSync(file, original);
    created.add(file);
    const opts = cli.parse(['--file', file, '--tiles', '3-6', '--ask', prompt]);
    const url = new URL(cli.fileLink(ED, opts, tmp));
    const dest = fileURLToPath(url);
    created.add(dest);
    assert.equal(cli.fileLink(ED, opts, tmp), url.href);
    assert.ok(!url.href.includes(encodeURIComponent(name)));
    const html = fs.readFileSync(dest, 'utf8');
    assert.ok(!html.includes('<script>window.scriptExecuted'));
    const content = html.match(/id="questionData">(.+?)<\/script>/)[1];
    assert.equal(JSON.parse(content).text, original.slice(1));
    const h = boot();
    const input = h.document.createElement('script');
    input.id = 'questionData';
    input.textContent = content;
    h.document.body.appendChild(input);
    const a = h.ctx.EditorApp;
    await a.openQuestionLink(url.hash);
    assert.equal(a.state.source, 'file');
    assert.deepEqual(tiles(h), [3, 5, 6]);
    assert.equal(a.state.question.question, prompt);
    assert.equal(!!a.state.doc.trainingSample, data === sample);
    assert.equal(fs.readFileSync(file, 'utf8'), original);
  }
  assert.throws(() => cli.parse(['--file', 'X.json', '--keys', '8', '--tiles', '4']));
  const bad = boot({ hash: Q.encode({ v: 1, file: 'f'.repeat(64), items: [{ tiles: [1, 2] }] }) });
  assert.ok(hasToast(bad, 'ask.invalid'));
  assert.equal(bad.t.state.doc, null);
});

test('the CLI reads only game-exported JSON assignments and filters paths before loading history', t => {
  const tmp = fs.mkdtempSync(path.join(os.tmpdir(), 'rh-session-'));
  const file = path.join(tmp, 'session.js'), dir = path.join(tmp, 'recent'), index = path.join(dir, 'index.js');
  fs.mkdirSync(dir);
  const s = session(), alt = otherLevel('123-aaa', 20), recent = recentOf(s, alt);
  recent.items.push({ ...recent.items[0], id: '42-cafe', session: '../session.js' });
  fs.writeFileSync(index, 'window.RHYTHMHINT_RECENT = ' + JSON.stringify(recent) + ';\r\n');
  fs.writeFileSync(file, '\uFEFFwindow.RHYTHMHINT_SESSION = ' + JSON.stringify(s) + ';\n');
  t.after(() => { fs.unlinkSync(file); fs.unlinkSync(index); fs.rmdirSync(dir); fs.rmdirSync(tmp); });
  assert.deepEqual(cli.library(tmp).rows.map(row => row.id), [s.id, alt.id]);
  fs.appendFileSync(file, 'throw Error("must never execute")');
  assert.throws(() => cli.library(tmp), SyntaxError);
});

test('upward notes keep the question, numbering and highlighted range in front of the receptor', () => {
  const h = linked({ ...session(), notesUpward: true });
  h.frames(3);
  const { state, view } = h.ctx.EditorApp, { question: q } = state, g = view.geom;
  assert.ok(g.up);
  assert.ok(view.yAt(q.from, state) > g.playY);
  assert.ok(view.yAt(q.to, state) < g.far);
  const labels = [], bars = [];
  view.g.fillText = (text, x, y) => labels.push([text, y]);
  view.g.fillRect = (x, y, width, height) => bars.push([y, height]);
  view.drawQuestion(g.main, g.main.w, state);
  view.drawQuestionLabels(state, q.from, q.to);
  assert.ok(bars[0][1] > 0);
  assert.ok(labels.length >= 2);
  assert.ok(labels.every(([, y]) => y > g.playY && y < g.far));
});
