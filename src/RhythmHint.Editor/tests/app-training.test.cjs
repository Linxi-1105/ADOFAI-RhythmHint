const { test } = require('node:test');
const assert = require('node:assert/strict');
const { boot, session, allLanes, hasToast, findToast, flush, fakeIndexedDb } = require('./app-harness.cjs');

function example() {
  const s = session();
  s.usedFile = ''; s.fromAuto = [];
  s.references.accentRegular[0][2][0][0] = 1;
  s.references.accentHigh[0][2][0][0] = 0;
  s.references.accentHigh[1][2][0][0] = 1;
  return s;
}
function setup(opts = {}) {
  const h = boot({ session: example(), prefs: { wayBackTold: true, autoNext: false }, ...opts });
  h.frames(2);
  h.app = h.ctx.EditorApp;
  h.state = h.t.state;
  h.mode = m => h.el('workModes').querySelector('[data-mode="' + m + '"]').click();
  h.changeKeys = k => h.el('workKeys').querySelector('[data-work-key="' + k + '"]').click();
  h.switch = (id, checked) => { h.el(id).checked = checked; h.el(id).dispatch('change'); };
  h.name = v => { h.el('trainingName').value = v; h.el('trainingName').dispatch('input'); };
  h.pick = (...ids) => { h.state.selection = new Set(ids); h.app.renderInspector(); };
  h.lanes = () => allLanes(h.state.doc);
  h.snap = () => h.app.snapshot();
  h.ctrl = k => h.key(k, { ctrlKey: true });
  return h;
}

test('only multi-key options and beat accents carry experimental labels', () => {
  const h = setup();
  const label = h.state.t('feature.experimental');
  for (const id of ['fKeys', 'workKeys']) {
    const group = h.el(id).querySelector('.experimental-keys');
    assert.equal(group.querySelector('.exp').textContent, label);
    assert.deepEqual(Array.from(group.querySelectorAll('button'), b => b.textContent), ['6K']);
    assert.equal(h.el(id).querySelector('button').textContent, '4K');
  }
  assert.equal(h.el('workModes').querySelector('.exp').textContent, label);
  const buttons = k => '<button>' + k + 'K</button>';
  assert.equal(h.app.keyChoicesHtml([4], buttons), '<button>4K</button>');
  assert.match(h.app.keyChoicesHtml([6, 8], buttons), /6K<\/button><button>8K<\/button><span class="tag exp">/);
  h.changeKeys(6);
  assert.equal(h.el('workModes').hidden, true);
  assert.equal(h.el('workKeys').querySelector('.exp').textContent, label);
});

test('the wide layout heading names the active automatic order and keeps 4K grades separate', () => {
  for (const [other, active] of [['classicRolls', 'pulseRolls'], ['pulseRolls', 'classicRolls']]) {
    const data = example(), six = data.variants.find(v => v.fingering.keys === 6);
    six.usedFile = '';
    six.references[other] = structuredClone(six.trainingBaseline);
    const h = setup({ session: data });
    h.changeKeys(6);
    assert.equal(h.el('workHint').textContent, h.state.t('col.' + active));
    h.changeKeys(4);
    assert.equal(h.state.doc.refs[other], undefined);
  }
});

