/* 在多键工作稿上明确圈出 4K 可打的片段。不激活或改写 4K 工作稿。 */
(function (App) {
  'use strict';
  const { $, state, esc, toast, prefs, savePrefs } = App;
  const T = window.RhythmTraining;
  let active = null, expanded = prefs.clipOpen === true;
  const strength = mode => T.grade(4, mode);
  const issueText = (error, tile) => state.t(error === 'outer' ? 'clip.outer' : 'clip.group', tile);
  function reference(doc, workspace) {
    if (workspace.four === undefined) {
      try { workspace.four = T.fourKeyReference(doc, workspace.session); }
      catch { workspace.four = null; } // 损坏的 4K 会话不影响多键稿
    }
    return workspace.four?.leftHanded === doc.meta.leftHanded ? workspace.four : null;
  }

  function checkClips(item, workspace) {
    const { doc, review } = item;
    if (!Object.keys(review.clips4K).length) return;
    try {
      const count = T.reconcileClips(doc, review.clips4K, reference(doc, workspace));
      if (count) toast(state.t('clip.changed', count), 'warn');
    } catch {
      review.clips4K = {};
      toast(state.t('bank.invalid'), 'warn');
    }
  }

  function renderClips(item, workspace) {
    const { doc, review } = item, { t } = state;
    active = null;
    doc.clipPreview = null;
    $('clipCard').hidden = ![6, 8].includes(doc.keys);
    if ($('clipCard').hidden || !doc.showReview) return;
    $('clipToggle').setAttribute('aria-expanded', String(expanded));
    $('clipBody').hidden = !expanded;
    if (!expanded) {
      const total = Object.values(review.clips4K).reduce((sum, rows) => sum + rows.length, 0);
      $('clipCount').textContent = total ? t('clip.total', total) : '';
      return;
    }
    const four = reference(doc, workspace);
    const mode = item.clipMode ||= T.MODES.find(m => review.clips4K[strength(m)]?.length) || 'standard';
    const grade = strength(mode);
    const tiles = new Set((review.clips4K[grade] || []).map(row => row[0]));
    const preview = new Map(), diff = new Set();
    // 只显示分组一致、无需移动外指的差异。紫色框和右缘标记都只是画布提示。
    if (four?.refs[mode]) for (const n of doc.notes) {
      const result = T.inspectClip(doc, n, four, mode);
      if (!result.different) continue;
      preview.set(n.tile, result.reference.map(([l]) => l + (doc.keys - 4) / 2));
      if (!tiles.has(n.tile)) diff.add(n.tile);
    }
    const compare = prefs.clipCompare !== false;
    $('clipCompareRow').hidden = !four?.refs[mode];
    $('clipCompare').checked = compare;
    doc.clipPreview = { tiles, preview: compare ? preview : null };
    const ranges = T.clipRanges(doc.notes, tiles), pending = T.clipRanges(doc.notes, diff);
    active = { item, four, mode, grade, tiles, ranges, pending };
    $('clipGrade').innerHTML = T.MODES.map(m => {
      const count = review.clips4K[strength(m)]?.length || 0;
      return '<button data-clip-mode="' + m + '" aria-pressed="' + (mode === m) + '">' + esc(App.gradeLabel(m))
        + (count ? '<small>' + count + '</small>' : '') + '</button>';
    }).join('');
    $('clipCount').textContent = t('clip.count', ranges.length, tiles.size);
    $('clipNextDiff').textContent = t('clip.diff', pending.length);
    $('clipNextDiff').disabled = !pending.length;
    $('clipNext').disabled = !ranges.length;
    $('clipHint').textContent = t(!four?.refs[mode] ? 'clip.manual' : compare ? 'clip.hint' : 'clip.noPreview');
    $('clipDownload').disabled = review.exclude || !tiles.size;
  }

  function renderClipSelection() {
    if (!active || active.item.doc !== state.doc) return;
    const { four, mode, tiles, item } = active, { doc, t, selection } = state;
    let selected = 0, changed = 0, issue = '', boundary = false;
    for (const id of selection) {
      const n = doc.notes[id];
      if (!n) continue;
      if (tiles.has(n.tile)) selected++;
      const result = T.inspectClip(doc, n, four, mode);
      if (!issue && result.error) issue = issueText(result.error, n.tile);
      if (result.different) changed++;
      for (const j of [id - 1, id + 1]) {
        const next = doc.notes[j];
        if (next && !selection.has(j) && !T.centralLanes(doc.keys, next.lanes)) boundary = true;
      }
    }
    $('clipAdd').disabled = !!issue || selected === selection.size;
    $('clipRemove').disabled = !selected;
    const help = !selection.size ? t('clip.empty') : t('clip.selected', selection.size, selected)
      + (four?.refs[mode] ? ' · ' + t('clip.different', changed) : '') + (boundary ? ' · ' + t('clip.edge') : '');
    $('clipSelection').textContent = issue || (item.review.exclude ? t('clip.excluded') : help);
    $('clipSelection').dataset.warn = String(!!issue || item.review.exclude || boundary);
  }

  function collect(add) {
    if (!active || active.item.doc !== state.doc || !state.selection.size) return;
    const { item, mode, four } = active;
    const issue = T.editClips(item.doc, item.review, state.selection, mode, four, add);
    if (issue) { toast(issueText(issue.error, issue.tile), 'warn'); return; }
    App.renderTraining();
    App.scheduleDraft();
  }

  function move(ranges, first = false) {
    if (!ranges?.length || !active || active.item.doc !== state.doc) return;
    const { doc, selection } = state;
    let from = -1;
    for (const id of selection) if (id > from) from = id;
    const range = first ? ranges[0] : ranges.find(r => from >= 0 ? r.first > from : doc.notes[r.last].time >= state.time) || ranges[0];
    state.selection = new Set();
    for (let i = range.first; i <= range.last; i++) state.selection.add(i);
    App.seek(doc.notes[range.first].time - 0.6);
    App.renderInspector();
  }

  function showClipGrade(mode, locate) {
    if (locate && !active) { expanded = true; App.renderTraining(); }
    if (!active || !T.MODES.includes(mode)) return;
    active.item.clipMode = mode;
    App.renderTraining();
    if (locate) {
      move(active.ranges, true);
      $('clipCard').scrollIntoView?.({ block: 'nearest' });
    }
  }

  $('clipToggle').addEventListener('click', () => {
    expanded = !expanded;
    prefs.clipOpen = expanded;
    savePrefs();
    App.renderTraining();
    if (expanded) $('clipCard').scrollIntoView?.({ block: 'nearest' });
  });
  $('clipGrade').addEventListener('click', e => showClipGrade(e.target.closest('[data-clip-mode]')?.dataset.clipMode));
  $('clipCompare').addEventListener('change', e => {
    prefs.clipCompare = e.target.checked;
    savePrefs();
    App.renderTraining();
  });
  $('clipAdd').addEventListener('click', () => collect(true));
  $('clipRemove').addEventListener('click', () => collect(false));
  $('clipNext').addEventListener('click', () => move(active?.ranges));
  $('clipNextDiff').addEventListener('click', () => move(active?.pending));
  $('clipDownload').addEventListener('click', () => {
    if (!active || active.item.doc !== state.doc || !active.tiles.size || active.item.review.exclude) return;
    App.downloadClips(active.grade);
  });
  Object.assign(App, { checkClips, renderClips, renderClipSelection, showClipGrade });
})(window.EditorApp);
