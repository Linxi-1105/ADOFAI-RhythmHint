// 打开别人分享的手序文件（2026-12-12 玩家反馈：编辑器导入不了群里分享的手序）。在假页面里跑界面层原文（tests/app-harness.cjs）。
//   游戏装在 Program Files 时，打开的文件不知道要存进文档里的中转文件夹，存不进游戏；同一关的文件打开后音乐、轨道、节拍线都没了。
// 运行：node --test src/RhythmHint.Editor/tests/
const { test } = require('node:test');
const assert = require('node:assert/strict');
const { boot, fakeDir, fakeIndexedDb, session, lanesOf, otherLevel, recentOf, T, hasToast } = require('./app-harness.cjs');

const INBOX = 'C:\\Users\\Player\\Documents\\RhythmHint\\Fingerings';

/** 游戏装在浏览器不让写的地方（Program Files）时导出的这一关：存进文档里的中转文件夹。 */
function protectedGame(s = session()) {
  s.saveFolder = INBOX;
  s.saveStartIn = 'documents';
  return s;
}
/** 给这一关带上音乐（历史里另存的那份）。 */
function withMusic(s, name) {
  s.audio = { file: 'recent/' + name + '.ogg', script: '', offset: 0.5, pitch: 1, calibration: 0, peaksPerSecond: 0, peaks: '' };
  return s;
}
/** 别人做的这一关的手序：作者 Friend，键位整体左右镜像。 */
function friendFile(s = session()) {
  const f = JSON.parse(JSON.stringify(s.fingering));
  f.author = 'Friend';
  f.notes = f.notes.map(n => [n[0], n[1], n[2].map(l => [f.keys - 1 - l[0], l[1]])]);
  return f;
}
const text = f => JSON.stringify(f);
const opened = h => h.until(() => hasToast(h, 'toast.opened', h.t.state.doc && h.t.state.doc.opened.fileName), 'the file to open');

test('a shared file opened while the game is under Program Files is saved through the documents folder', async () => {
  // 复现：打开的文件没有 saveStartIn，按游戏的手序文件夹去存；记住的是中转文件夹，于是让玩家去选 Program Files 下的文件夹，浏览器不让选
  const inbox = fakeDir('Fingerings');
  const idb = fakeIndexedDb(new Map([['fingerings-inbox', inbox]]));
  const h = boot({ session: protectedGame(), idb, picks: [] });
  h.frames(2);
  h.openFile('Friend - Sample Song.json', text(friendFile()));
  await opened(h);
  assert.equal(h.t.state.doc.saveStartIn, 'documents');
  assert.equal(h.t.state.doc.saveFolder, INBOX);
  assert.equal(h.el('fFolder').textContent, INBOX, 'the file panel shows where it goes');
  h.key('s', { ctrlKey: true });
  await h.until(() => inbox.files.size === 1, 'saving into the documents folder');
  assert.ok(inbox.files.has('Friend - Sample Song.json'));
  assert.equal(JSON.parse(inbox.files.get('Friend - Sample Song.json')).author, 'Friend');
  assert.equal(h.pickerCalls.length, 0, 'no folder to choose');
  assert.ok(h.el('modal').hidden);
});

test('a shared file for the level that is open keeps its music, track, beat lines and references', async () => {
  const s = withMusic(session(), '16-5cea7782a36abca967cf2ecf-song');
  const h = boot({ session: s });
  h.frames(2);
  const game = h.t.state.doc;
  const friend = friendFile(s);
  h.openFile('Friend - Sample Song.json', text(friend));
  await opened(h);
  const doc = h.t.state.doc;
  assert.notEqual(doc, game);
  assert.equal(doc.meta.author, 'Friend');
  assert.deepEqual(Array.from(doc.notes, lanesOf), friend.notes.map(n => n[2].map(l => l[0]).sort((a, b) => a - b)), 'the keys are the friend\'s');
  assert.equal(doc.audio.file, s.audio.file);
  assert.equal(h.audio.loads.at(-1).url.replace(/\?.*$/, ''), s.audio.file, 'the music is loaded again');
  assert.equal(doc.path.length, game.path.length);
  assert.equal(doc.beats.length, game.beats.length);
  assert.equal(doc.refs.standard.size, game.refs.standard.size);
  assert.equal(h.el('trackCard').hidden, false, 'the track preview stays');
  assert.equal(doc.sessionId, '', 'its draft is kept apart from the level\'s own');
  assert.ok(h.el('fKeys').querySelector('button[data-keys="4"]').disabled, 'a file has one key count');

  // 再打开一份：照样认得这一关（打开文件后 gameSession 已经清掉）
  h.openFile('Friend 2.json', text(Object.assign(friendFile(s), { author: 'Friend 2' })));
  await h.until(() => h.t.state.doc.meta.author === 'Friend 2', 'the second file');
  assert.equal(h.t.state.doc.audio.file, s.audio.file);
});

test('a shared file for a level in history opens with that level\'s music', async () => {
  const current = session(), other = withMusic(otherLevel('16-abcdef', 0.5), '16-abcdef-song');
  other.fingering.charts = [other.id];
  const h = boot({ session: current, recent: recentOf(current, other), sessions: { [other.id]: { data: other, delay: 5 } } });
  h.frames(2);
  h.openFile('Friend - Other.json', text(friendFile(other)));
  await opened(h);
  const doc = h.t.state.doc;
  assert.equal(doc.meta.song, other.fingering.song);
  assert.equal(doc.audio.file, other.audio.file);
  assert.equal(doc.path.length, other.path.length);
  assert.equal(doc.meta.author, 'Friend');
});

test('a shared file for a level the editor does not have opens on its own and still saves to the game', async () => {
  const unknown = otherLevel('16-fedcba', 2);
  const inbox = fakeDir('Fingerings');
  const h = boot({ session: protectedGame(), idb: fakeIndexedDb(new Map([['fingerings-inbox', inbox]])), picks: [] });
  h.frames(2);
  h.openFile('Unknown.json', text(friendFile(unknown)));
  await opened(h);
  const doc = h.t.state.doc;
  assert.equal(doc.audio, null);
  assert.equal(doc.path.length, 0);
  assert.equal(doc.beats.length, 0);
  assert.equal(doc.saveStartIn, 'documents');
  h.key('s', { ctrlKey: true });
  await h.until(() => inbox.files.size === 1, 'saving into the documents folder');
  assert.equal(h.pickerCalls.length, 0);
});

test('a shared file opened with no game export at all asks for the game folder as before', async () => {
  const dir = fakeDir('Fingerings');
  const h = boot({ idb: fakeIndexedDb(), picks: [dir] });
  h.frames(2);
  h.openFile('Friend - Sample Song.json', text(friendFile()));
  await opened(h);
  assert.equal(h.t.state.doc.saveStartIn, '');
  h.key('s', { ctrlKey: true });
  await h.until(() => !h.el('modal').hidden, 'asking for the folder');
  assert.equal(h.el('modalBody').textContent, T(h, 'save.pickBody'));
  h.el('modalOk').click();
  await h.until(() => dir.files.size === 1, 'saving into the chosen folder');
});
