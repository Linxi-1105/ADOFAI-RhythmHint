/* 用户选择的训练库独立于「保存到游戏」。只写新快照，不改旧稿；索引只保留摘要，导出前重读校验。 */
(function (App) {
  'use strict';
  const { M, $, state, esc, toast, errorText } = App;
  const T = window.RhythmTraining;
  const ROOT = 'RhythmHint-Corpus', HANDLE = 'training-library', dialog = $('bankDialog');
  let folder = null, busy = false, entries = [], ignored = 0, message = '', selected = new Set();
  const looseFiles = new Map(); // 手动多选的训练稿只在本次打开的页面中可见
  const controls = ['chooseBank', 'refreshBank', 'bankImport', 'bankPreferred', 'bankClear', 'bankExport'];
  const filterIds = ['bankKeys', 'bankGrade', 'bankStatus', 'onlyCurrent'];
  const fileStamp = date => date.replace(/\D/g, '').slice(0, 17);
  const song = x => M.suggestedFileName({ ...x.fingering,
    song: M.plain(x.fingering.song) || x.songAlias || 'N' + x.fingering.hits.length }, 4).slice(0, -5);
  const sampleName = x => fileStamp(x.createdAt) + ' ' + x.keys + 'K' + (x.keys === 4 ? ' [' + x.strength + ']' : '')
    + ' ' + x.status + ' ' + x.id + '.rht.json';
  const dirName = x => M.cleanFileName(song(x).slice(0, 48) + ' [' + x.chartId + ']');
  function locationText() {
    if (!window.showDirectoryPicker) return state.t('bank.unsupported');
    if (!folder) return state.t('bank.pickHint');
    return folder.name === ROOT ? ROOT : folder.name + ' / ' + ROOT;
  }

  async function choose() {
    if (!window.showDirectoryPicker) throw new Error(state.t('bank.unsupported'));
    const handle = await window.showDirectoryPicker({ id: 'rhythmhint-corpus', mode: 'readwrite' });
    if (!handle) return false;
    folder = handle;
    entries = [];
    selected.clear();
    ignored = 0;
    try { await App.idb('readwrite', s => s.put(handle, HANDLE)); }
    catch (e) { console.warn('RhythmHint: cannot remember training library', e); }
    return true;
  }

  async function getRoot(write, ask) {
    if (!folder) return null;
    const options = { mode: write ? 'readwrite' : 'read' };
    if (await folder.queryPermission(options) !== 'granted') {
      if (!ask) { message = state.t('bank.access'); return null; }
      if (await folder.requestPermission(options) !== 'granted') throw new Error(state.t('bank.access'));
    }
    if (folder.name === ROOT) return folder;
    try { return await folder.getDirectoryHandle(ROOT, { create: write }); }
    catch (e) { if (!write && e.name === 'NotFoundError') return null; throw e; }
  }

  async function readSample(handle, opened) {
    const file = opened || await handle.getFile();
    if (file.size > M.MAX_FILE_BYTES * 5) throw new Error(state.t('bank.invalid'));
    const text = await file.text();
    return { data: T.validate(JSON.parse(text)), fingerprint: M.hashText(text) };
  }
  async function recheck(row) {
    const { data, fingerprint } = await readSample(row.handle);
    if (fingerprint !== row.fingerprint) throw new Error(state.t('bank.invalid'));
    return data;
  }

  function summary(x, handle, fingerprint) {
    return {
      id: x.id, fingerprint, name: x.name, song: song(x), chartId: x.chartId, strength: x.strength, keys: x.keys, status: x.status,
      createdAt: x.createdAt, fingering: { leftHanded: x.fingering.leftHanded }, handle,
      reviewedCount: x.reviewedTiles.length, count: x.fingering.notes.length,
      clipCounts: Object.entries(x.clips4K || {}).map(([grade, rows]) => [grade, rows.length]), excluded: x.excluded,
    };
  }

  async function scan(ask) {
    const root = await getRoot(false, ask);
    // 再次打开只读变更文件。手动刷新、打开编辑和导出始终读取磁盘并重新校验。
    const cached = new Map();
    if (!ask) for (const row of entries) if (row.path) cached.set(row.path, row);
    const found = new Map();
    let invalid = 0;
    if (root) for await (const sub of root.values()) {
      if (sub.kind !== 'directory' || !/\[\d+-[a-z0-9]+\]$/i.test(sub.name)) continue;
      for await (const file of sub.values()) {
        if (file.kind !== 'file' || !file.name.endsWith('.rht.json')) continue;
        try {
          const path = sub.name + '/' + file.name, disk = await file.getFile();
          let row = cached.get(path);
          if (!row || !disk.lastModified || row.modified !== disk.lastModified || row.size !== disk.size) {
            const { data, fingerprint } = await readSample(file, disk);
            row = { ...summary(data, file, fingerprint), path, modified: disk.lastModified, size: disk.size };
          }
          if (found.has(row.id)) { invalid++; continue; }
          found.set(row.id, row);
        } catch { invalid++; }
      }
    }
    for (const [id, row] of looseFiles) if (!found.has(id)) found.set(id, row);
    entries = [...found.values()].sort((a, b) => b.createdAt.localeCompare(a.createdAt));
    ignored = invalid;
    selectRecommended();
  }

  async function addFiles(files) {
    const found = new Map(entries.map(r => [r.id, r]));
    let added = 0, invalid = 0;
    for (const file of files) {
      try {
        const handle = { name: file.name, getFile: async () => file, temporary: true };
        const { data, fingerprint } = await readSample(handle);
        if (found.has(data.id)) { invalid++; continue; }
        const row = summary(data, handle, fingerprint);
        found.set(data.id, row);
        looseFiles.set(data.id, row);
        added++;
      } catch { invalid++; }
    }
    entries = [...found.values()].sort((a, b) => b.createdAt.localeCompare(a.createdAt));
    selectRecommended();
    message = state.t('bank.loaded', added) + (invalid ? ' · ' + state.t('bank.skipped', invalid) : '');
  }

  // 一个多键快照可同时提供独立的 4K 片段。虚拟行不另存整首 4K，编辑时回到原稿和该档选区。
  function examples(row) {
    return [row, ...row.clipCounts.map(([grade, count]) => ({
      ...row, id: T.clipId(row.id, grade), sourceId: row.id, keys: 4, strength: grade, clipStrength: grade,
      status: row.excluded ? 'draft' : 'partial', reviewedCount: count,
      name: [state.t('clip.from', row.keys), row.name].filter(Boolean).join(' · '),
    }))];
  }

  function filtered() {
    const q = $('bankSearch').value.trim().toLowerCase(), k = $('bankKeys').value;
    const grade = $('bankGrade').value, status = $('bankStatus').value;
    const chart = $('onlyCurrent').checked && state.doc ? T.chartId(state.doc) : null;
    return entries.flatMap(examples).filter(row => (!chart || row.chartId === chart) &&
      (!q || [row.song, row.name, row.chartId, row.id].join(' ').toLowerCase().includes(q)) &&
      (!k || k === row.keys + 'K') && (!grade || grade === row.strength) && (!status || status === row.status));
  }
  function selectRecommended() { selected = T.preferred(filtered()); }

  function renderBank() {
    const { t } = state;
    $('trainingLocation').textContent = $('bankLocation').textContent = locationText();
    $('archiveVersion').disabled = busy || !window.showDirectoryPicker;
    $('downloadVersion').disabled = busy;
    if (!dialog.open) return;
    const visible = filtered();
    for (const id of [...controls, ...filterIds, 'bankSearch']) $(id).disabled = busy || (id === 'onlyCurrent' && !state.doc);
    $('chooseBank').disabled = busy || !window.showDirectoryPicker;
    $('refreshBank').disabled = busy || !folder;
    $('bankExport').disabled = busy || !selected.size;
    $('bankExport').textContent = t('bank.export', selected.size);
    $('bankMessage').textContent = busy ? t('bank.reading') : message ||
      t('bank.result', visible.length, entries.reduce((n, row) => n + 1 + row.clipCounts.length, 0), selected.size) + (ignored ? ' · ' + t('bank.skipped', ignored) : '');
    const dates = new Intl.DateTimeFormat(t.language, { dateStyle: 'short', timeStyle: 'medium' });
    $('bankRows').innerHTML = visible.map(row => {
      const applied = selected.has(row.id);
      const title = (row.handle.temporary ? t('bank.temp') + ' · ' : '') + (row.name || t('lab.default'));
      const mode = row.strength === 'unassigned' ? '4K · ' + t('lab.unassigned') : App.modeLabel(row.keys, T.modeFor(row));
      const info = row.chartId + ' · ' + row.id;
      const available = T.usable(row);
      return '<div class="bank-row' + (applied ? ' chosen' : '') + '"><label><input type="checkbox" data-sample="' + row.id
        + '" aria-label="' + esc(title) + '"' + (applied ? ' checked' : '') + (busy || !available ? ' disabled' : '') + '>'
        + '<span title="' + esc(info) + '"><b>' + esc(row.song) + '</b><small>' + esc(title) + ' · ' + esc((row.sourceId || row.id).slice(-6)) + '</small></span></label>'
        + '<span' + (row.clipStrength ? ' class="clip-source"' : '') + '>' + esc(mode) + ' · ' + (row.fingering.leftHanded ? 'L' : 'R') + '</span>'
        + '<span data-status="' + row.status + '">' + esc(App.statusLabel(row.status)) + ' · ' + row.reviewedCount + '/' + row.count + '</span>'
        + '<time>' + esc(dates.format(new Date(row.createdAt))) + '</time>'
        + '<button class="btn" data-open-sample="' + row.id + '"' + (busy ? ' disabled' : '') + '>' + esc(t('bank.edit')) + '</button></div>';
    }).join('') || '<div class="bank-blank"><b>' + esc(t(entries.length ? 'bank.noMatch' : 'bank.none')) +
      '</b><p>' + esc(t(entries.length ? 'bank.tryFilter' : 'bank.intro')) + '</p></div>';
  }

  async function run(action) {
    if (busy) return;
    busy = true;
    message = '';
    renderBank();
    try { await action(); }
    catch (e) {
      if (e?.name !== 'AbortError') {
        message = state.t('bank.error', errorText(e));
        if (!dialog.open) toast(message, 'error', null, 13000);
      }
    } finally { busy = false; renderBank(); }
  }

  async function archive() {
    const doc = state.doc, x = App.snapshot();
    if (!folder && !await choose()) return;
    const root = await getRoot(true, true);
    let dir;
    for await (const sub of root.values()) {
      if (sub.kind === 'directory' && sub.name.endsWith('[' + x.chartId + ']')) { dir = sub; break; }
    }
    if (!dir) dir = await root.getDirectoryHandle(dirName(x), { create: true });
    const handle = await dir.getFileHandle(sampleName(x), { create: true });
    if ((await handle.getFile()).size) throw new Error(state.t('bank.exists'));
    const writer = await handle.createWritable();
    const text = JSON.stringify(x);
    try {
      await writer.write(text);
      await writer.close();
    } catch (e) {
      try { await writer.abort(); } catch { /* 已关闭 */ }
      throw e;
    }
    if (await (await handle.getFile()).text() !== text) throw new Error(state.t('bank.invalid'));
    entries.unshift(summary(x, handle, M.hashText(text)));
    App.archived(doc, x.id);
    toast(state.t('bank.done', App.modeLabel(x.keys, T.modeFor(x)), App.statusLabel(x.status), x.id.slice(-6)), 'ok');
  }

  async function exportSelected() {
    // 只导出筛选结果里的勾选项。人为多选同版本分组时平均分配该组的总权重。
    const rows = filtered().filter(r => selected.has(r.id) && T.usable(r));
    if (!rows.length) return;
    const count = new Map();
    for (const row of rows) count.set(T.groupKey(row), (count.get(T.groupKey(row)) || 0) + 1);
    const parts = [];
    for (const row of rows) {
      const sample = await recheck(row);
      const example = T.trainingRow(sample, 1 / count.get(T.groupKey(row)), row.clipStrength);
      parts.push(new Blob([JSON.stringify(example), '\n']));
    }
    App.download(new Blob(parts, { type: 'application/x-ndjson' }), 'RhythmHint-' + rows.length + '-' + fileStamp(new Date().toISOString()) + '.jsonl');
    message = state.t('bank.exported', rows.length);
  }

  function close() {
    if (typeof dialog.close === 'function') dialog.close();
    else dialog.open = false;
  }

  function show() {
    if (dialog.open || busy) return;
    if (App.player.playing) App.togglePlay();
    if (typeof dialog.showModal === 'function') dialog.showModal();
    else dialog.open = true;
    $('onlyCurrent').checked = false;
    run(async () => {
      if (!folder) {
        try { folder = await App.idb('readonly', s => s.get(HANDLE)); } catch { /* 没有持久化权限 */ }
      }
      await scan(false);
    });
  }

  $('bankRows').addEventListener('change', e => {
    const id = e.target.dataset.sample;
    if (!id || busy) return;
    if (e.target.checked) selected.add(id);
    else selected.delete(id);
    message = '';
    renderBank();
  });
  $('bankRows').addEventListener('click', e => {
    const id = e.target.closest('[data-open-sample]')?.dataset.openSample;
    const row = id && filtered().find(r => r.id === id);
    if (!row || busy) return;
    if ((state.history?.dirty || App.metaDirty) && !window.confirm(state.t('toast.confirmOpen'))) return;
    run(async () => {
      const x = await recheck(row);
      if (await App.openFromText(JSON.stringify(x), row.handle.name)) {
        App.rememberSong(JSON.stringify(x), row.handle.name);
        close();
        if (App.openPanel !== 'training') App.togglePanel('training');
        if (row.clipStrength) App.showClipGrade(T.modeFor(row), true);
      } else throw new Error(state.t('bank.invalid'));
    });
  });
  function filter() { selectRecommended(); message = ''; renderBank(); }
  $('bankSearch').addEventListener('input', filter);
  for (const id of filterIds) $(id).addEventListener('change', filter);
  $('bankPreferred').addEventListener('click', filter);
  $('bankClear').addEventListener('click', () => { selected.clear(); message = ''; renderBank(); });
  $('bankExport').addEventListener('click', () => run(exportSelected));
  $('chooseBank').addEventListener('click', () => run(async () => { if (await choose()) await scan(true); }));
  $('refreshBank').addEventListener('click', () => run(() => scan(true)));
  $('closeBank').addEventListener('click', close);
  $('bankImport').addEventListener('click', () => $('bankFiles').click());
  $('bankFiles').addEventListener('change', e => {
    const files = Array.from(e.target.files);
    e.target.value = '';
    if (files.length) run(() => addFiles(files));
  });
  for (const id of ['workLibrary', 'browseLibrary', 'emptyBank']) $(id).addEventListener('click', show);
  $('downloadVersion').addEventListener('click', () => run(() => {
    const sample = App.snapshot();
    App.download(JSON.stringify(sample), song(sample).slice(0, 48) + ' ' + sampleName(sample));
  }));
  $('archiveVersion').addEventListener('click', () => run(archive));
  App.downloadClips = grade => run(() => {
    const sample = App.snapshot(), example = T.trainingRow(sample, 1, grade);
    const name = song(sample).slice(0, 48) + ' 4K [' + grade + '] ' + sample.keys + 'K-clips ' + fileStamp(sample.createdAt) + '.jsonl';
    App.download(new Blob([JSON.stringify(example), '\n'], { type: 'application/x-ndjson' }), name);
    toast(state.t('clip.done', example.metadata.ranges.length, example.target.length), 'ok');
  });
  App.renderBank = renderBank;
  // 仅取句柄，不在启动时弹权限框，也不后台扫描用户文件。
  App.idb('readonly', s => s.get(HANDLE)).then(handle => {
    if (handle && !folder) { folder = handle; if (state.t) renderBank(); }
  }).catch(() => {});
})(window.EditorApp);
