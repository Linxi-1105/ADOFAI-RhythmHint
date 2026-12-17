/* 手序编辑器的入口（最后载入）：显示设置、左边的抽屉（文件面板、快捷键表）、顶栏、关于，最后启动（「开始」）。
 * 界面层的其余部分在 app-*.js，载入顺序和分工见 app-common.js 开头。 */
(function (App) {
  'use strict';

  const { M, I18N, reduceMotion, $, esc, prefs, savePrefs, session, state, view, pickLanguage, applyLanguage, langSelect, toast, errorText, restart, copy } = App;

  // ---------- 显示设置 ----------
  [['vBeats', 'beats'], ['vWave', 'wave'], ['vGaps', 'gaps'], ['vGhost', 'ghost']].forEach(([id, key]) => {
    $(id).checked = state.show[key];
    $(id).addEventListener('change', e => { state.show[key] = e.target.checked; prefs[key] = e.target.checked; savePrefs(); });
  });
  const grid = $('vBeatGrid');
  state.beatGrid = grid.value = Array.from(grid.options).some(o => o.value === prefs.beatGrid) ? prefs.beatGrid : 'auto';
  grid.addEventListener('change', () => {
    state.beatGrid = prefs.beatGrid = grid.value;
    $('vBeats').checked = state.show.beats = prefs.beats = true;
    savePrefs();
  });
  $('vBpm').addEventListener('input', e => {
    if (!view.needsBpm) return;
    view.setBeatMap(Number(e.target.value));
    if (state.selection.size === 2) App.renderInspector({ keepChord: true });
  });
  $('vEvenSpacing').checked = prefs.evenSpacing === true;
  $('vEvenSpacing').addEventListener('change', e => {
    prefs.evenSpacing = e.target.checked;
    savePrefs();
    if (state.selection.size >= 3) App.renderInspector({ keepChord: true });
  });
  // 音符样式：默认和游戏里一样（游戏设置里的横条 / 圆形 / 箭头），这里也能临时换（箭头 2026-12-13 用户加）
  function applyNoteStyle() {
    const doc = state.doc, chosen = prefs.noteStyle;
    state.noteStyle = chosen === 'bar' || chosen === 'round' || chosen === 'arrow' ? chosen
      : doc && doc.arrowNotes ? 'arrow' : doc && doc.roundNotes ? 'round' : 'bar';
    state.round = state.noteStyle === 'round';
  }
  $('vStyle').value = prefs.noteStyle || 'game';
  $('vStyle').addEventListener('change', e => {
    prefs.noteStyle = e.target.value === 'game' ? null : e.target.value;
    savePrefs();
    applyNoteStyle();
  });
  // 音符方向：默认和游戏一致（游戏的下落面板可以改成从下往上，会话里的 notesUpward），这里也能临时换
  function applyNoteDir() {
    const doc = state.doc, chosen = prefs.noteDir;
    state.upward = chosen === 'up' ? true : chosen === 'down' ? false : !!(doc && doc.notesUpward);
  }
  $('vDir').value = prefs.noteDir || 'game';
  $('vDir').addEventListener('change', e => {
    prefs.noteDir = e.target.value === 'game' ? null : e.target.value;
    savePrefs();
    applyNoteDir();
  });
  $('vTrack').checked = prefs.track;
  $('trackCard').hidden = !prefs.track;
  $('vTrack').addEventListener('change', e => {
    prefs.track = e.target.checked;
    savePrefs();
    $('trackCard').hidden = !prefs.track || !state.doc || state.doc.path.length < 2;
    App.resize();
  });
  $('refScale').value = String(prefs.refScale);
  $('refScaleOut').textContent = prefs.refScale + '%';
  $('refScale').addEventListener('input', e => {
    prefs.refScale = Number(e.target.value);
    state.refScale = prefs.refScale / 100;
    $('refScaleOut').textContent = prefs.refScale + '%';
    savePrefs();
  });
  $('refList').addEventListener('change', e => {
    const id = e.target.dataset.showRef;
    if (!state.doc?.refs[id]) return;
    state.show[id] = prefs[id] = e.target.checked;
    state.refStart = 0;
    App.renderTraining();
    savePrefs();
  });
  for (const [button, step] of [['refPrev', -1], ['refNext', 1]]) $(button).addEventListener('click', () => {
    const page = App.view.geom?.refPage;
    if (page) state.refStart = Math.max(0, Math.min(page.total - page.count, page.start + step * page.count));
  });

  // ---------- 抽屉 ----------
  function togglePanel(name) {
    const drawer = $('drawer'), was = App.openPanel;
    App.openPanel = App.openPanel === name ? null : name;
    state.pagePreview = App.openPanel === 'keys';
    document.querySelectorAll('#rail button').forEach(b => b.classList.toggle('on', b.dataset.panel === App.openPanel));
    if (!App.openPanel && was && !reduceMotion) {
      // 关的时候滑出去再藏起来
      drawer.classList.add('closing');
      drawer.addEventListener('animationend', () => { drawer.classList.remove('closing'); if (!App.openPanel) drawer.hidden = true; }, { once: true });
    } else {
      drawer.classList.remove('closing');
      drawer.hidden = !App.openPanel;
      if (App.openPanel && was && was !== App.openPanel) restart(drawer, 'swap');
    }
    document.querySelectorAll('[data-panel-body]').forEach(el => { el.hidden = el.dataset.panelBody !== App.openPanel; });
    if (App.openPanel) $('drawerTitle').textContent = state.t('rail.' + App.openPanel);
    if (App.openPanel === 'file') renderFilePanel();
    if (App.openPanel === 'training' || was === 'training') App.renderTraining();
    if (App.openPanel === 'history') App.renderHistory();
    App.resize();
  }
  document.querySelectorAll('#rail button').forEach(b => b.addEventListener('click', () => togglePanel(b.dataset.panel)));
  $('drawerClose').addEventListener('click', () => togglePanel(App.openPanel));

  function renderFilePanel() {
    const doc = state.doc;
    const meta = doc ? doc.meta : { song: '', artist: '', charter: '', author: '', comment: '' };
    $('fSong').textContent = M.plain(meta.song) || '—';
    $('fArtist').textContent = M.plain(meta.artist) || '—';
    $('fCharter').textContent = M.plain(meta.charter) || '—';
    // 键数：从游戏打开的关卡带着 4K、6K、8K 几种，点一下切换（2026-11-22 用户）；手序文件只有它自己的键数
    const choices = doc ? (doc.keyChoices.length ? doc.keyChoices : [doc.keys]) : [];
    const fixed = choices.length < 2 || !state.gameSession;
    $('fKeys').title = doc ? state.t(fixed ? 'file.keysFixed' : 'file.keysSwitch') : '';
    $('fKeys').innerHTML = choices.length ? App.keyChoicesHtml(choices, k => '<button class="chip' + (k === doc.keys ? ' on' : '') + '" data-keys="' + k + '"'
      + (fixed || k === doc.keys ? ' disabled' : '') + ' aria-pressed="' + (k === doc.keys) + '">' + k + 'K</button>') : '—';
    if (document.activeElement !== $('fAuthor')) $('fAuthor').value = meta.author;
    if (document.activeElement !== $('fComment')) $('fComment').value = meta.comment;
    if (document.activeElement !== $('fName')) $('fName').value = doc ? doc.fileName.replace(/\.json$/i, '') : '';
    const folder = doc && doc.saveFolder ? doc.saveFolder : '…/Mods/RhythmHint/Fingerings';
    const parts = folder.split(/[\\/]/).filter(Boolean);
    $('fFolderName').textContent = parts[parts.length - 1] || folder;
    $('fFolder').textContent = folder;
    $('changeFolder').hidden = !window.showDirectoryPicker || !doc; // 别的浏览器是下载，没有保存位置可换
    if (doc) {
      const s = M.stats(doc);
      const stat = (n, label, hot) => '<div class="stat' + (hot ? ' hot' : '') + '"><b>' + n + '</b><span title="' + esc(label) + '">' + esc(label) + '</span></div>';
      $('fStats').innerHTML = stat(s.notes, state.t('file.statNotes')) + stat(s.changed, state.t('file.statChanged'), s.changed > 0)
        + stat(s.auto, state.t('file.statAuto'));
    } else $('fStats').innerHTML = '';
    const ids = Object.keys(doc?.refs || {});
    $('refsNone').hidden = !!ids.length || !doc;
    $('refList').innerHTML = ids.map(id => {
      const attr = esc(id), title = esc(M.referenceName(id, state.t, doc));
      return '<div class="ref-card" data-ref="' + attr + '"><div class="ref-head"><span class="dot" style="background:' + M.referenceColor(id)
        + '"></span><b title="' + title + '">' + title + '</b><label class="switch"><input type="checkbox" data-show-ref="' + attr
        + '" aria-label="' + esc(state.t('refs.toggle', M.referenceName(id, state.t, doc))) + '"' + (state.show[id] ? ' checked' : '') + '><i></i><span>' + esc(state.t('refs.show'))
        + '</span></label></div><div class="row"><button class="btn" data-apply="' + attr + '" data-scope="selection">' + esc(state.t('refs.applySel'))
        + '</button><button class="btn" data-apply="' + attr + '" data-scope="all">' + esc(state.t('refs.applyAll')) + '</button></div></div>';
    }).join('');
  }
  $('fAuthor').addEventListener('input', e => { if (state.doc) { state.doc.meta.author = e.target.value; markMetaDirty(); } });
  $('fComment').addEventListener('input', e => { if (state.doc) { state.doc.meta.comment = e.target.value; markMetaDirty(); } });
  $('fName').addEventListener('change', e => {
    if (!state.doc) return;
    // 输入框里只写名字，.json 固定显示在框里；控制字符、路径符号、Windows 保留名照建议名一样处理
    const name = M.cleanFileName(e.target.value.trim().replace(/\.json$/i, '')) || M.suggestedFileName(state.doc.meta, state.doc.keys).replace(/\.json$/i, '');
    e.target.value = name;
    if (state.doc.fileName === name + '.json') return;
    state.doc.fileName = name + '.json';
    markMetaDirty(); // 换了名字还没存：游戏里还是原来那个文件。文件名也进草稿，从历史接着改时沿用
  });
  $('fKeys').addEventListener('click', e => {
    const b = e.target.closest('button[data-keys]');
    const keys = b ? Number(b.dataset.keys) : 0;
    if (!keys || !state.doc || keys === state.doc.keys || !state.gameSession) return;
    App.switchKeys(keys);
  });
  function markMetaDirty() { App.metaDirty = true; App.metaEdits++; renderHeader(); App.scheduleDraft(); }
  $('copyFolder').addEventListener('click', e => copy($('fFolder').textContent, e.currentTarget));

  function renderShortcuts() {
    const labels = App.shownLabels();
    const rows = [
      ['keys.play', '<kbd>Space</kbd>'], ['keys.lane', labels.map(k => '<kbd>' + esc(k) + '</kbd>').join('')],
      ['keys.drag', ''], ['keys.shift', '<kbd>←</kbd><kbd>→</kbd>'], ['keys.mirror', '<kbd>M</kbd>'],
      ['keys.copyPaste', '<kbd>Ctrl</kbd><kbd>C</kbd> / <kbd>Ctrl</kbd><kbd>V</kbd>'],
      ['keys.undo', '<kbd>Ctrl</kbd><kbd>Z</kbd> / <kbd>Ctrl</kbd><kbd>Shift</kbd><kbd>Z</kbd>'], ['keys.save', '<kbd>Ctrl</kbd><kbd>S</kbd>'],
      ['keys.home', '<kbd>Home</kbd>'], ['keys.next', '<kbd>N</kbd>'], ['keys.all', '<kbd>Ctrl</kbd><kbd>A</kbd> / <kbd>Esc</kbd>'],
      ['keys.loop', '<kbd>[</kbd><kbd>]</kbd>'], ['keys.scroll', esc(state.t('keys.wheel'))], ['keys.zoom', '<kbd>Ctrl</kbd> + ' + esc(state.t('keys.wheel'))],
      ['keys.pan', esc(state.t('keys.spaceDrag'))], ['keys.box', esc(state.t('keys.emptyDrag'))],
    ];
    $('shortcuts').innerHTML = rows.map(([k, v]) => '<dt>' + esc(state.t(k)) + '</dt><dd>' + v + '</dd>').join('');
  }

  // ---------- 顶栏 ----------
  function renderHeader() {
    const doc = state.doc;
    $('docSource').textContent = doc ? state.t('doc.song') : '';
    $('docTitle').textContent = doc ? [M.plain(doc.meta.artist), M.plain(doc.meta.song) || doc.workAlias].filter(Boolean).join(' – ') || doc.fileName : state.t('doc.untitled');
    $('docDirty').classList.toggle('on', !!(state.history && (state.history.dirty || App.metaDirty)));
    $('undoBtn').disabled = !(state.history && state.history.canUndo);
    $('redoBtn').disabled = !(state.history && state.history.canRedo);
    $('saveBtn').disabled = !doc;
    $('saveAsBtn').disabled = !doc;
    $('exportBtn').disabled = !doc;
    const check = doc ? App.checkList().length : 0;
    $('docCheck').hidden = check === 0;
    $('docCheck').textContent = state.t('doc.check', check);
  }
  $('docCheck').addEventListener('click', () => App.nextCheck());

  // ---------- 关于 ----------
  // 作者、贡献者、仓库、交流群（about.js；和 Mod 设置窗口的「关于」是同一份，about.test.cjs 核对）
  (function renderAbout() {
    const about = window.EditorAbout;
    // 身份（作者 / 贡献者）的文字由 applyLanguage 按 data-i18n 填
    const person = (name, url, role, tone) => '<a class="person" href="' + esc(url) + '" target="_blank" rel="noopener">'
      + '<span class="avatar' + tone + '" aria-hidden="true">' + esc(name.charAt(0).toUpperCase()) + '</span>'
      + '<span class="loc-text"><b>' + esc(name) + '</b><small data-i18n="' + role + '"></small></span>'
      + '<svg class="ext"><use href="#i-external"/></svg></a>';
    $('aboutPeople').innerHTML = person(about.author, about.authorUrl, 'about.author', '')
      + about.contributors.map(c => person(c.name, c.url, 'about.contributor', ' blue')).join('');
    $('aboutRepo').href = about.repo;
    $('aboutRepoText').textContent = about.repo.replace(/^https:\/\/github\.com\//, '');
    $('aboutQq').textContent = about.qq;
    $('copyQq').addEventListener('click', e => copy(about.qq, e.currentTarget));
  })();

  // 别的文件要用的先挂上去：下面启动时就会用到
  Object.assign(App, { applyNoteStyle, applyNoteDir, togglePanel, renderFilePanel, renderShortcuts, renderHeader });

  // ---------- 开始 ----------
  langSelect.value = I18N.LANGUAGES.some(([c]) => c === pickLanguage()) ? pickLanguage() : 'en';
  applyLanguage(langSelect.value);
  $('zoomLabel').textContent = Math.round(state.pxPerSec / 240 * 100) + '%';
  App.zoomSlider.value = String(App.sliderOf(state.pxPerSec));
  document.querySelectorAll('[data-panel-body]').forEach(el => { el.hidden = true; });
  const asking = window.location?.hash?.startsWith(window.RhythmQuestions.PREFIX);
  const library = window.location?.hash === '#library';
  if (asking) {
    App.openQuestionLink(window.location.hash);
  } else if (library) {
    $('empty').hidden = false;
    renderHeader();
    App.showSongs();
  } else if (session) {
    try { App.openSession(session); } catch (e) { toast(state.t('toast.openFailed', errorText(e)), 'error'); $('empty').hidden = false; }
  } else {
    $('empty').hidden = false;
    renderHeader();
    if (App.recent.length) togglePanel('history');
  }
  // 只看曲库或跳转到问题时不清理草稿，列表中的旧进度仍要能打开。
  if (!asking && !library) App.pruneDrafts(false);
  if (!asking && !library && session && !prefs.wayBackTold) {
    prefs.wayBackTold = true;
    savePrefs();
    toast(state.t('history.tip'), '', [[state.t('history.gotIt'), () => {}, true], [state.t('history.show'), () => { if (App.openPanel !== 'history') togglePanel('history'); }]], 30000);
  }
  App.renderInspector();
  renderShortcuts();
  App.resize();
  requestAnimationFrame(App.frame);
})(window.EditorApp);