test('working versions preserve edits, history, review, name, song clock and loop while switching 4K, grades and 6K', () => {
  const h = setup(), { state, app } = h;
  const loop = { a: 1.3, b: 2.6, on: true };
  app.seek(1.55); state.loop = loop;
  const buffer = { duration: 10 };
  app.player.useBuffer(buffer);
  app.player.play();
  h.pick(0);
  h.key('k'); h.name('Off review');
  const off = state.doc, offKey = off.draftKey;
  h.mode('accentRegular');
  assert.equal(h.snap().strength, 'regular');
  assert.deepEqual(h.lanes()[0], [1]);
  assert.notEqual(state.doc.draftKey, offKey);
  assert.equal(h.snap().status, 'draft');
  assert.equal(state.history.canUndo, false);
  assert.deepEqual([...state.selection], [0]);
  assert.equal(state.doc.refs.standard.get(1).lanes[0][0], 3);
  assert.equal(h.snap().references.standard[0][2][0][0], 2, 'archived references are the game originals');
  h.switch('workCompare', false);
  assert.equal(state.doc.refs.standard.get(1).lanes[0][0], 2);
  h.pick(1, 2); h.el('markSelection').click();
  h.name('Medium');
  h.mode('accentHigh');
  assert.equal(h.snap().strength, 'high');
  h.pick(1); h.key('d');
  assert.equal(h.snap().status, 'partial');
  h.changeKeys(6);
  assert.equal(state.selection.size, 0);
  assert.equal(h.el('workModes').hidden, true);
  assert.equal(h.snap().strength, 'na');
  assert.equal(h.el('forkMode').disabled, true);
  h.switch('reviewFull', true);
  h.changeKeys(4);
  assert.equal(h.snap().strength, 'high');
  assert.equal(h.snap().fullReview, false);
  assert.deepEqual(h.lanes()[1], [0]);
  h.ctrl('z');
  assert.deepEqual(h.lanes()[1], [1]);
  h.mode('standard');
  assert.equal(state.doc, off);
  assert.deepEqual(h.lanes()[0], [3]);
  assert.equal(h.snap().name, 'Off review');
  h.ctrl('z');
  assert.deepEqual(h.lanes()[0], [2]);
  h.mode('accentRegular');
  assert.deepEqual(Array.from(h.snap().reviewedTiles), [2, 3]);
  assert.equal(h.snap().name, 'Medium');
  assert.equal(app.player.playing, true);
  assert.equal(app.player.buffer, buffer);
  assert.equal(state.time, 1.55);
  assert.equal(state.loop, loop);
  h.changeKeys(6);
  assert.equal(h.snap().fullReview, true);
});

test('copy and paste into another grade works on selected and original tiles and can be undone independently', () => {
  const h = setup();
  h.mode('accentHigh'); h.pick(0, 1);
  h.ctrl('c');
  h.mode('accentRegular'); h.ctrl('v');
  assert.deepEqual(h.lanes().slice(0, 2), [[0], [1]]);
  h.mode('standard'); h.pick(); h.ctrl('v');
  assert.deepEqual(h.lanes().slice(0, 2), [[0], [1]]);
  h.ctrl('z');
  assert.deepEqual(h.lanes().slice(0, 2), [[2], [2]]);
  h.mode('accentRegular');
  assert.deepEqual(h.lanes().slice(0, 2), [[0], [1]]);
  h.mode('accentHigh');
  assert.equal(h.state.history.canUndo, false);
});

test('visible reference switches filter unique differences, navigation wraps, equal grades are not hidden', () => {
  const h = setup();
  assert.equal(h.el('diffCount').textContent, h.state.t('lab.changes', 2));
  h.el('nextDiff').click();
  assert.deepEqual([...h.state.selection], [0]);
  h.el('prevDiff').click();
  assert.deepEqual([...h.state.selection], [1]);
  const toggle = h.el('refList').querySelector('[data-show-ref="accentHigh"]');
  toggle.checked = false;
  toggle.dispatch('change');
  assert.equal(h.el('diffCount').textContent, h.state.t('lab.changes', 1));
  h.el('nextDiff').click();
  assert.deepEqual([...h.state.selection], [0]);
  const s = session(); s.fromAuto = []; s.usedFile = '';
  const same = setup({ session: s });
  assert.equal(same.el('workModes').querySelectorAll('button').length, 3);
  assert.equal(same.el('nextDiff').disabled, true);
  same.mode('accentHigh');
  assert.equal(same.snap().strength, 'high');
  const old = example();
  delete old.references.accentHigh;
  old.references.accentRegular.pop();
  const missing = setup({ session: old });
  assert.equal(missing.el('workModes').querySelectorAll('button').length, 1);
  assert.equal(missing.el('workHint').hidden, false);
});

