const { test } = require('node:test');
const assert = require('node:assert/strict');
const S = require('../songs.js');
const M = require('../model.js');
const Q = require('../questions.js');
const cli = require('../open-review.cjs');
const { boot, session, recentOf, otherLevel, editSingle, allLanes, T, fakeFile } = require('./app-harness.cjs');

const id = '0123456789abcdef0123456789abcdef';
const chart = session().id;
const catalog = data => ({ format: S.FORMAT, ...data });
const entry = (props = {}) => ({ id, keys: 4, song: 'Sample Song', charts: [chart],
  fileName: 'Sample.json', path: 'C:\\Game\\Fingerings\\Sample.json', time: 1200, ...props });
const recent = s => M.parseRecent(recentOf(s));

test('groups by chart across keys, never by title, and searches artist, file paths and key count', () => {
  const current = session();
  const other = otherLevel('10-abcdef', 5);
  other.fingering.song = current.fingering.song;
  const rows = S.collect({ session: current, recent: [...recent(other), ...recent(current)],
    catalogs: [catalog({ files: [entry({ keys: 6, artist: 'Some Artist' })] })] });
  assert.equal(rows.length, 3);
  assert.equal(S.groups(rows).length, 2);
  assert.equal(S.groups(rows, 'GAME/fingerings SOMe').length, 1);
  assert.equal(S.groups(rows, 'sample', '6', 'saved')[0].rows[0].id, id);
  assert.equal(S.groups(rows, '', '8').length, 0);
  assert.equal(S.groups(rows, 'sample', '', 'session').length, 2);
  assert.equal(S.groups(rows, '', '', 'local').length, 0);
});

test('ignores malformed names and unrelated catalogs, including previews without an actual native editor record', () => {
  const previews = recentOf(session());
  Object.assign(previews.items[0], { offline: true, levelPath: 'D:/x.adofai' });
  const archive = catalog({ previews, links: [{ chart, levelPath: 'D:/y.adofai' }], files: [entry({ id: '../data' }), null] });
  const bad = [{ id: '1-a', session: '../1-a.js' }, { id: 'folder', session: 'folder.js' }];
  assert.deepEqual(S.collect({ recent: bad, catalogs: [archive, { files: [entry()] }] }), []);
  const rows = S.collect({ catalogs: [archive, catalog({ levels: [{ levelPath: 'D:\\X.adofai', time: 7 }, { levelPath: 'Z.adofai' }] })] });
  assert.equal(rows.length, 2);
  assert.equal(rows[0].item.offline, true);
  assert.equal(rows[0].item.restored, true);
  assert.equal(rows[1].item, undefined);
  assert.equal(M.librarySessions(null, archive).length, 0);
});

test('archived native levels survive the recent list rolling over, without duplicating live entries', () => {
  const previews = recentOf(session());
  const levelPath = 'D:\\Levels\\Old.adofai';
  Object.assign(previews.items[0], { levelPath, offline: true });
  const archive = catalog({ levels: [{ levelPath, song: 'Old', time: 7 }], previews });
  const live = catalog({ levels: [{ levelPath: 'D:/Levels/old.adofai', song: 'New', time: 9 }] });
  const entry = S.collect({ catalogs: [live, archive] });
  assert.equal(entry.length, 1);
  assert.equal(entry[0].title, 'New');
  assert.equal(entry[0].item.offline, true);
  const previous = S.collect({ catalogs: [catalog({ levels: [] }), archive] });
  assert.equal(previous.length, 1);
  assert.equal(previous[0].title, 'Old');
  assert.equal(previous[0].item.id, entry[0].item.id);
  assert.equal(S.recordId(previous[0]), S.recordId(entry[0]));
});

test('keeps real, inferred and unknown paths distinct, including multiple matching old charts', () => {
  const a = 'C:\\Levels\\Test.adofai', b = 'C:\\Other\\Test.adofai';
  const links = [{ chart, levelPath: a, matched: true }, { chart, levelPath: b, matched: true }];
  const build = links => S.collect({ recent: recent(session()), catalogs: [catalog({ links })] })[0];
  const row = build(links);
  assert.deepEqual(row.matches, [a, b]);
  assert.equal(row.levelPath, '');
  assert.equal(build([{ chart, levelPath: a }]).levelPath, a);
  assert.equal(build([{ chart, levelPath: a }, { chart, levelPath: b }]).levelPath, '');
  const saved = S.collect({ catalogs: [catalog({ files: [entry()], details: [{ id, path: entry().path, draftId: 'file-A', time: 1100 }] })] });
  assert.equal(saved[0].draftId, '');
});

