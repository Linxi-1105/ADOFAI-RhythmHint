/* 同谱的工作稿。切换只换编辑上下文，播放时钟、音乐、循环和剪贴板都留在这一关。 */
(function (App) {
  'use strict';
  const { M, $, state, view, track, prefs, player, esc, toast, errorText } = App;
  const T = window.RhythmTraining;
  const gradeLabels = { standard: 'lab.off', accentRegular: 'lab.mid', accentHigh: 'lab.high', source: 'lab.original' };
  const statusLabels = { draft: 'lab.draft', partial: 'lab.partial', complete: 'lab.complete' };
  const gradeLabel = mode => state.t(gradeLabels[mode]);
  const statusLabel = status => state.t(statusLabels[status]);
  const aliasKey = id => 'rhythmhint.editor.alias.' + id;
  const modeLabel = (k, mode) => k + 'K' + (k === 4 || mode === 'source' ? ' · ' + gradeLabel(mode) : '');
  let workspace, current, changes = [];
  const applyError = e => toast(state.t('toast.openFailed', errorText(e)), 'error');

  function initialReview(doc, mode) {
    const s = doc.trainingSample;
    return T.review(mode, s && { name: s.name, parent: s.id, full: s.fullReview, exclude: s.excluded,
      marked: s.markedTiles, clips4K: s.clips4K });
  }

  function entry(root, doc, mode, make, id, branch = '') {
    const item = { root, doc, mode, make, id, branch, review: initialReview(doc, mode),
      history: new M.History(doc), metaDirty: false, metaEdits: 0, opened: false };
    root.items.set(id, item);
    return item;
  }

  // 模板和自动参考不随任何编辑改变。打开分享稿时，原稿在独立位置，不能据此猜它是哪个档位。
  function register(doc, make) {
    const sample = doc.trainingSample;
    const mode = sample ? T.modeFor(sample) : T.detect(doc);
    const key = App.DRAFT_PREFIX + (sample ? 'sample.' + sample.id : doc.sessionId || M.fileDraftId(doc));
    const layout = workspace.chartId + '.' + M.hashText(doc.notes.map(n => n.tile + '-' + n.lastTile).join(','));
    const root = { key, layout, items: new Map(), last: new Map(), modes: T.modes(doc), origin: { ...doc.refs },
      base: { ...doc, meta: { ...doc.meta }, notes: doc.notes.map(n => ({ ...n })) } };
    const auto = doc.fromGame && mode !== 'source';
    // 关和现有游戏草稿兼容。中、高各自拥有固定的草稿键，与游戏这次选择哪个档位无关。
    if (auto && mode !== 'standard') {
      doc.legacyGameBase = doc.base;
      doc.legacyGameName = doc.fileName;
      doc.fileName = T.versionName(doc, mode);
      M.remember(doc);
    }
    doc.draftKey = auto && mode !== 'standard' ? key + '.grade.' + mode : key;
    doc.independentDraft = !!sample || doc.draftKey !== key;
    const primary = entry(root, doc, mode, make, sample ? 'sample-' + sample.id : mode);
    root.primary = primary;
    for (const m of root.modes) {
      if (root.items.has(m)) continue;
      const create = () => {
        const d = T.fork(root.base, m);
        if (auto && m === 'standard') { d.fileName = root.base.fileName; M.remember(d); }
        d.draftKey = auto && m === 'standard' ? key : key + '.grade.' + m;
        d.independentDraft = true;
        return d;
      };
      entry(root, create(), m, create, m);
    }
    workspace.roots.set(doc.keys, root);
    loadBranches(root);
    return primary;
  }

  function startWorkspace(doc) {
    const session = doc.fromGame ? state.gameSession : doc.relatedSession;
    const keys = session ? M.sessionVariants(session).map(v => v.keys) : [];
    if (!keys.includes(doc.keys)) keys.push(doc.keys);
    workspace = { session, chartId: T.chartId(doc), keys: keys.sort((a, b) => a - b), roots: new Map(), byKey: new Map() };
    const alias = App.readJson(aliasKey(workspace.chartId));
    workspace.alias = typeof alias === 'string' ? alias.slice(0, 80) : doc.trainingSample?.songAlias || '';
    current = register(doc, state.make);
    current.history = state.history;
    current.opened = true;
    $('workCompare').checked = prefs.compareDrafts !== false;
    rememberActive(current);
    setReferences();
  }

  function rememberActive(item) {
    if (!workspace.alias && item.doc.trainingSample?.songAlias) workspace.alias = item.doc.trainingSample.songAlias;
    workspace.byKey.set(item.doc.keys, item);
    item.root.last.set(item.mode, item);
  }

  function switchKeys(keys) {
    if (!current || current.doc.keys === keys || !workspace.keys.includes(keys)) return;
    try {
      let item = workspace.byKey.get(keys);
      if (!item) {
        const session = workspace.session;
        const make = () => M.fromSession(session, keys);
        const d = make();
        if (d.keys !== keys || T.chartId(d) !== workspace.chartId) throw new Error(state.t('lab.mismatch'));
        item = workspace.roots.get(keys)?.primary || register(d, make);
      }
      if (activate(item) && App.openPanel === 'file') toast(state.t('toast.keys', keys), 'ok', null, 1400);
    } catch (e) { applyError(e); }
  }

  // 同谱的入库稿也可以与正在编辑的其它版本来回切换。不同曲谱或不同多押分组仍走正常打开流程。
  function openVersion(make) {
    if (!current) return null;
    const doc = make();
    const sample = doc.trainingSample;
    if (!sample || sample.chartId !== workspace.chartId || !workspace.keys.includes(doc.keys)) return null;
    let root = workspace.roots.get(doc.keys);
    if (!root && workspace.session) {
      const keyMake = () => M.fromSession(workspace.session, doc.keys);
      const base = keyMake();
      if (!T.sameChart(doc, base)) return null;
      root = register(base, keyMake).root;
    }
    if (!root || !T.sameChart(doc, root.base)) return null;
    const id = 'sample-' + sample.id;
    doc.draftKey = App.DRAFT_PREFIX + 'sample.' + sample.id;
    doc.independentDraft = true;
    M.remember(doc);
    const item = root.items.get(id) || entry(root, doc, T.modeFor(sample), make, id);
    if (item !== current && !activate(item)) throw new Error(state.t('draft.otherTab'));
    return item.doc;
  }

  function activate(item, reload = false) {
    if (!item || item === current && !reload) return false;
    if (!reload && !App.flushDraft()) return false;
    const { doc, history } = item, sameKeys = current.doc.keys === doc.keys;
    const { loop, timeTarget } = state;
    const selection = sameKeys ? new Set(state.selection) : new Set();
    if (!reload) {
      current.metaDirty = App.metaDirty;
      current.metaEdits = App.metaEdits;
    }
    current = item;
    rememberActive(item);
    App.openSeq++;
    state.doc = doc;
    state.history = history;
    state.make = item.make;
    state.source = doc.fromGame ? 'game' : 'file';
    state.gameSession = doc.fromGame ? workspace.session : null;
    state.refStart = 0;
    App.resetView();
    state.selection = selection;
    state.loop = loop;
    state.timeTarget = timeTarget;
    App.metaDirty = item.metaDirty;
    App.metaEdits = item.metaEdits;
    if (!sameKeys) App.remapQuestions();
    setReferences();
    for (const id of Object.keys(doc.refs)) state.show[id] = prefs[id] !== false;
    player.cancelClicks();
    refreshView();
    track.setDoc(doc);
    App.applyNoteStyle();
    App.renderLoop();
    App.renderPlayButton();
    App.renderKeymap();
    App.renderShortcuts();
    App.edited(true);
    App.renderFilePanel();
    if (!item.opened) { item.opened = true; App.restoreDraft(); }
    if (item.stale) { item.stale = false; App.blockDraft(); }
    if (App.openPanel === 'history') App.renderHistory();
    App.resize();
    return true;
  }

  function refreshView() {
    view.setDoc(state.doc);
    $('vBpmField').hidden = !view.needsBpm;
    if (view.needsBpm && $('vBpm').value) view.setBeatMap(Number($('vBpm').value));
  }

  // 未打开的档位只读与原底稿完全匹配的进度，不在后台套用旧谱或改变该档的撤销记录。
  function preview(item) {
    if (item.opened) return item.doc.notes;
    const doc = item.doc, draft = App.readJson(doc.draftKey);
    if (!draft || !M.draftMatches(doc, draft)) return doc.notes;
    const change = M.draftChange(doc, draft);
    return !change || change.missed ? doc.notes : doc.notes.map(n => ({ ...n, lanes: change.get(n.id) || n.lanes }));
  }

  function setReferences() {
    const { root, doc } = current;
    doc.refs = { ...root.origin };
    doc.workRefs = new Set();
    if (doc.keys !== 4 || !$('workCompare').checked) return;
    for (const mode of root.modes) {
      const other = root.last.get(mode) || root.items.get(mode);
      if (!other || other === current || other.mode === current.mode) continue;
      const notes = preview(other);
      if (notes.some(n => !T.equal(n.lanes, root.origin[mode].get(n.tile).lanes))) {
        doc.refs[mode] = T.asMap(notes);
        doc.workRefs.add(mode);
      }
    }
  }

  function trainingDraft(doc) {
    if (current?.doc !== doc) return;
    const { branch, review: r } = current;
    if (!branch && !doc.trainingSample && !r.name && !r.full && !r.exclude && !r.marked.size && !r.parent && !Object.keys(r.clips4K).length &&
        !(doc.independentDraft && state.history.dirty)) return;
    const data = T.reviewJSON(r);
    if (Object.keys(r.clips4K).length) {
      data.clipChart = workspace.chartId;
      data.clipLeft = doc.meta.leftHanded;
      data.clipMode = current.clipMode;
    }
    if (branch) {
      data.branch = branch;
      data.origin = current.root.layout;
      data.seed = doc.notes.map(n => n.orig);
      data.author = doc.opened.author;
      data.comment = doc.opened.comment;
    }
    return data;
  }

  function restoreTraining(doc, data, missed) {
    if (current?.doc !== doc || data.mode !== current.mode || (data.branch || '') !== current.branch) return;
    const r = T.review(current.mode, data);
    const ids = new Set(doc.notes.map(n => n.tile));
    for (const tile of r.marked) if (!ids.has(tile)) r.marked.delete(tile);
    if (missed) { r.full = false; r.exclude = true; }
    if (missed || data.clipChart !== workspace.chartId || data.clipLeft !== doc.meta.leftHanded) r.clips4K = {};
    else if (T.MODES.includes(data.clipMode)) current.clipMode = data.clipMode;
    current.review = r;
  }

  function loadBranches(root) {
    const prefix = root.key + '.branch.';
    try {
      for (let i = 0; i < localStorage.length; i++) {
        const key = localStorage.key(i);
        if (!key?.startsWith(prefix)) continue;
        const d = App.readJson(key), b = d?.training;
        if (!b || !/^[a-z0-9-]{6,96}$/i.test(b.branch) || key !== prefix + b.branch ||
            b.origin !== root.layout || d.signature !== root.base.signature || d.leftHanded !== root.base.meta.leftHanded ||
            !T.MODES.includes(b.mode) || (root.base.keys !== 4 && b.mode !== 'standard') || !Array.isArray(b.seed)) continue;
        try {
          const make = () => {
            const doc = T.fork(root.base, b.mode, b.branch.slice(-6), b.seed);
            doc.meta.author = typeof b.author === 'string' ? b.author : doc.meta.author;
            doc.meta.comment = typeof b.comment === 'string' ? b.comment : doc.meta.comment;
            doc.independentDraft = true;
            doc.draftKey = key;
            M.remember(doc);
            return doc;
          };
          const doc = make();
          if (!M.draftMatches(doc, d)) continue;
          const item = entry(root, doc, b.mode, make, b.branch, b.branch);
          item.review = T.review(b.mode, b);
        } catch (e) { console.warn('RhythmHint: skipped incompatible version', e); }
      }
    } catch (e) { console.warn('RhythmHint: cannot read versions', e); }
  }

  function forkVersion() {
    const { root, doc, review } = current;
    const mode = $('forkMode').value;
    if (!T.MODES.includes(mode) || (doc.keys !== 4 && mode !== 'standard')) return;
    const branch = T.uuid(), seed = doc.notes.map(n => n.lanes);
    const base = { ...root.base, meta: { ...doc.meta } };
    const make = () => {
      const result = T.fork(base, mode, branch.slice(-6), seed);
      result.draftKey = root.key + '.branch.' + branch;
      result.independentDraft = true;
      return result;
    };
    try {
      const item = entry(root, make(), mode, make, branch, branch);
      item.review.name = state.t('lab.copyName', review.name || modeLabel(doc.keys, current.mode), branch.slice(-4)).slice(0, 48);
      item.review.parent = review.parent;
      if (!activate(item)) { root.items.delete(branch); return; }
      App.writeDraft();
      $('trainingName').focus();
      $('trainingName').select?.();
    } catch (e) { applyError(e); }
  }

  function removeVersion() {
    const item = current;
    if (!item?.branch || !window.confirm(state.t('lab.removeAsk', item.review.name || item.branch.slice(-6)))) return;
    const { root, mode } = item;
    if (!activate(root.items.get(mode) || root.primary)) return;
    root.items.delete(item.id);
    if (root.last.get(mode) === item) root.last.delete(mode);
    App.removeKey(item.doc.draftKey);
    setReferences();
    refreshView();
    renderTraining();
    App.renderFilePanel();
    App.renderInspector();
  }

  function renderReviewSelection() {
    App.renderClipSelection();
    const active = !!current && !current.review.full && !!state.selection.size;
    $('markSelection').disabled = !active;
    $('unmarkSelection').disabled = !active || ![...state.selection].some(id => current.review.marked.has(current.doc.notes[id]?.tile));
    if (active) {
      const n = [...state.selection].filter(id => current.review.marked.has(current.doc.notes[id]?.tile)).length;
      $('markSelection').textContent = n ? state.t('lab.marked', n, state.selection.size) : state.t('lab.mark');
    } else $('markSelection').textContent = state.t('lab.mark');
  }

  function trainingChanged(reset) {
    if (current?.doc !== state.doc) return;
    App.checkClips(current, workspace);
    if (!reset && current.step !== state.history.current && current.review.full) {
      current.review.full = false;
      toast(state.t('lab.recheck'), 'warn');
    }
    current.step = state.history.current;
    renderTraining();
  }

  function renderTraining() {
    $('trainingEmpty').hidden = $('emptyBank').hidden = !!current;
    $('trainingFields').hidden = !current;
    $('workbar').hidden = !current;
    $('workCompareRow').hidden = $('workCompareTip').hidden = !current || current.doc.keys !== 4 || current.root.modes.length < 2;
    if (!current) return;
    const { doc, root, review: r, mode } = current, { t } = state, k = doc.keys;
    const progress = T.progress(doc, r);
    const label = statusLabel(progress.status);
    const name = r.name || (current.branch ? current.branch.slice(-6) : t('rail.training'));
    const modes = k === 4 ? root.modes : [];
    const diff = T.differences(doc, modes);
    const active = modes.filter(m => state.show[m]);
    const visible = active.length === modes.length ? diff.list : T.differences(doc, active).list;
    doc.reviewed = new Set(progress.labels);
    doc.showReview = App.openPanel === 'training';
    $('onlyPendingRow').hidden = !modes.length;
    $('onlyPending').checked = !!prefs.skipReviewed;
    changes = prefs.skipReviewed ? visible.filter(i => !doc.reviewed.has(doc.notes[i].tile)) : visible;
    const pressed = on => ' aria-pressed="' + on + '"' + (on ? ' class="on"' : '');
    $('workKeys').innerHTML = App.keyChoicesHtml(workspace.keys, n =>
      '<button data-work-key="' + n + '"' + pressed(n === k) + '>' + n + 'K</button>');
    const options = modes.slice();
    if (root.primary.mode === 'source' && k === 4) options.unshift('source');
    for (const m of T.MODES) {
      if (k === 4 && !options.includes(m) && [...root.items.values()].some(item => item.mode === m)) options.push(m);
    }
    $('workModes').hidden = !options.length;
    $('workModes').innerHTML = options.length ? '<span class="grade-name">' + esc(t('lab.grade')) + '</span>' + App.experimentalTag() + options.map(m => {
      const count = diff.counts[m];
      const n = count == null ? '' : '<small>Δ' + count + '</small>';
      const title = count == null ? gradeLabel(m) : t('lab.diffHint', M.referenceName(m, t, doc), count);
      return '<button data-mode="' + m + '"' + pressed(m === mode) + ' title="' + esc(title) + '">'
        + '<i style="background:' + M.referenceColor(m) + '"></i>' + esc(gradeLabel(m)) + n + '</button>';
    }).join('') : '';
    $('workHint').hidden = k === 4 && modes.length === 3;
    const multi = doc.refs.classicRolls || doc.refs.pulseRolls ? M.referenceName('standard', t, doc) : t('lab.multi');
    $('workHint').textContent = k === 4 ? t('lab.noRefs') : mode === 'source' ? t('lab.original') : multi;
    $('workDiff').hidden = !modes.length;
    $('diffCount').textContent = t(prefs.skipReviewed ? 'lab.pending' : 'lab.changes', changes.length);
    for (const id of ['prevDiff', 'diffCount', 'nextDiff']) $(id).disabled = !changes.length;
    $('workName').textContent = name;
    $('workProgress').textContent = label + ' · ' + progress.labels.length + '/' + doc.notes.length;
    doc.workLabel = k === 4 ? gradeLabel(mode) : k + 'K';
    $('workProgress').dataset.status = $('trainingStatus').dataset.status = progress.status;
    $('workEdit').title = t('rail.training') + ' · ' + name;
    $('trainingMode').textContent = modeLabel(k, mode);
    $('trainingStatus').textContent = label;
    $('reviewFill').style.width = (100 * progress.labels.length / doc.notes.length) + '%';
    $('trainingCount').textContent = t('lab.count', progress.labels.length, doc.notes.length, progress.edited.length);
    $('aliasField').hidden = !!M.plain(doc.meta.song);
    doc.workAlias = $('aliasField').hidden ? '' : workspace.alias.trim();
    if ($('trainingSong').value !== workspace.alias) $('trainingSong').value = workspace.alias;
    $('trainingSong').placeholder = 'N° ' + doc.hits.length;
    if ($('trainingName').value !== r.name) $('trainingName').value = r.name;
    $('reviewFull').checked = r.full;
    $('reviewExclude').checked = r.exclude;
    $('trainingRule').textContent = t(k === 4 && mode === 'source' ? 'lab.needGrade' : 'lab.rule');
    const select = $('forkMode');
    const targets = k === 4 ? T.MODES : ['standard'];
    select.innerHTML = targets.map(m => '<option value="' + m + '">' + esc(modeLabel(k, m)) + '</option>').join('');
    select.value = current.forkTarget || (mode === 'source' ? 'standard' : mode);
    select.disabled = targets.length === 1;
    $('removeVersion').hidden = !current.branch;
    $('workVersions').innerHTML = [...root.items.values()].map(item => {
      const title = item.review.name || (item.doc.trainingSample ? t('bank.savedCopy') + ' · ' + item.id.slice(-6) : item.branch ? item.branch.slice(-6) : t('lab.default'));
      return '<button class="version-item' + (item === current ? ' active' : '') + '" data-version="' + item.id
        + '" aria-pressed="' + (item === current) + '"><b>' + esc(modeLabel(k, item.mode)) + '</b><span title="' + esc(title) + '">'
        + esc(title) + '</span></button>';
    }).join('');
    App.renderClips(current, workspace);
    renderReviewSelection();
  }

  function updateReview() {
    renderTraining();
    App.scheduleDraft();
  }

  function mark(add) {
    if (!current || current.review.full) return;
    for (const id of state.selection) current.review.marked[add ? 'add' : 'delete'](current.doc.notes[id].tile);
    updateReview();
  }

  function moveDiff(step) {
    if (!changes.length) return;
    const list = step === 1 ? changes : changes.slice().reverse();
    const from = state.selection.size === 1 ? [...state.selection][0] : null;
    const id = list.find(i => step * (from == null ? current.doc.notes[i].time - state.time : i - from) > 0) ?? list[0];
    state.selection = new Set([id]);
    App.seek(current.doc.notes[id].time - 0.6);
    App.renderInspector();
  }

  function snapshot() {
    const { doc, root, review } = current;
    return T.validate(T.capture(doc, review, root.origin, doc.modVersion || workspace.session?.modVersion || doc.trainingSample?.modVersion));
  }

  $('workKeys').addEventListener('click', e => switchKeys(Number(e.target.closest('[data-work-key]')?.dataset.workKey)));
  function openDraftVersion(key) {
    if (!current) return false;
    const item = [...current.root.items.values()].find(i => i.doc.draftKey === key);
    return !!item && (current === item || activate(item));
  }
  function switchMode(m) {
    if (!m || !current) return false;
    const item = current.root.last.get(m) || current.root.items.get(m) || [...current.root.items.values()].find(i => i.mode === m);
    return current === item || activate(item);
  }
  $('workModes').addEventListener('click', e => switchMode(e.target.closest('[data-mode]')?.dataset.mode));
  $('workVersions').addEventListener('click', e => activate(current.root.items.get(e.target.closest('[data-version]')?.dataset.version)));
  $('workEdit').addEventListener('click', () => App.togglePanel('training'));
  $('workRefs').addEventListener('click', () => App.togglePanel('refs'));
  $('workCompare').addEventListener('change', () => {
    prefs.compareDrafts = $('workCompare').checked;
    App.savePrefs();
    if (!current) return;
    setReferences();
    refreshView();
    renderTraining();
    App.renderFilePanel();
    App.renderInspector();
  });
  $('prevDiff').addEventListener('click', () => moveDiff(-1));
  $('onlyPending').addEventListener('change', e => {
    prefs.skipReviewed = e.target.checked;
    App.savePrefs();
    renderTraining();
  });
  $('nextDiff').addEventListener('click', () => moveDiff(1));
  $('diffCount').addEventListener('click', () => moveDiff(1));
  $('forkMode').addEventListener('change', e => { current.forkTarget = e.target.value; });
  $('forkVersion').addEventListener('click', forkVersion);
  $('removeVersion').addEventListener('click', removeVersion);
  $('trainingName').addEventListener('input', e => { current.review.name = e.target.value.slice(0, 48); updateReview(); });
  $('trainingSong').addEventListener('input', e => {
    workspace.alias = e.target.value.slice(0, 80);
    current.doc.workAlias = workspace.alias.trim();
    App.writeText(aliasKey(workspace.chartId), JSON.stringify(workspace.alias));
    // 曲库用游戏指纹分组，训练谱用含轨形的指纹。只记一次关联，别名仍随原来的训练谱保存。
    const source = current.doc.sessionId || current.doc.meta.charts?.[0];
    const chart = window.RhythmSongs.chartId(source);
    if (chart) App.writeText('rhythmhint.editor.song-id.' + chart, JSON.stringify(workspace.chartId));
    App.renderHeader();
  });
  $('markSelection').addEventListener('click', () => mark(true));
  $('unmarkSelection').addEventListener('click', () => mark(false));
  $('reviewFull').addEventListener('change', e => { current.review.full = e.target.checked; updateReview(); });
  $('reviewExclude').addEventListener('change', e => { current.review.exclude = e.target.checked; updateReview(); });
  $('loadSample').addEventListener('click', () => App.askOpen());

  function invalidateVersion(key) {
    if (!workspace) return;
    for (const root of workspace.roots.values()) for (const item of root.items.values()) {
      if (item !== current && item.opened && item.doc.draftKey === key) item.stale = true;
    }
  }
  function draftResult(doc, ok) { if (current?.doc === doc) current.unsaved = !ok; }
  function archived(doc, id) {
    if (doc !== current?.doc) return;
    current.review.parent = id;
    App.scheduleDraft();
  }
  function pendingVersions() {
    if (workspace) for (const root of workspace.roots.values()) {
      for (const item of root.items.values()) if (item.unsaved) return true;
    }
    return false;
  }
  function reloadVersion() {
    const doc = current.make();
    doc.draftKey = current.doc.draftKey;
    doc.independentDraft = current.doc.independentDraft;
    doc.fileName = current.doc.opened.fileName;
    M.remember(doc);
    Object.assign(current, { doc, history: new M.History(doc), review: initialReview(doc, current.mode),
      opened: false, unsaved: false, metaDirty: false, metaEdits: 0 });
    activate(current, true);
  }
  function clearTraining(doc) { if (current?.doc === doc) current.review = initialReview(doc, current.mode); }
  Object.assign(App, { startWorkspace, switchKeys, switchMode, openDraftVersion, openVersion, reloadVersion, pendingVersions, renderTraining, renderReviewSelection, trainingChanged,
    trainingDraft, restoreTraining, clearTraining, invalidateVersion, draftResult, archived, snapshot, statusLabel, modeLabel, gradeLabel });
})(window.EditorApp);