test('full review and manual marks are independent across grades and restored when no note was moved', () => {
  const h = setup();
  h.mode('accentRegular'); h.pick(1, 2); h.el('markSelection').click(); h.name('First');
  h.mode('accentHigh'); h.switch('reviewFull', true);
  h.mode('standard'); h.pick(3); h.key('d'); h.switch('reviewExclude', true);
  flush(h);
  const b = setup({ storage: h.storage });
  assert.equal(b.snap().excluded, true);
  assert.equal(b.snap().status, 'draft');
  b.mode('accentRegular');
  assert.equal(b.snap().name, 'First');
  assert.deepEqual(Array.from(b.snap().reviewedTiles), [2, 3]);
  b.pick(1); b.el('unmarkSelection').click();
  assert.deepEqual(Array.from(b.snap().reviewedTiles), [3]);
  b.mode('accentHigh');
  assert.equal(b.snap().status, 'complete');
  b.pick(4); b.key('d');
  assert.equal(b.snap().status, 'partial');
  assert.equal(b.snap().fullReview, false);
  b.mode('standard');
  assert.equal(b.snap().excluded, true);
  assert.deepEqual(b.lanes()[3], [0]);
});

test('copy the edited layout into a named branch at another grade without inheriting approval, including on refresh', () => {
  const h = setup();
  h.pick(0); h.key('k');
  h.switch('reviewFull', true);
  h.el('forkMode').value = 'accentHigh';
  h.el('forkMode').dispatch('change');
  h.el('forkVersion').click();
  assert.equal(h.snap().status, 'draft');
  assert.equal(h.snap().strength, 'high');
  assert.deepEqual(h.lanes()[0], [3]);
  assert.equal(h.state.history.canUndo, false);
  h.pick(1); h.key('f'); h.name('<alt> 2');
  const id = h.state.doc.draftKey.split('.').at(-1);
  h.el('workVersions').querySelector('[data-version="accentHigh"]').click();
  assert.deepEqual(h.lanes().slice(0, 2), [[0], [1]]);
  h.mode('standard');
  assert.equal(h.snap().status, 'complete');
  const again = setup({ storage: h.storage });
  again.el('workVersions').querySelector('[data-version="' + id + '"]').click();
  assert.equal(again.snap().name, '<alt> 2');
  assert.equal(again.snap().status, 'partial');
  assert.deepEqual(Array.from(again.snap().editedTiles), [2]);
  assert.deepEqual(again.lanes().slice(0, 2), [[3], [1]]);
  again.ctrl('z');
  assert.deepEqual(again.lanes().slice(0, 2), [[3], [2]]);
});

test('an ordinary 4K import is not labeled by guessing, but it can switch through its matched session', async () => {
  const h = setup();
  await h.app.openFromText(JSON.stringify(example().fingering), 'shared.json');
  assert.equal(h.snap().strength, 'unassigned');
  h.name('shared'); h.pick(1); h.key('f');
  h.mode('accentRegular');
  h.changeKeys(6); h.changeKeys(4);
  assert.equal(h.snap().strength, 'regular');
  h.mode('source');
  assert.equal(h.snap().name, 'shared');
  assert.equal(h.state.doc.fileName, 'shared.json');
  assert.deepEqual(h.lanes()[1], [1]);
});

test('same chart archives return as independent versions without losing current edits or clock, invalid imports are inert', async () => {
  const h = setup();
  h.app.seek(3.8);
  h.mode('accentHigh'); h.name('archive'); h.pick(1); h.key('k');
  const sample = h.snap();
  h.mode('standard'); h.pick(1); h.key('d');
  const original = h.state.doc;
  await h.app.openFromText(JSON.stringify(sample), 'copy.rht.json');
  assert.equal(h.snap().strength, 'high');
  assert.equal(h.snap().name, 'archive');
  assert.equal(h.snap().parent, sample.id);
  assert.equal(h.state.time, 3.8);
  assert.deepEqual(Array.from(h.snap().editedTiles), [2]);
  h.pick(1); h.key('j');
  h.mode('standard');
  assert.equal(h.state.doc, original);
  assert.deepEqual(h.lanes()[1], [0]);
  h.el('workVersions').querySelector('[data-version="accentHigh"]').click();
  assert.deepEqual(h.lanes()[1], [3]);
  sample.strength = 'wrong';
  assert.equal(await h.app.openFromText(JSON.stringify(sample), 'copy.rht.json'), undefined);
  assert.deepEqual(h.lanes()[1], [3]);
});

