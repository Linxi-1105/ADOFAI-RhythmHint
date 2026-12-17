/* 本机对话里的提问。标记属于这次查看，和可编辑的选区、草稿、审核状态分开。 */
(function (App) {
  'use strict';
  const { $, state, player, view, prefs, fmt, toast } = App;
  const Q = window.RhythmQuestions;
  const errors = { invalid: 'ask.invalid', long: 'ask.long', empty: 'ask.empty', missing: 'ask.missing', version: 'ask.version' };
  const message = e => e instanceof Q.QuestionError ? state.t(errors[e.message], e.index + 1) : App.errorText(e);
  let items, ranges, position, preview, activeHash;
  const fileIds = new WeakMap();

  function updateQuestionLoop() {
    if (preview && (state.loop !== preview.loop || !state.loop.on || state.loop.a !== preview.a || state.loop.b !== preview.b)) preview = null;
    $('questionLoop').setAttribute('aria-pressed', String(!!preview));
  }

  function stopPreview() {
    if (!preview) return;
    if (player.playing) App.togglePlay();
    state.loop = preview.before;
    preview = null;
    player.cancelClicks();
    App.renderLoop();
  }

  function togglePreview() {
    if (preview) { stopPreview(); return; }
    const q = state.question;
    if (!q) return;
    if (player.playing) App.togglePlay();
    // 留出起手和收尾，单个音符也能试听。沿用编辑器本身的时钟、音乐偏移、倍速和打拍声。
    const a = q.start - 0.65, b = q.tail + 0.45;
    const loop = { a, b, on: true };
    preview = { a, b, loop, before: state.loop };
    state.loop = loop;
    App.renderLoop();
    App.seek(a);
    App.togglePlay();
  }

  function mark(index) {
    position = index;
    const q = state.question = ranges[index];
    state.selection = new Set();
    for (let id = q.first; id <= q.last; id++) state.selection.add(id);
    $('questionCount').textContent = (index + 1) + ' / ' + ranges.length;
    $('questionPrev').hidden = $('questionNext').hidden = ranges.length === 1;
    $('questionPrev').disabled = index === 0;
    $('questionNext').disabled = index === ranges.length - 1;
    const tiles = '#' + q.tile + (q.tile === q.lastTile ? '' : ' – #' + q.lastTile);
    $('questionRange').textContent = tiles + '   ·   ' + fmt(q.start) + (q.start === q.end ? '' : ' – ' + fmt(q.end));
    $('questionPrompt').textContent = q.question;
    $('questionPrompt').scrollTop = 0;
    $('questionBar').hidden = false;
  }

  function frameQuestion() {
    const q = state.question, geo = view.layout(state);
    const height = Math.max(50, (geo.playY - geo.far) * geo.dir);
    const span = q.to - q.from;
    // 两端留出相邻音符，短片段也能看见怎么接入和接出。超长区间从开头看。
    App.previewZoom(height / Math.max(1.45, span / 0.68, span + 0.55));
    const margin = Math.max(0.05, (height / state.pxPerSec - span) / 2);
    App.seek(q.from - Math.min(0.52, margin));
    q.anchor = state.time;
    q.scale = state.pxPerSec;
  }

  function focus(index) {
    if (!ranges?.[index]) return;
    stopPreview();
    if (player.playing) App.togglePlay();
    mark(index);
    App.resize();
    frameQuestion();
    App.renderInspector();
  }

  // 可由本地工具在已经打开的手序（含手动导入的文件）上调用。先核对所有区间再改变界面。
  function focusQuestions(list) {
    if (!state.doc) throw new Q.QuestionError('missing');
    ranges = Q.resolve(state.doc, list);
    if ($('songsDialog').open) App.closeSongs();
    // 按本次真正圈出的砖重新映射多 K 的分组，不用旧键数的音符下标。
    items = ranges.map(q => ({ tiles: [q.tile, q.lastTile], question: q.question }));
    activeHash = window.location.hash;
    focus(0);
  }

  function remapQuestions() {
    if (!ranges) return;
    try {
      const { anchor, scale } = state.question;
      ranges = Q.resolve(state.doc, items);
      mark(position);
      Object.assign(state.question, { anchor, scale });
    } catch (e) {
      closeQuestions();
      toast(message(e), 'error');
    }
  }

  function closeQuestions() {
    if (!ranges) return;
    stopPreview();
    const q = state.question;
    if (state.selection.size === q.last - q.first + 1 && [...state.selection].every(id => id >= q.first && id <= q.last)) state.selection.clear();
    state.question = null;
    ranges = items = null;
    $('questionBar').hidden = true;
    $('questionPrompt').textContent = '';
    if (activeHash?.startsWith(Q.PREFIX) && window.location.hash === activeHash) {
      // 有些浏览器不允许 file: 改写地址，关闭仍然有效。
      try { window.history.replaceState(null, '', window.location.href.split('#')[0]); } catch {}
    }
    App.previewZoom(prefs.pxPerSec);
    App.renderInspector();
    App.resize();
  }

  async function copyAnswer() {
    const q = state.question;
    if (!q) return;
    const labels = App.shownLabels();
    const keys = state.doc.notes.slice(q.first, q.last + 1).map(note => {
      const names = note.lanes.map(([lane]) => labels[lane]);
      return names.length > 1 ? '[' + names.join('+') + ']' : names[0];
    });
    const text = [$('docTitle').textContent + ' · ' + $('trainingMode').textContent,
      $('questionRange').textContent, q.question, keys.join(' ')].filter(Boolean).join('\n');
    try {
      await navigator.clipboard.writeText(text);
      toast(state.t('ask.copied'), 'ok');
    } catch { toast(state.t('ask.copyFailed'), 'warn'); }
  }

  async function openQuestionLink(hash) {
    const seq = ++App.openSeq;
    try {
      const request = Q.decode(hash);
      if (!request) return;
      if (request.record) {
        const opened = await App.openSongRecord(request.record, request.items, seq);
        if (opened && opened === state.doc) focusQuestions(request.items);
        return;
      }
      if (request.file) {
        // 只读启动器随页嵌入的纯文本，不能在地址里指定本机路径。
        const input = JSON.parse($('questionData')?.textContent || 'null');
        if (input?.id !== request.file || typeof input.text !== 'string' || typeof input.name !== 'string') {
          throw new Q.QuestionError('invalid');
        }
        if (fileIds.get(state.doc) === input.id) { focusQuestions(request.items); return; }
        const doc = await App.openFromText(input.text, input.name);
        if (doc && doc === state.doc) {
          fileIds.set(doc, input.id);
          focusQuestions(request.items);
        }
        else if (!state.doc) $('empty').hidden = false;
        return;
      }
      const same = state.gameSession?.id === request.session;
      let session = same ? state.gameSession : App.session;
      if (session?.id !== request.session) {
        // 只允许从 Mod 的历史索引拿文件名，绝不把链接里的文字当路径或脚本。
        const item = App.recent.find(entry => entry.id === request.session);
        if (!item) throw new Q.QuestionError('missing');
        session = await App.loadRecent(item).catch(() => null);
      }
      if (seq !== App.openSeq) return;
      Q.checkSession(request, session);
      // 同页接着提问时保留未保存的改动、撤销链和工作稿。
      if (!same) App.openSession(session, request.keys);
      else if (request.keys && request.keys !== state.doc.keys) {
        App.switchKeys(request.keys);
        if (state.doc.keys !== request.keys) throw new Q.QuestionError('version');
      }
      if (request.mode && !App.switchMode(request.mode)) throw new Q.QuestionError('version');
      focusQuestions(request.items);
    } catch (e) {
      if (!state.doc) {
        $('empty').hidden = false;
        if (App.recent.length && !App.openPanel) App.togglePanel('history');
      }
      toast(message(e), 'error', null, 15000);
    }
  }

  $('questionPrev').addEventListener('click', () => focus(position - 1));
  $('questionNext').addEventListener('click', () => focus(position + 1));
  $('questionFocus').addEventListener('click', () => focus(position));
  $('questionLoop').addEventListener('click', togglePreview);
  $('questionCopy').addEventListener('click', copyAnswer);
  $('questionClose').addEventListener('click', closeQuestions);
  window.addEventListener('hashchange', () => {
    const hash = window.location.hash;
    if (hash.startsWith(Q.PREFIX)) openQuestionLink(hash);
    else if (ranges) closeQuestions();
  });
  window.addEventListener('resize', () => {
    const q = state.question;
    if (q && !player.playing && state.time === q.anchor && state.pxPerSec === q.scale &&
        state.timeTarget === null && state.zoomTarget === null) frameQuestion();
  });
  Object.assign(App, { openQuestionLink, focusQuestions, closeQuestions, remapQuestions, updateQuestionLoop });
})(window.EditorApp);