test('drafts keep separate versions, use the original keyboard and never become fake sessions', () => {
  const drafts = [
    { key: chart, time: 40, saved: true }, { key: chart + '.grade.accentHigh', name: 'High' },
    { key: chart + '-6k.branch.x', time: 8 }, { key: 'sample.gone', fileName: 'missing.json', keys: 8, time: 9 },
  ];
  const rows = S.collect({ recent: recent(session()), drafts });
  assert.equal(rows.length, 4);
  assert.equal(S.groups(rows, 'High')[0].rows[0].keys, 4);
  assert.equal(S.groups(rows, '', '6', 'draft')[0].rows[0].base.item.id, chart);
  assert.equal(S.groups(rows, 'missing')[0].rows[0].base, undefined);
  assert.equal(rows.find(row => row.type === 'session').unsaved, false);
});

test('browsing the library does not prune drafts, and a full list alone never discards unsaved edits', () => {
  const storage = new Map(), prefix = 'rhythmhint.editor.draft.';
  for (let i = 0; i < 44; i++) storage.set(prefix + 'old' + i, JSON.stringify({
    lanes: [[1]], saved: i >= 36, time: i + 1, fileName: 'edit-' + i + '.json',
  }));
  const before = [...storage.entries()];
  boot({ storage, session: session(), hash: '#library' });
  for (const [key, raw] of before) assert.equal(storage.get(key), raw);
  boot({ storage, session: session() });
  for (const [key, raw] of before.slice(0, 36)) assert.equal(storage.get(key), raw);
});

test('library startup leaves current session untouched, opens archived sessions and keeps question focus visible', async () => {
  const old = otherLevel('13-aa', 3);
  old.audio = { file: 'recent/expired.ogg', script: 'recent/expired.ogg.js' };
  old.originalAudio = 'file:///D:/Songs/music.ogg';
  const current = session();
  const metadata = catalog({ sessions: recentOf(old, current) });
  const h = boot({ session: current, hash: '#library', recent: recentOf(current), imports: metadata,
    sessions: { [old.id]: { data: old } } });
  const app = h.ctx.EditorApp;
  assert.equal(app.recent.length, 2);
  assert.equal(h.el('songsDialog').open, true);
  assert.ok(!app.state.doc);
  h.el('songSearch').value = old.id;
  h.el('songSearch').dispatch('input');
  h.el('songOpen').click();
  await h.until(() => !h.el('songsDialog').open, 'archived session');
  assert.equal(app.state.doc.sessionId, old.id);
  assert.equal(app.state.doc.audio.file, old.originalAudio);
  h.el('songsBtn').click();
  app.focusQuestions([{ tiles: [1, 4], question: 'What about this?' }]);
  assert.equal(h.el('songsDialog').open, false);
  assert.equal(h.el('questionBar').hidden, false);
  assert.equal(app.state.question.question, 'What about this?');
  assert.equal(app.state.doc.sessionId, old.id);
});

test('native session copies reopen like independent hand files with path, tempo, track and their own drafts', async () => {
  const s = session();
  const saved = entry({ native: true, levelPath: s.levelPath, path: '' });
  const config = { catalog: catalog({ files: [saved] }), chartFiles: { [id]: JSON.stringify(s) }, hash: '#library' };
  const h = boot(config);
  assert.equal(h.el('songPaths').querySelector('code').textContent, s.levelPath);
  h.el('songOpen').click();
  await h.until(() => !h.el('songsDialog').open);
  const doc = h.t.state.doc;
  assert.equal(doc.keys, 4);
  assert.ok(!doc.fromGame);
  assert.equal(doc.path.length, s.path.length);
  assert.equal(doc.beats.length, s.beats.length);
  assert.ok(doc.draftKey.endsWith(M.fileDraftId(doc)));
  editSingle(h, doc.notes[0]);
  h.el('songsBtn').click();
  const edited = allLanes(doc);
  const h2 = boot({ ...config, storage: h.storage });
  h2.el('songSource').value = 'draft';
  h2.el('songSource').dispatch('change');
  assert.equal(h2.el('songOpen').disabled, false);
  h2.el('songOpen').click();
  await h2.until(() => !h2.el('songsDialog').open);
  assert.deepEqual(allLanes(h2.t.state.doc), edited);
});

test('missing scripts and mismatched session IDs keep active edits and display an error', async () => {
  const s = session();
  const h = boot({ session: s, catalog: catalog({ files: [entry()] }) });
  const active = h.t.state.doc;
  assert.ok(active);
  h.el('songsBtn').click();
  h.el('songSource').value = 'saved';
  h.el('songSource').dispatch('change');
  h.el('songOpen').click();
  await h.until(() => h.el('songNotice').textContent);
  assert.equal(h.el('songsDialog').open, true);
  assert.equal(h.t.state.doc, active);
  const old = otherLevel('10-aa', 2);
  const broken = boot({ session: s, hash: '#library', recent: recentOf(old), sessions: { [old.id]: { data: s } } });
  broken.el('songOpen').click();
  await broken.until(() => broken.el('songNotice').textContent);
  assert.ok(!broken.t.state.doc);
});