test('working copies are anchored to tile groups, even if the game changes its selected preset later', () => {
  const h = setup();
  h.el('forkVersion').click();
  h.name('Another solution');
  h.pick(0); h.key('k');
  const id = h.state.doc.draftKey.split('.').at(-1);
  flush(h);
  const s = example();
  s.fingering.notes = structuredClone(s.references.accentHigh);
  const next = setup({ session: s, storage: h.storage });
  assert.equal(next.snap().strength, 'high');
  next.el('workVersions').querySelector('[data-version="' + id + '"]').click();
  assert.equal(next.snap().name, 'Another solution');
  assert.deepEqual(next.lanes()[0], [3]);
  next.ctx.confirm = () => false;
  next.el('removeVersion').click();
  assert.equal(next.snap().name, 'Another solution');
  next.ctx.confirm = () => true;
  next.el('removeVersion').click();
  assert.equal(next.el('workVersions').querySelector('[data-version="' + id + '"]'), null);
  assert.ok(![...h.storage.keys()].some(k => k.endsWith('.' + id)));
});

test('a change in another tab while a grade is inactive prompts before overwriting and only reloads that version', () => {
  const h = setup();
  h.mode('accentRegular'); h.pick(0); h.key('k');
  const key = h.state.doc.draftKey;
  h.mode('accentHigh'); h.pick(1); h.key('k');
  const other = setup({ storage: h.storage });
  other.mode('accentRegular'); other.pick(0); other.key('d'); flush(other);
  h.fire('storage', { key, newValue: h.storage.get(key) });
  h.mode('accentRegular');
  assert.ok(hasToast(h, 'draft.otherTab'));
  assert.deepEqual(h.lanes()[0], [3]);
  findToast(h, 'draft.otherTab').buttons[0].click();
  assert.equal(h.snap().strength, 'regular');
  assert.deepEqual(h.lanes()[0], [0]);
  h.mode('accentHigh');
  assert.deepEqual(h.lanes()[1], [3]);
});

test('old and incomplete references do not silently assign a review grade, opt-out and invalid downloads cannot train', async () => {
  const h = setup({ session: undefined });
  assert.equal(h.el('emptyBank').hidden, false);
  assert.equal(h.el('workbar').hidden, true);
  await h.app.openFromText(JSON.stringify(example().fingering), 'ordinary.json');
  h.switch('reviewFull', true);
  assert.equal(h.snap().strength, 'unassigned');
  assert.equal(h.el('workHint').hidden, false);
  assert.equal(h.el('archiveVersion').disabled, true);
  h.el('forkMode').value = 'accentRegular';
  h.el('forkVersion').click();
  assert.equal(h.snap().strength, 'regular');
  assert.equal(h.snap().status, 'draft');
  h.switch('reviewFull', true);
  let file;
  h.app.download = (text, name) => { file = { text, name }; };
  h.el('downloadVersion').click();
  await h.until(() => !!file && !h.el('downloadVersion').disabled);
  assert.match(file.name, /\.rht\.json$/);
  const loaded = JSON.parse(file.text);
  h.el('workLibrary').click();
  await h.until(() => !h.el('bankImport').disabled);
  const sources = [file.text, file.text, 'invalid'].map(text => ({ name: 'copy.json', text: async () => text }));
  h.el('bankFiles').dispatch('change', { target: { files: sources, value: '' } });
  await h.until(() => !h.el('bankExport').disabled);
  assert.equal(h.el('bankRows').querySelectorAll('[data-sample]').length, 1);
  assert.equal(h.el('bankRows').querySelector('[data-sample]').dataset.sample, loaded.id);
  h.el('bankExport').click();
  await h.until(() => file.text instanceof Blob);
  const row = JSON.parse(await file.text.text());
  assert.equal(row.strength, 'regular');
  assert.equal(row.target.length, example().fingering.notes.length);
});

