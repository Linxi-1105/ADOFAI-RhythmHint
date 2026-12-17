/* 本地提问链接。浏览器和命令行共用解析与定位逻辑。链接只带会话编号、范围和纯文本。 */
(function (root, factory) {
  if (typeof module === 'object' && module.exports) module.exports = factory(require('./model.js'), require('./training.js'));
  else root.RhythmQuestions = factory(root.FingeringModel, root.RhythmTraining);
})(typeof globalThis !== 'undefined' ? globalThis : this, function (M, T) {
  'use strict';

  const PREFIX = '#review=';
  const MAX_HASH = 24000;
  class QuestionError extends Error {
    constructor(code, index) {
      super(code);
      this.index = index;
    }
  }
  function requireValid(ok, code = 'invalid', index) {
    if (!ok) throw new QuestionError(code, index);
  }

  function normalize(items) {
    requireValid(Array.isArray(items) && items.length > 0 && items.length <= 24);
    return items.map((item, i) => {
      const tiles = item?.tiles !== undefined;
      const pair = tiles ? item.tiles : item?.seconds;
      const question = item?.question ?? '';
      requireValid(tiles !== (item?.seconds !== undefined) && Array.isArray(pair) && pair.length === 2 &&
        pair.every(n => tiles ? Number.isSafeInteger(n) && n >= 0 : Number.isFinite(n)) && pair[0] <= pair[1] &&
        typeof question === 'string' && question.length <= 500, 'invalid', i);
      return { [tiles ? 'tiles' : 'seconds']: pair.slice(), question: question.trim() };
    });
  }

  function validate(r) {
    requireValid(r?.v === 1);
    if (r.record !== undefined) {
      requireValid(typeof r.record === 'string' && /^(?:[a-f0-9]{32}-[0-9]{1,16}|preview-[0-9]+-[a-f0-9]+(?:-[68]k)?)$/.test(r.record) &&
        r.session === undefined && r.file === undefined && r.keys === undefined && r.mode === undefined);
      return { v: 1, record: r.record, items: normalize(r.items) };
    }
    if (r.file !== undefined) {
      requireValid(typeof r.file === 'string' && /^[0-9a-f]{64}$/.test(r.file) &&
        r.session === undefined && r.keys === undefined && r.mode === undefined);
      return { v: 1, file: r.file, items: normalize(r.items) };
    }
    requireValid(typeof r.session === 'string' && /^[0-9]+-[0-9a-f]+(-[0-9]+k)?$/.test(r.session));
    requireValid(r.keys === undefined || [4, 6, 8].includes(r.keys));
    requireValid(r.mode === undefined || T.MODES.includes(r.mode));
    return { v: 1, session: r.session, keys: r.keys, mode: r.mode, items: normalize(r.items) };
  }

  function encode(request) {
    const hash = PREFIX + encodeURIComponent(JSON.stringify(validate(request)));
    requireValid(hash.length <= MAX_HASH, 'long');
    return hash;
  }

  function decode(hash) {
    if (!hash?.startsWith(PREFIX)) return null;
    requireValid(hash.length <= MAX_HASH, 'long');
    let value;
    try { value = JSON.parse(decodeURIComponent(hash.slice(PREFIX.length))); }
    catch { throw new QuestionError('invalid'); }
    return validate(value);
  }

  // 砖号是游戏的砖号，不是 notes 下标。遇到多押，保留完整的打击组，不能只选一半。
  // 时间按编辑器时钟（秒）闭区间匹配，兼容屏幕上按毫秒取整的时间。
  function resolve(doc, items) {
    const { notes, hits } = doc;
    return normalize(items).map((item, i) => {
      const [a, b] = item.tiles || item.seconds;
      const first = notes.findIndex(n => item.tiles ? n.lastTile >= a : hits[n.last].time >= a - 0.0005);
      let last = first - 1;
      if (first >= 0) {
        while (last + 1 < notes.length && (item.tiles ? notes[last + 1].tile <= b : notes[last + 1].start <= b + 0.0005)) last++;
      }
      requireValid(first >= 0 && last >= first, 'empty', i);
      const left = notes[first], right = notes[last];
      // 单独指定一个没有打击的中旋砖时，即使它夹在双押中间，也不能指向无关的音符。
      if (item.tiles && first === last) requireValid(hits.slice(left.first, left.last + 1).some(h => h.tile >= a && h.tile <= b), 'empty', i);
      let tail = hits[right.last].time;
      for (let j = first; j <= last; j++) {
        for (const [, hold] of notes[j].lanes) if (hold > 0) tail = Math.max(tail, notes[j].time + hold);
      }
      return { first, last, tile: left.tile, lastTile: right.lastTile, start: left.start, end: hits[right.last].time, tail,
        from: left.time, to: right.time, question: item.question };
    });
  }

  function checkSession(request, session) {
    requireValid(session && session.id === request.session, 'missing');
    const doc = M.fromSession(session, request.keys);
    // fromSession 在键数缺失时会回退到当前键数。提问时不能悄悄换谱或换排法。
    requireValid((request.keys === undefined || request.keys === doc.keys) &&
      (!request.mode || T.modes(doc).includes(request.mode)), 'version');
    return resolve(doc, request.items);
  }

  return { PREFIX, QuestionError, encode, decode, resolve, checkSession };
});
