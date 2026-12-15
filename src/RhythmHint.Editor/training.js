/* 编辑器里的版本、训练语料。所有版本共用原谱的时间和轨形，游戏手序仍然按原格式保存。 */
(function (root, factory) {
  if (typeof module === 'object' && module.exports) module.exports = factory(require('./model.js'));
  else root.RhythmTraining = factory(root.FingeringModel);
})(typeof globalThis !== 'undefined' ? globalThis : this, function (M) {
  'use strict';

  const FORMAT = 'rhythmhint-training-sample';
  const MODES = ['standard', 'accentRegular', 'accentHigh'];
  const STRENGTH = { standard: 'off', accentRegular: 'regular', accentHigh: 'high' };
  const GRADES = Object.values(STRENGTH);
  const equal = (a, b) => a.length === b.length && a.every(([lane, hold], i) => lane === b[i][0] && hold === b[i][1]);
  const rows = doc => doc.notes.map(n => [n.tile, n.lastTile, copy(n.lanes)]);
  const asMap = notes => new Map(notes.map(n => [n.tile, { lastTile: n.lastTile, lanes: n.lanes }]));
  const copy = pairs => pairs.map(pair => pair.slice());
  const compatible = (doc, mode) => doc.refs[mode]?.size === doc.notes.length &&
    doc.notes.every(n => validPair(n, M.refLanes(doc, n, mode), doc.keys));
  const modes = doc => (doc.keys === 4 ? MODES : ['standard']).filter(m => compatible(doc, m));
  const uuid = () => globalThis.crypto?.randomUUID?.() || Date.now().toString(36) + '-' + Math.random().toString(36).slice(2);
  const grade = (keys, mode) => keys !== 4 ? 'na' : MODES.includes(mode) ? STRENGTH[mode] : 'unassigned';
  const groupKey = sample => [sample.chartId, sample.keys, sample.strength, sample.fingering.leftHanded ? 'L' : 'R'].join('/');
  const usable = sample => sample.status !== 'draft' && sample.strength !== 'unassigned' && (sample.reviewedCount ?? sample.reviewedTiles.length) > 0;
  const unique = xs => [...new Set(xs)];
  // 老草稿指纹只精确到毫秒。训练用的分组还要能区分打击时机相同但轨形不同的谱。
  const chartId = doc => doc.hits.length + '-' + M.hashText(JSON.stringify(
    doc.hits.map(h => [h.tile, h.time, h.hold, h.angle])));
  const songKey = (meta, fallback) => !M.plain(meta.song) ? fallback : [meta.artist, meta.song]
    .map(x => M.plain(x).toLowerCase().replace(/\s+/g, ' ').trim()).join('|');
  const sameChart = (a, b) => a.keys === b.keys && a.meta.leftHanded === b.meta.leftHanded &&
    chartId(a) === chartId(b) && a.notes.length === b.notes.length && a.notes.every((note, i) =>
      note.tile === b.notes[i].tile && note.lastTile === b.notes[i].lastTile && validPair(note, b.notes[i].lanes, a.keys));

  // 游戏未标明当前档位的旧会话只按实际手序认。手工稿和自定义文件保留为「原稿」，不猜它的训练标签。
  function detect(doc) {
    if (!doc.fromGame || doc.usedFile || doc.notes.some(n => n.filled)) return 'source';
    return modes(doc).find(id => doc.notes.every(n => equal(n.lanes, M.refLanes(doc, n, id)))) || 'source';
  }

  /** 当前稿和一组参考列的差异，同一个音符只记一次。 */
  function differences(doc, ids) {
    const list = [], counts = Object.create(null);
    for (const id of ids) counts[id] = 0;
    for (const note of doc.notes) {
      let any = false;
      for (const id of ids) {
        const pair = M.refLanes(doc, note, id);
        if (pair && !equal(note.lanes, pair)) { counts[id]++; any = true; }
      }
      if (any) list.push(note.id);
    }
    return { list, counts };
  }

  // 版本名始终保留键数和档位，即便曲名很长。输入的文字不可作目录路径。
  function versionName(doc, mode, tag) {
    const meta = doc.meta, k = doc.keys;
    const base = M.suggestedFileName(meta, 4).slice(0, -5);
    const label = k === 4 && MODES.includes(mode) ? ' [' + STRENGTH[mode] + ']' : '';
    const suffix = ' ' + k + 'K' + label + (tag ? ' ' + M.cleanFileName(tag).slice(0, 22) : '');
    return M.cleanFileName(base.slice(0, 80 - suffix.length) + suffix) + '.json';
  }

  /** 每份工作稿有独立的起始手序和可变字段。切换不是套用到全曲，也不会把自动差异算成手改。 */
  function fork(base, mode, tag, seed) {
    if (!seed && !compatible(base, mode)) throw new Error('No complete reference for ' + mode);
    const mapped = seed ? null : M.ops.reference(base, base.notes, mode);
    if (!seed && !mapped) throw new Error('Invalid reference');
    const doc = { ...base, meta: { ...base.meta }, refs: { ...base.refs }, usedFile: '', savedBase: '' };
    delete doc.trainingSample;
    delete doc.trainingBaseline;
    delete doc.workRefs;
    if (seed && seed.length !== base.notes.length) throw new Error('Note count');
    doc.notes = base.notes.map((n, i) => {
      const pair = seed ? seed[i] : mapped.get(i) || n.lanes;
      if (!validPair(n, pair, doc.keys)) throw new Error('Invalid note #' + n.tile);
      return { ...n, lanes: copy(pair), orig: copy(pair), filled: false, confirmed: false, auto: false };
    });
    doc.fileName = versionName(doc, mode, tag);
    M.remember(doc);
    return doc;
  }

  function validPair(note, pair, keys) {
    return Array.isArray(pair) && pair.length === note.lanes.length && pair.every((p, i) =>
      Array.isArray(p) && p.length === 2 && Number.isInteger(p[0]) && p[0] >= 0 && p[0] < keys &&
      (!i || p[0] > pair[i - 1][0]) && Number.isFinite(p[1]) && p[1] >= 0)
      && pair.map(l => l[1]).sort().join(',') === note.lanes.map(l => l[1]).sort().join(',');
  }

  // 4K 训练只接纳明确圈出的中间四轨。只做指位平移，绝不换手、折叠外轨、拆多押或移动长按。
  function centralLanes(keys, lanes) {
    const offset = (keys - 4) / 2;
    if (![6, 8].includes(keys) || lanes.some(([l]) => l < offset || l >= offset + 4)) return null;
    return lanes.map(([l, h]) => [l - offset, h]);
  }

  // 比较对象是游戏的原始 4K 参考，不读玩家的 4K 草稿。没有参考也可以手动确认片段。
  function fourKeyReference(doc, session) {
    if (!session || !M.sessionVariants(session).some(x => x.keys === 4)) return null;
    const four = M.fromSession(session, 4);
    if (four.meta.leftHanded !== doc.meta.leftHanded || chartId(four) !== chartId(doc)) return null;
    return { groups: new Map(four.notes.map(n => [n.tile, n])), refs: four.refs, leftHanded: four.meta.leftHanded };
  }

  function inspectClip(doc, note, four, mode) {
    const lanes = centralLanes(doc.keys, note.lanes);
    if (!lanes) return { error: 'outer' };
    if (!four) return { lanes };
    if (!four.refs[mode]) {
      const group = four.groups.get(note.tile);
      return group && group.lastTile === note.lastTile && validPair(group, lanes, 4) ? { lanes } : { error: 'group' };
    }
    // 当前 4K 可能是自定义手序。存在自动参考时，分组和按键都以所选参考为准。
    const ref = M.refLanes(four, note, mode);
    if (!ref || !validPair(note, ref, 4)) return { error: 'group' };
    return { lanes, reference: ref, different: !equal(lanes, ref) };
  }

  // 每个档位独立收录，按起始砖去重。相邻音符可隔着中旋砖，按音符顺序合并。
  function clipRanges(notes, tiles) {
    const ranges = [];
    for (const n of notes) {
      if (!tiles.has(n.tile)) continue;
      const last = ranges[ranges.length - 1];
      if (last && last.last + 1 === n.id) last.last = n.id;
      else ranges.push({ first: n.id, last: n.id });
    }
    return ranges;
  }

  function editClips(doc, r, ids, mode, four, add) {
    const strength = STRENGTH[mode];
    check(MODES.includes(mode) && [6, 8].includes(doc.keys) && ids.size > 0);
    const rows = new Map((r.clips4K[strength] || []).map(row => [row[0], row]));
    for (const id of ids) {
      const n = doc.notes[id];
      check(n);
      if (!add) { rows.delete(n.tile); continue; }
      const { lanes, error } = inspectClip(doc, n, four, mode);
      if (error) return { error, tile: n.tile }; // 全部检查通过再提交，不能跳过中间不合规的几砖
      rows.set(n.tile, [n.tile, n.lastTile, lanes]);
    }
    if (rows.size) r.clips4K[strength] = [...rows.values()].sort((a, b) => a[0] - b[0]);
    else delete r.clips4K[strength];
    return null;
  }

  // 保存时仍需与原稿一一对应。多 K 改键不能悄悄把之前确认的 4K 答案改掉。
  function reconcileClips(doc, clips, four) {
    if (!Object.keys(clips).length) return 0;
    const notes = new Map(doc.notes.map(n => [n.tile, n]));
    let removed = 0;
    for (const [strength, rows] of Object.entries(clips)) {
      check(GRADES.includes(strength) && Array.isArray(rows) && rows.length > 0 && rows.length <= notes.size);
      const mode = MODES.find(m => STRENGTH[m] === strength);
      const keep = rows.filter((row, i) => {
        check(Array.isArray(row) && row.length === 3 && (!i || row[0] > rows[i - 1][0]));
        const n = notes.get(row[0]);
        if (!n || n.lastTile !== row[1] || !validPair(n, row[2], 4)) return false;
        const { lanes } = inspectClip(doc, n, four, mode);
        return lanes && equal(lanes, row[2]);
      });
      if (keep.length === rows.length) continue;
      removed += rows.length - keep.length;
      if (keep.length) clips[strength] = keep;
      else delete clips[strength];
    }
    return removed;
  }

  function review(mode, value) {
    const v = value || {};
    return {
      mode, name: typeof v.name === 'string' ? v.name.slice(0, 48) : '',
      parent: typeof v.parent === 'string' ? v.parent.slice(0, 96) : '',
      full: v.full === true, exclude: v.exclude === true,
      clips4K: { ...v.clips4K },
      marked: new Set(Array.isArray(v.marked) ? v.marked.filter(Number.isInteger) : []),
    };
  }
  const reviewJSON = r => ({ ...r, marked: [...r.marked] });
  function progress(doc, r) {
    const labels = [], edited = [];
    for (const n of doc.notes) {
      const changed = doc.trainingBaseline ? !equal(n.lanes, doc.trainingBaseline[n.id][2]) : M.isChanged(n);
      if (changed) edited.push(n.tile);
      if (r.full || changed || r.marked.has(n.tile)) labels.push(n.tile);
    }
    const status = r.exclude || !labels.length ? 'draft' : r.full ? 'complete' : 'partial';
    return { status, labels, edited };
  }

  /** 训练快照只收录原谱数据和可审核的标注。不打包音乐、磁盘路径、其它手序文件或浏览器偏好。 */
  function capture(doc, reviewState, origin, version, date = new Date()) {
    const createdAt = date.toISOString();
    // 保留浮点精度，以免时间取整后原谱匹配失败或长按和底稿不一致。
    const fingering = JSON.parse(M.toFileText({ ...doc, otherFields: [] }, date));
    fingering.hits = doc.hits.map(h => [h.tile, h.time, h.hold, h.angle]);
    fingering.notes = rows(doc);
    const { status, labels, edited } = progress(doc, reviewState);
    const references = {};
    for (const mode of modes({ ...doc, refs: origin })) {
      references[mode] = doc.notes.map(n => {
        const r = origin[mode].get(n.tile);
        return [n.tile, n.lastTile, copy(r.lanes)];
      });
    }
    const id = chartId(doc);
    return {
      format: FORMAT, schemaVersion: 1, id: uuid(), parent: reviewState.parent || null,
      chartId: id, splitGroup: songKey(doc.meta, id),
      name: reviewState.name, songAlias: doc.workAlias || '', createdAt, modVersion: String(version || '').slice(0, 60),
      keys: doc.keys, strength: grade(doc.keys, reviewState.mode), status,
      ...(Object.keys(reviewState.clips4K).length ? { clips4K: { ...reviewState.clips4K } } : {}),
      reviewedTiles: labels, editedTiles: edited, markedTiles: [...reviewState.marked], fullReview: reviewState.full,
      excluded: reviewState.exclude, fingering, references,
      baseline: doc.trainingBaseline || doc.notes.map(n => [n.tile, n.lastTile, copy(n.orig)]),
      path: doc.path.map(p => [p.x, p.y, p.time, p.hit ? 1 : 0, p.tile, p.entry, p.exit]),
      beats: doc.beats.map(b => [b.time, b.measure ? 1 : 0]), tempo: doc.tempo.map(b => [b.time, b.bpm]),
    };
  }

  function check(ok) { if (!ok) throw new Error('Invalid RhythmHint training sample'); }
  function validate(x) {
    check(x && x.format === FORMAT && x.schemaVersion === 1 && typeof x.id === 'string' && /^[a-z0-9-]{6,96}$/i.test(x.id));
    const doc = M.parseFingering(x.fingering);
    check(x.keys === doc.keys && x.chartId === chartId(doc) && typeof x.name === 'string' && x.name.length <= 48);
    check(typeof x.createdAt === 'string' && Number.isFinite(Date.parse(x.createdAt)) && x.splitGroup === songKey(doc.meta, x.chartId));
    check(typeof x.fingering.leftHanded === 'boolean' && x.fingering.hits.every(row => row.length === 4));
    check(x.keys === 4 ? ['off', 'regular', 'high', 'unassigned'].includes(x.strength) : x.strength === 'na');
    check(['draft', 'partial', 'complete'].includes(x.status) && Array.isArray(x.reviewedTiles));
    const tiles = new Set(doc.notes.map(n => n.tile));
    for (const list of [x.reviewedTiles, x.markedTiles, x.editedTiles]) {
      check(Array.isArray(list) && list.length <= tiles.size && list.length === unique(list).length && list.every(t => tiles.has(t)));
    }
    check(x.songAlias === undefined || typeof x.songAlias === 'string' && x.songAlias.length <= 80);
    check(typeof x.fullReview === 'boolean' && typeof x.excluded === 'boolean');
    if (x.clips4K !== undefined) {
      check([6, 8].includes(x.keys) && x.clips4K && typeof x.clips4K === 'object' && !Array.isArray(x.clips4K));
      check(Object.keys(x.clips4K).length > 0 && reconcileClips(doc, { ...x.clips4K }) === 0);
    }
    check(x.parent === null || typeof x.parent === 'string' && x.parent.length <= 96);
    check(x.references && typeof x.references === 'object' && !Array.isArray(x.references));
    check(Object.keys(x.references).every(k => MODES.includes(k) && (x.keys === 4 || k === 'standard')));
    for (const lines of [x.baseline, ...Object.values(x.references)]) {
      check(Array.isArray(lines) && lines.length === doc.notes.length);
      for (const n of doc.notes) {
        const row = lines[n.id];
        check(Array.isArray(row) && row[0] === n.tile && row[1] === n.lastTile && validPair(n, row[2], doc.keys));
      }
    }
    for (const list of [x.path, x.tempo, x.beats]) check(Array.isArray(list) && list.every(a =>
      Array.isArray(a) && a.length === (list === x.path ? 7 : 2) && a.every((v, i) => Number.isFinite(v) || i >= 5 && v === null)));
    const p = progress({ ...doc, trainingBaseline: x.baseline }, review(modeFor(x), {
      marked: x.markedTiles, full: x.fullReview, exclude: x.excluded,
    }));
    check(x.status === p.status && x.reviewedTiles.join() === p.labels.join() && x.editedTiles.join() === p.edited.join());
    return x;
  }

  /** 只取快照内允许的谱面数据，音乐、脚本和游戏文件夹始终来自本机的可信会话。 */
  function attach(doc, sample) {
    const extra = M.fromSession({ format: M.SESSION_FORMAT, fingering: sample.fingering,
      trainingBaseline: sample.references.standard, references: sample.references, tempo: sample.tempo, beats: sample.beats, path: sample.path });
    if (!doc.level) {
      doc.path = extra.path;
      doc.beats = extra.beats;
      doc.tempo = extra.tempo;
    }
    doc.refs = { ...extra.refs, ...doc.refs };
    doc.trainingSample = sample;
    doc.trainingBaseline = sample.baseline;
    doc.fileName = versionName(doc, modeFor(sample), sample.name || sample.id.slice(-8));
    return doc;
  }

  function modeFor(sample) {
    if (sample.keys !== 4) return 'standard';
    return MODES.find(id => STRENGTH[id] === sample.strength) || 'source';
  }

  // 同一分组优先原生 4K，避免片段抢掉整谱或重复加权。同类再按时间挑最新一份。
  function preferred(entries) {
    const chosen = new Map();
    const rank = e => e.status === 'complete' ? 2 : e.clipStrength ? 0 : 1;
    for (const e of entries) {
      if (!usable(e)) continue;
      const k = groupKey(e), prev = chosen.get(k);
      if (!prev || rank(e) > rank(prev) || (rank(e) === rank(prev) && e.createdAt > prev.createdAt)) chosen.set(k, e);
    }
    return new Set([...chosen.values()].map(e => e.id));
  }

  /** 训练集只在 target 中放有监督的音符。未审部分只提供原谱和分组，不把自动排法当答案。 */
  const clipId = (id, strength) => id + '~4k-' + strength;
  function trainingRow(sample, weight = 1, clipStrength) {
    const x = validate(sample);
    check(Number.isFinite(weight) && weight > 0 && weight <= 1);
    const f = x.fingering;
    let clips, ranges;
    if (clipStrength !== undefined) {
      check(!x.excluded && GRADES.includes(clipStrength) && x.clips4K?.[clipStrength]?.length);
      clips = x.clips4K[clipStrength];
      const tiles = new Set(clips.map(n => n[0]));
      ranges = clipRanges(f.notes.map(([tile], id) => ({ tile, id })), tiles)
        .map(({ first, last }) => [f.notes[first][0], f.notes[last][1]]);
    } else check(usable(x));
    const accepted = new Set(x.reviewedTiles);
    // 片段之外只保留原砖、时间与轨形。多 K 专有的分组（例如同手三押）也不能作为 4K 输入。
    const groups = (clips || f.notes).map(n => [n[0], n[1], n[2].length]);
    return {
      format: 'rhythmhint-training-example', schemaVersion: 1, id: clips ? clipId(x.id, clipStrength) : x.id,
      parent: clips ? x.id : x.parent, chartId: x.chartId,
      metadata: { song: M.plain(f.song) || x.songAlias || '', artist: M.plain(f.artist), version: x.name,
        ...(clips ? { sourceKeys: x.keys, groupScope: 'clips', ranges } : {}),
        reviewedAt: x.createdAt, modVersion: typeof x.modVersion === 'string' ? x.modVersion.slice(0, 60) : '' },
      splitGroup: x.splitGroup, keys: clips ? 4 : x.keys, strength: clipStrength ?? x.strength, leftHanded: f.leftHanded,
      status: clips ? 'partial' : x.status, weight,
      input: { hits: f.hits, groups, path: x.path, tempo: x.tempo, beats: x.beats },
      target: clips || f.notes.filter(n => accepted.has(n[0])),
    };
  }
  return { FORMAT, MODES, grade, uuid, rows, chartId, sameChart, asMap, compatible, modes, detect, differences, equal, fork, versionName,
    centralLanes, fourKeyReference, inspectClip, clipRanges, editClips, reconcileClips, clipId,
    review, reviewJSON, progress, capture, validate, attach, modeFor, preferred, groupKey, usable, trainingRow };
});