function localDirectory(name = 'Reviews') {
  const files = new Map();
  return {
    name, kind: 'directory', files, queryPermission: async () => 'granted',
    values: async function* () { yield* files.values(); },
    async getDirectoryHandle(path, options) {
      if (!files.has(path) && !options.create) throw Object.assign(new Error(), { name: 'NotFoundError' });
      if (!files.has(path)) files.set(path, localDirectory(path));
      return files.get(path);
    },
    async getFileHandle(path) {
      if (!files.has(path)) {
        let text = '';
        const handle = { name: path, kind: 'file',
          getFile: async () => ({ size: text.length, text: async () => text }),
          createWritable: async () => ({ write: async s => { text = s; }, close: async () => {} }),
        };
        files.set(path, handle);
      }
      return files.get(path);
    },
  };
}

test('the selected corpus directory is independent from game saves and supports nondestructive revisions and weighted JSONL', async () => {
  const dir = localDirectory(), game = localDirectory('Game'), idb = fakeIndexedDb(new Map([['fingerings', game]]));
  const h = setup({ idb, picks: [dir] });
  const archive = async () => {
    h.el('archiveVersion').click();
    await h.until(() => !h.el('archiveVersion').disabled);
  };
  h.name('1'); h.pick(0); h.el('markSelection').click();
  await archive();
  h.name('2'); h.switch('reviewFull', true); await archive();
  h.mode('accentRegular'); h.switch('reviewFull', true); h.switch('reviewExclude', true); await archive();
  h.changeKeys(6); h.switch('reviewFull', true); await archive();
  assert.equal(game.files.size, 0);
  assert.equal(h.pickerCalls.length, 1);
  assert.equal(idb.store.get('training-library'), dir);
  assert.equal(idb.store.get('fingerings'), game);
  const root = dir.files.get('RhythmHint-Corpus');
  assert.equal(root.files.size, 1);
  const songDir = [...root.files.values()][0];
  assert.equal(songDir.files.size, 4);
  const snapshots = await Promise.all([...songDir.files.values()].map(async f => JSON.parse(await (await f.getFile()).text())));
  assert.equal(snapshots[1].parent, snapshots[0].id);
  assert.deepEqual(snapshots.map(x => x.status), ['partial', 'complete', 'draft', 'complete']);
  const next = setup({ idb, picks: [] });
  next.el('workLibrary').click();
  await next.until(() => !next.el('bankExport').disabled);
  const rows = () => next.el('bankRows').querySelectorAll('[data-sample]');
  assert.equal(rows().length, 4);
  assert.equal(rows().filter(r => r.checked).length, 2);
  assert.equal(rows().filter(r => r.disabled).length, 1);
  const choose = next.el('bankRows').querySelector('[data-sample="' + snapshots[0].id + '"]');
  choose.checked = true; choose.dispatch('change');
  let dataset;
  next.app.download = blob => { dataset = blob; };
  next.el('bankExport').click();
  await next.until(() => !!dataset && !next.el('bankExport').disabled);
  const result = (await dataset.text()).trim().split('\n').map(line => JSON.parse(line));
  assert.deepEqual(result.map(row => row.weight).sort(), [0.5, 0.5, 1]);
  assert.equal(result.find(row => row.status === 'partial').target.length, 1);
  next.el('bankKeys').value = '6K'; next.el('bankKeys').dispatch('change');
  assert.equal(rows().length, 1);
  const old = next.state.doc;
  next.pick(1); next.key('d');
  assert.deepEqual(allLanes(old)[1], [2], 'library keyboard input cannot edit the hidden chart');
  next.el('bankRows').querySelector('[data-open-sample]').click();
  await next.until(() => !next.el('bankDialog').open);
  assert.equal(next.state.doc.keys, 6);
  assert.equal(next.snap().parent, snapshots[3].id);
  assert.equal(next.snap().status, 'complete');
});

test('canceling directory selection preserves the working version', async () => {
  const h = setup({ picks: [] });
  h.mode('accentHigh');
  h.pick(1); h.key('k'); h.name('Not lost');
  h.el('archiveVersion').click();
  await h.until(() => !h.el('archiveVersion').disabled);
  assert.equal(h.snap().name, 'Not lost');
  assert.deepEqual(h.lanes()[1], [3]);
  assert.equal(h.snap().parent, null);
  assert.equal(h.state.history.canUndo, true);
});

