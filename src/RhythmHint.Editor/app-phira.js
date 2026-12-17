/* Phira 布局页。每轨存 X 和目标线号，高度与速度属于线，和编辑器里的手序互不影响。 */
(function (App) {
  'use strict';

  const { $, esc, state } = App;
  const P = window.PhiraExport, E = window.ChartExport;
  const panel = $('phiraPanel'), stage = $('phiraStage');
  const colors = ['#ff9651', '#64c8ff', '#bb9aff', '#59d7aa', '#f0c55b', '#fc829f', '#76a4ff', '#d3d972'];
  const color = line => colors[line % colors.length];
  const used = () => [...new Set(config.lines)].sort((a, b) => a - b);
  const option = (val, label) => '<option value="' + val + '">' + esc(label) + '</option>';
  const clamp = (v, half) => Number.isFinite(v) ? Math.min(half, Math.max(-half, v)) : 0;
  let config, labels, cover, dragging, previous;

  function renderStage() {
    const yOf = i => 50 - clamp(config.settings[i].y, P.HALF_HEIGHT) * 50 / P.HALF_HEIGHT;
    const groups = new Map();
    for (const i of used()) {
      const y = yOf(i);
      if (!groups.has(y)) groups.set(y, []);
      groups.get(y).push(i);
    }
    let html = '';
    for (const [y, ids] of groups) {
      html += '<div class="phira-judge" style="top:' + y + '%;--lane:' + color(ids[0]) + '"></div>';
    }
    config.x.forEach((v, i) => {
      const line = config.lines[i], y = yOf(line), x = 50 + clamp(v, P.HALF_WIDTH) * 50 / P.HALF_WIDTH;
      const speed = config.settings[line].speed;
      const title = labels[i] + ' · X ' + v + ' · #' + line;
      // 相同速度下，从上边缘落到高处判定线的时间应当更短。
      const duration = Math.max(0.12, y * 0.12 / (speed > 0 ? speed : 10));
      html += '<div class="phira-guide" style="left:' + x + '%;height:' + y + '%;--lane:' + color(line) + '">'
        + '<i style="animation-duration:' + duration + 's;animation-delay:' + (-duration * (0.1 + i * 0.23)) + 's"></i></div>'
        + '<button class="phira-handle' + (y > 83 ? ' high' : '') + '" data-handle="' + i + '" title="' + esc(title)
        + '" style="left:' + x + '%;top:' + y + '%;--lane:' + color(line) + '"><b>' + esc(labels[i]) + '</b></button>';
    });
    stage.innerHTML = html;
  }

  function renderSettings() {
    const scope = $('phiraScope').value;
    for (const [id, field] of [['phiraY', 'y'], ['phiraSpeed', 'speed']]) {
      const values = (scope === 'all' ? used() : [Number(scope)]).map(i => config.settings[i][field]);
      const same = values.every(v => v === values[0]);
      $(id).placeholder = same ? '' : state.t('phira.mixed');
      $(id).value = same && Number.isFinite(values[0]) ? String(values[0]) : '';
    }
  }
  function renderLines() {
    const scope = $('phiraScope'), previous = scope.value, ids = used();
    scope.innerHTML = option('all', state.t('phira.all')) + ids.map(id => {
      const lanes = labels.filter((_, i) => config.lines[i] === id);
      return option(id, '#' + id + '   ·   ' + lanes.join('  '));
    }).join('');
    scope.value = ids.some(i => String(i) === previous) ? previous : 'all';
    renderSettings();
    renderStage();
  }

  function renderRows() {
    const choices = Array.from({ length: P.LINE_COUNT }, (_, i) => option(i, '#' + i)).join('');
    $('phiraRows').innerHTML = labels.map((label, i) => {
      const name = state.t('keys.laneN', i + 1) + ' · ' + label;
      return '<div class="phira-row" id="phiraRow' + i + '" style="--lane:' + color(config.lines[i]) + '">'
        + '<label for="phiraX' + i + '" title="' + esc(name) + '"><i></i><b>' + esc(label) + '</b></label>'
        + '<input class="input" id="phiraX' + i + '" data-x="' + i + '" type="number" min="-675" max="675" step="any" required'
        + ' list="phiraChoices" aria-label="' + esc(name + ' · X') + '">'
        + '<select class="input" id="phiraLine' + i + '" data-line="' + i + '" aria-label="'
        + esc(name + ' · ' + state.t('phira.line')) + '">' + choices + '</select></div>';
    }).join('');
    labels.forEach((_, i) => {
      $('phiraX' + i).value = String(config.x[i]);
      $('phiraLine' + i).value = String(config.lines[i]);
    });
    renderLines();
  }

  // 只手动复用同键数上次导出的布局。封面、音乐和难度标记始终属于本次导出。
  const storageKey = keys => 'rhythmhint.editor.phira.v1.' + keys;
  function readLayout(keys) {
    const saved = App.readJson(storageKey(keys));
    if (!saved) return null;
    try { P.validate(keys, saved, E.ExportError); } catch { return null; }
    return saved;
  }
  function remember() {
    if (App.writeText(storageKey(labels.length), JSON.stringify(config))) {
      previous = readLayout(labels.length);
      $('phiraPrevious').hidden = !previous;
    }
  }
  function loadLayout(saved) {
    config = P.layout(labels.length);
    if (saved) {
      config.x = saved.x.slice();
      config.lines = saved.lines.slice();
      for (const i of used()) {
        const { y, speed } = saved.settings[i];
        config.settings[i] = { y, speed };
      }
    }
    $('phiraPositions').value = saved ? 'custom' : 'sample';
    $('phiraGrouping').value = saved ? 'custom' : 'main';
    $('phiraScope').value = 'all';
    renderRows();
  }

  function setCover(file) {
    cover = file;
    $('phiraCoverName').textContent = file ? file.name : state.t('phira.defaultCover');
    $('phiraClearCover').hidden = !cover;
  }
  function show(on) {
    if (on && !config) {
      labels = App.shownLabels();
      $('phiraChoices').innerHTML = P.choices.map(x => option(x, String(x))).join('');
      $('phiraLevel').value = state.doc.keys + 'K';
      setCover(null);
      previous = readLayout(labels.length);
      $('phiraPrevious').hidden = !previous;
      loadLayout();
    }
    $('exportDialog').classList.toggle('phira-mode', on);
    panel.hidden = !on;
    $('exportDialog').scrollTop = 0;
    if ($('exportDialog').open) $('exportHeading').focus();
  }
  function clear() {
    config = cover = dragging = previous = null;
    show(false);
  }

  $('phiraPositions').addEventListener('change', e => {
    if (e.target.value === 'custom') { $('phiraX0').focus(); return; }
    config.x = P.positions(labels.length, e.target.value);
    labels.forEach((_, i) => { $('phiraX' + i).value = String(config.x[i]); });
    renderStage();
  });
  $('phiraGrouping').addEventListener('change', e => {
    if (e.target.value === 'custom') { $('phiraLine0').focus(); return; }
    config.lines = P.assignments(labels.length, e.target.value);
    $('phiraScope').value = 'all';
    renderRows();
  });
  $('phiraRows').addEventListener('input', e => {
    if (e.target.dataset.x === undefined) return;
    config.x[Number(e.target.dataset.x)] = e.target.valueAsNumber;
    $('phiraPositions').value = 'custom';
    renderStage();
  });
  $('phiraRows').addEventListener('change', e => {
    if (e.target.dataset.line === undefined) return;
    const i = Number(e.target.dataset.line);
    config.lines[i] = Number(e.target.value);
    $('phiraGrouping').value = 'custom';
    $('phiraRow' + i).setAttribute('style', '--lane:' + color(config.lines[i]));
    renderLines();
  });
  $('phiraScope').addEventListener('change', renderSettings);
  for (const [id, field] of [['phiraY', 'y'], ['phiraSpeed', 'speed']]) {
    $(id).addEventListener('input', e => {
      const scope = $('phiraScope').value;
      config.settings.forEach((s, i) => {
        if (scope === 'all' || i === Number(scope)) s[field] = e.target.valueAsNumber;
      });
      renderStage();
    });
  }

  // 数字框支持精确定位。拖动只改水平位置，垂直位置由判定线控制。
  function move(i, x) {
    const v = +clamp(x, P.HALF_WIDTH).toFixed(2);
    config.x[i] = v;
    $('phiraX' + i).value = String(v);
    $('phiraPositions').value = 'custom';
    renderStage();
  }
  stage.addEventListener('pointerdown', e => {
    const target = e.target.closest('[data-handle]');
    if (!target || e.button !== 0) return;
    const i = Number(target.dataset.handle);
    dragging = { i, x: e.clientX, value: clamp(config.x[i], P.HALF_WIDTH), pointer: e.pointerId };
    stage.setPointerCapture(e.pointerId);
    e.preventDefault();
  });
  stage.addEventListener('pointermove', e => {
    if (!dragging || dragging.pointer !== e.pointerId) return;
    move(dragging.i, dragging.value + (e.clientX - dragging.x) * 2 * P.HALF_WIDTH / stage.clientWidth);
  });
  stage.addEventListener('lostpointercapture', () => { dragging = null; });
  stage.addEventListener('keydown', e => {
    if (!['ArrowLeft', 'ArrowRight'].includes(e.key) || e.target.dataset.handle === undefined) return;
    e.preventDefault();
    const i = Number(e.target.dataset.handle);
    move(i, config.x[i] + (e.key === 'ArrowLeft' ? -1 : 1) * (e.shiftKey ? 10 : 1));
    stage.querySelector('[data-handle="' + i + '"]').focus();
  });
  $('phiraChooseCover').addEventListener('click', () => $('phiraCover').click());
  $('phiraCover').addEventListener('change', e => {
    const file = e.target.files[0];
    e.target.value = '';
    if (file) setCover(file);
  });
  $('phiraClearCover').addEventListener('click', () => setCover(null));
  $('phiraReset').addEventListener('click', () => loadLayout());
  $('phiraPrevious').addEventListener('click', () => loadLayout(previous));

  async function options() {
    P.validate(state.doc.keys, config, E.ExportError);
    const settings = { phira: config, level: $('phiraLevel').value };
    if (cover) {
      const image = cover;
      if (window.createImageBitmap) {
        try { (await window.createImageBitmap(image)).close(); }
        catch { throw new E.ExportError('phira.badCover'); }
      }
      settings.cover = new Uint8Array(await image.arrayBuffer());
    }
    return settings;
  }

  App.phira = { show, clear, options, remember };
})(window.EditorApp);