test('explicit batch import validates files and works in memory when storage is unavailable', async () => {
  const h = boot({ hash: '#library' });
  assert.equal(h.el('songEmpty').hidden, false);
  const text = JSON.stringify(session().fingering);
  h.el('songFiles').dispatch('change', { target: { files: [fakeFile('ok.json', text), fakeFile('bad.json', 'wrong')], value: '' } });
  await h.until(() => h.el('songNotice').textContent);
  assert.ok(h.el('songNotice').textContent.includes(T(h, 'songs.importResult', 1, 1)));
  assert.equal(h.el('songList').querySelectorAll('[data-song]').length, 1);
  h.el('songOpen').click();
  await h.until(() => !h.el('songsDialog').open);
  assert.equal(h.t.state.doc.fileName, 'ok.json');
});

test('AI catalog links use a fixed record and reject paths, mixed selectors and out-of-range requests', async () => {
  const s = session();
  const index = catalog({ files: [entry()] });
  const item = S.collect({ catalogs: [index] })[0];
  const record = S.recordId(item);
  const items = [{ tiles: [2, 4], question: 'Review this' }];
  const request = { v: 1, record, items };
  assert.deepEqual(Q.decode(Q.encode(request)), request);
  assert.ok(!Q.encode(request).includes('Sample.json'));
  for (const bad of ['../chart', id, 'preview-../../x', 'file://C:/x', null]) {
    assert.throws(() => Q.encode({ ...request, record: bad }), /invalid/);
  }
  assert.throws(() => Q.encode({ ...request, session: chart }), /invalid/);
  assert.throws(() => cli.parse(['--record', record, '--tiles', '1-3', '--keys', '8']));
  assert.throws(() => cli.parse(['--catalog', '--file', 'x.json']));
  const h = boot({ session: otherLevel('10-ac', 3), catalog: index, chartFiles: { [id]: JSON.stringify(s.fingering) } });
  const app = h.ctx.EditorApp;
  const original = app.state.doc;
  await app.openQuestionLink(Q.encode({ ...request, items: [{ tiles: [8000, 9000] }] }));
  await app.openQuestionLink(Q.encode({ ...request, record: id + '-9000' }));
  assert.equal(app.state.doc, original);
  await app.openQuestionLink(Q.encode(request));
  assert.equal(app.state.doc.fileName, item.fileName);
  assert.equal(app.state.question.question, 'Review this');
  const opened = app.state.doc;
  await app.openQuestionLink(Q.encode({ ...request, items: [{ tiles: [6, 8], question: 'Follow up' }] }));
  assert.equal(app.state.doc, opened);
  assert.equal(app.state.question.question, 'Follow up');
});

test('CLI reads a chart JSON string as data, preserves native previews and refuses changed or executable payloads', t => {
  const fs = require('node:fs'), path = require('node:path');
  const dir = fs.mkdtempSync(path.join(require('node:os').tmpdir(), 'rhythmhint-library-'));
  const out = path.join(dir, 'catalog');
  fs.mkdirSync(out);
  t.after(() => fs.rmSync(dir, { recursive: true, force: true }));
  fs.writeFileSync(path.join(dir, 'index.html'), '<script src="app-questions.js"></script>');
  const s = session();
  const raw = entry({ native: true, levelPath: s.levelPath, path: '' });
  const index = path.join(out, 'index.js');
  const emit = () => fs.writeFileSync(index, 'window.RHYTHMHINT_LIBRARY = ' + JSON.stringify(catalog({ files: [raw] })) + ';\n');
  emit();
  const payload = path.join(out, id + '.js');
  fs.writeFileSync(payload, 'window.RHYTHMHINT_CHARTS["' + id + '"] = ' + JSON.stringify(JSON.stringify(s)) + ';\n');
  const record = S.recordId(cli.records(dir)[0]);
  const opts = cli.parse(['--record', record, '--tiles', '2-5', '--ask', 'One or two?']);
  const url = new URL(cli.recordLink(dir, opts));
  assert.equal(Q.decode(url.hash).record, record);
  fs.appendFileSync(payload, 'throw Error("not executed")');
  assert.throws(() => cli.recordLink(dir, opts), SyntaxError);
  raw.time++;
  emit();
  assert.throws(() => cli.recordLink(dir, opts), /--catalog/);
});