test('pre-upgrade auto-high work is recovered only on the matching game preset and is left intact', () => {
  const M = require('../model.js'), s = example();
  s.fingering.notes = structuredClone(s.references.accentHigh);
  const original = M.fromSession(s), name = 'rhythmhint.editor.draft.' + s.id;
  new M.History(original).apply(new Map([[1, [[3, 0]]]]));
  const old = JSON.stringify(M.draftOf(original, false));
  const storage = new Map([[name, old]]);
  const h = setup({ session: s, storage });
  assert.equal(h.snap().strength, 'high');
  assert.deepEqual(h.lanes()[1], [3]);
  assert.notEqual(h.state.doc.draftKey, name);
  h.mode('accentRegular');
  assert.deepEqual(h.lanes()[1], [2]);
  assert.equal(storage.get(name), old);
});

test('a full browser cache leaves in-memory versions editable, and closing the page is not silent', () => {
  const h = setup();
  h.setQuota(h.used());
  h.mode('accentRegular'); h.name('Must keep'); h.pick(0); h.key('k');
  h.mode('accentHigh');
  assert.ok(hasToast(h, 'draft.storageFull'));
  let warned = false;
  h.fire('beforeunload', { preventDefault() { warned = true; } });
  assert.equal(warned, true);
  h.mode('accentRegular');
  assert.equal(h.snap().name, 'Must keep');
  assert.deepEqual(h.lanes()[0], [3]);
});

test('optional difference navigation skips approved and edited tiles in this working version only', () => {
  const h = setup();
  h.el('workEdit').click();
  h.switch('onlyPending', true);
  h.el('nextDiff').click();
  h.el('markSelection').click();
  assert.equal(h.state.doc.showReview, true);
  assert.equal(h.state.doc.reviewed.has(1), true);
  h.el('nextDiff').click();
  assert.deepEqual([...h.state.selection], [1]);
  h.key('k');
  assert.equal(h.el('nextDiff').disabled, true);
  h.mode('accentHigh');
  assert.equal(h.el('nextDiff').disabled, false);
  h.el('workEdit').click();
  assert.equal(h.state.doc.showReview, false);
});

test('an unnamed chart can be found by a shared review alias, game metadata remains unchanged', () => {
  const s = example();
  s.fingering.song = s.variants[0].fingering.song = '';
  const h = setup({ session: s });
  assert.equal(h.el('aliasField').hidden, false);
  const original = h.state.doc.fileName;
  h.el('trainingSong').value = 'Long Mix';
  h.el('trainingSong').dispatch('input');
  h.mode('accentRegular'); h.changeKeys(6);
  assert.equal(h.snap().songAlias, 'Long Mix');
  assert.equal(h.snap().fingering.song, '');
  const again = setup({ session: s, storage: h.storage });
  assert.equal(again.snap().songAlias, 'Long Mix');
  assert.equal(again.state.doc.fileName, original);
  assert.equal(again.snap().splitGroup, h.snap().splitGroup);
});

test('multi-key clip selection, comparison and grade switching leave both full-song versions untouched', async () => {
  const h = setup();
  h.el('workEdit').click();
  assert.equal(h.el('clipCard').hidden, true);
  h.pick(0); h.key('k'); // 当前 4K 草稿与游戏的自动参考不同
  const original = h.state.doc;
  h.changeKeys(6);
  assert.equal(h.el('clipCard').hidden, false);
  assert.equal(h.el('clipBody').hidden, true);
  assert.equal(h.state.doc.clipPreview, null);
  h.el('clipToggle').click();
  assert.equal(h.el('clipNextDiff').disabled, true);
  const grade = mode => h.el('clipGrade').querySelector('[data-clip-mode="' + mode + '"]').click();
  grade('accentHigh');
  const doc = h.state.doc;
  assert.equal(doc.clipPreview.preview.size, 2);
  assert.deepEqual([...doc.clipPreview.preview.get(1)], [1]);
  h.switch('clipCompare', false);
  assert.equal(doc.clipPreview.preview, null);
  assert.equal(h.el('clipNextDiff').disabled, false);
  h.switch('clipCompare', true);
  h.el('clipNextDiff').click();
  assert.deepEqual([...h.state.selection], [0, 1]);
  h.el('clipAdd').click();
  assert.equal(h.el('clipNextDiff').disabled, true);
  assert.equal(h.el('clipAdd').disabled, true);
  assert.deepEqual([...doc.reviewed], []);
  assert.equal(h.snap().status, 'draft');
  assert.equal(h.state.history.dirty, false);
  h.switch('reviewFull', true);
  assert.equal(h.snap().clips4K.high.length, 2);
  grade('standard');
  assert.equal(h.el('clipDownload').disabled, true);
  h.pick(2, 11); h.el('clipAdd').click();
  assert.equal(h.snap().clips4K.off.length, 2);
  assert.equal(h.snap().clips4K.high.length, 2);
  h.pick(0); h.el('clipNext').click();
  assert.deepEqual([...h.state.selection], [2]);
  h.el('clipNext').click();
  assert.deepEqual([...h.state.selection], [11]);
  h.el('clipRemove').click();
  assert.deepEqual([...doc.clipPreview.tiles], [3]);
  let file;
  h.app.download = (data, name) => { file = { data, name }; };
  h.el('clipDownload').click();
  await h.until(() => !!file && !h.el('downloadVersion').disabled);
  assert.match(file.name, /4K \[off\] 6K-clips .*\.jsonl$/);
  const row = JSON.parse(await file.data.text());
  assert.deepEqual(row.target, [[3,4,[[2,0],[3,0]]]]);
  h.changeKeys(4);
  assert.equal(h.state.doc, original);
  assert.deepEqual(h.lanes()[0], [3]);
  assert.equal(h.snap().clips4K, undefined);
  assert.equal(h.state.history.canUndo, true);
  h.changeKeys(6);
  grade('accentHigh');
  assert.deepEqual([...doc.clipPreview.tiles], [1,2]);
  h.el('workEdit').click();
  assert.equal(doc.clipPreview, null);
});

test('mixed selections are blocked, changing a confirmed note clears only affected clip labels and survives draft recovery', () => {
  const h = setup();
  h.changeKeys(6); h.el('workEdit').click(); h.el('clipToggle').click();
  h.pick(0, 1, 2); h.el('clipAdd').click();
  h.pick(1); h.key('l');
  assert.ok(hasToast(h, 'clip.changed', 1));
  assert.deepEqual([...h.state.doc.clipPreview.tiles], [1,3]);
  h.pick(0, 1, 2, 3);
  assert.equal(h.el('clipAdd').disabled, true);
  assert.equal(h.el('clipSelection').textContent, h.state.t('clip.outer', 2));
  h.pick(0);
  assert.ok(h.el('clipSelection').textContent.includes(h.state.t('clip.edge')));
  h.ctrl('z');
  assert.deepEqual([...h.state.doc.clipPreview.tiles], [1,3]);
  h.switch('reviewExclude', true);
  assert.equal(h.el('clipDownload').disabled, true);
  flush(h);
  const restored = setup({ storage: h.storage, prefs: undefined });
  restored.changeKeys(6); restored.el('workEdit').click();
  assert.equal(restored.el('clipBody').hidden, false);
  assert.deepEqual([...restored.state.doc.clipPreview.tiles], [1,3]);
  assert.equal(restored.el('clipDownload').disabled, true);
  restored.switch('reviewExclude', false);
  assert.equal(restored.el('clipDownload').disabled, false);
  restored.pick(0, 2); restored.el('clipRemove').click();
  assert.equal(restored.snap().clips4K, undefined);
});

test('a standalone 6K file can be marked manually, restored, and re-exported without a game or a 4K draft', async () => {
  const h = setup({ session: undefined });
  const source = JSON.stringify(example().variants[0].fingering);
  await h.app.openFromText(source, 'six.json');
  h.el('workEdit').click(); h.el('clipToggle').click();
  assert.equal(h.el('clipHint').textContent, h.state.t('clip.manual'));
  assert.equal(h.el('clipNextDiff').disabled, true);
  h.pick(0, 1, 11); h.el('clipAdd').click();
  const sample = h.snap();
  assert.equal(sample.keys, 6);
  assert.equal(sample.status, 'draft');
  assert.equal(sample.clips4K.off.length, 3);
  flush(h);
  const restored = setup({ session: undefined, storage: h.storage });
  await restored.app.openFromText(source, 'six.json');
  assert.equal(restored.snap().clips4K.off.length, 3);
  const h2 = setup({ session: undefined });
  await h2.app.openFromText(JSON.stringify(sample), 'six.rht.json');
  h2.el('workEdit').click(); h2.el('clipToggle').click();
  assert.deepEqual([...h2.state.doc.clipPreview.tiles], [1,2,13]);
  assert.deepEqual(JSON.parse(JSON.stringify(h2.snap().clips4K)), JSON.parse(JSON.stringify(sample.clips4K)));
  h2.el('forkVersion').click();
  assert.equal(h2.snap().clips4K, undefined);
});

test('one archived multi-key version exposes separate 4K clips, with original 4K preferred and no duplicates in JSONL', async () => {
  const dir = localDirectory(), idb = fakeIndexedDb(new Map());
  const h = setup({ idb, picks: [dir] });
  h.el('workEdit').click();
  const save = async () => { h.el('archiveVersion').click(); await h.until(() => !h.el('archiveVersion').disabled); };
  h.pick(5); h.el('markSelection').click();
  await save();
  h.changeKeys(6);
  h.el('clipToggle').click();
  h.pick(0, 2); h.el('clipAdd').click();
  h.el('clipGrade').querySelector('[data-clip-mode="accentRegular"]').click();
  h.pick(11); h.el('clipAdd').click();
  h.switch('reviewFull', true); await save();
  const sub = [...dir.files.get('RhythmHint-Corpus').files.values()][0];
  assert.equal(sub.files.size, 2, 'clips live in the source snapshot');
  const next = setup({ idb, picks: [] });
  next.el('workLibrary').click();
  await next.until(() => !next.el('bankExport').disabled);
  const rows = () => next.el('bankRows').querySelectorAll('[data-sample]');
  assert.equal(rows().length, 4);
  assert.equal(rows().filter(r => r.checked).length, 3);
  assert.equal(rows().find(r => r.dataset.sample.endsWith('~4k-off')).checked, false, 'prefer the 4K partial review');
  next.el('bankKeys').value = '4K'; next.el('bankKeys').dispatch('change');
  assert.equal(rows().length, 3);
  const exportRows = async () => {
    let data;
    next.app.download = blob => { data = blob; };
    next.el('bankExport').click();
    await next.until(() => !!data && !next.el('bankExport').disabled);
    return (await data.text()).trim().split('\n').map(line => JSON.parse(line));
  };
  const recommended = await exportRows();
  assert.deepEqual(recommended.map(r => r.strength).sort(), ['off', 'regular']);
  assert.deepEqual(recommended.find(r => r.strength === 'off').target.map(n => n[0]), [7]);
  assert.deepEqual(recommended.find(r => r.strength === 'regular').target.map(n => n[0]), [13]);
  const extra = rows().find(r => r.dataset.sample.endsWith('~4k-off'));
  extra.checked = true; extra.dispatch('change');
  const all = await exportRows();
  assert.deepEqual(all.map(r => r.weight).sort(), [0.5, 0.5, 1]);
  assert.ok(all.every(r => r.keys === 4 && r.splitGroup === all[0].splitGroup));
  const open = next.el('bankRows').querySelectorAll('[data-open-sample]').find(b => b.dataset.openSample.endsWith('~4k-regular'));
  open.click();
  await next.until(() => !next.el('bankDialog').open);
  assert.equal(next.state.doc.keys, 6);
  assert.deepEqual([...next.state.selection], [11]);
  assert.deepEqual([...next.state.doc.clipPreview.tiles], [13]);
});

test('the training baseline remains available without showing a new reference column by default', () => {
  const h = boot({ session: session() });
  h.frames(2);
  const { state, view } = h.ctx.EditorApp;
  assert.ok(state.doc.refs.standard.size);
  assert.equal(state.show.standard, false);
  assert.ok(!view.geom.references.some(c => c.id === 'standard'));
  const box = h.document.querySelector('[data-show-ref="standard"]');
  box.checked = true;
  box.dispatch('change');
  assert.equal(state.show.standard, true);
});
