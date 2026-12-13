/* 箭头音符（编辑器的音符样式选箭头、或与游戏一致且游戏用箭头时）：方向、外形和烘焙都照游戏
 * （src/RhythmHint.Core/ArrowShape.cs、src/RhythmHint.Mod/NoteSprites.cs 的 BakeArrow），改一边要改另一边；
 * tests/arrow.test.cjs 用几处取样核对外形。外形按像素算有符号距离，比横条、圆形慢得多，所以烘成小画布缓存着画。 */
(function (root) {
  'use strict';

  // 方向，单位度：0 朝上、90 朝右、180 朝下、270 朝左。4K ← ↓ ↑ →；6K ← ↖ ↓ ↑ ↗ →；8K 每只手一套 ← ↓ ↑ →
  const FOUR = [270, 180, 0, 90], SIX = [270, 315, 180, 0, 45, 90];
  const direction = (keys, lane) => keys === 6 && lane >= 0 && lane < 6 ? SIX[lane] : FOUR[((lane % 4) + 4) % 4];

  // 朝上的箭头，坐标在 [-1, 1]，y 朝上（同 ArrowShape 的常数）
  const THICKNESS = 0.61, TIP = 0.86, ARM_LENGTH = 1.11, STEM_HALF_WIDTH = 0.305, STEM_TOP = 0.3, STEM_BOTTOM = -0.84;
  const STEM_CORNER = 0.18, TIP_ROUNDING = 0.05, NOTCH_ROUNDING = 0.06, DIAGONAL = Math.sqrt(0.5);

  /** 点 (x, y) 到箭头边的有符号距离（里面为正）；x 朝右、y 朝下，degrees 见 direction。 */
  function distance(x, y, degrees) {
    const a = degrees * Math.PI / 180, sy = -y;
    return upward(x * Math.cos(a) - sy * Math.sin(a), x * Math.sin(a) + sy * Math.cos(a));
  }

  function upward(px, py) {
    const r = THICKNESS / 2, startX = r * DIAGONAL, startY = TIP - r * DIAGONAL;
    const endX = startX - ARM_LENGTH * DIAGONAL, endY = startY - ARM_LENGTH * DIAGONAL;
    const arms = Math.max(capsule(px, py, startX, startY, endX, endY, r), capsule(px, py, -startX, startY, -endX, endY, r));
    const stem = roundedBox(px, py - (STEM_TOP + STEM_BOTTOM) / 2, STEM_HALF_WIDTH, (STEM_TOP - STEM_BOTTOM) / 2, STEM_CORNER);
    const body = -smoothMin(-arms, -stem, NOTCH_ROUNDING);
    const wedge = (TIP - Math.abs(px) - py) * DIAGONAL;
    return smoothMin(body, wedge, TIP_ROUNDING);
  }

  function capsule(px, py, ax, ay, bx, by, r) {
    const dx = bx - ax, dy = by - ay;
    const t = Math.max(0, Math.min(1, ((px - ax) * dx + (py - ay) * dy) / (dx * dx + dy * dy)));
    return r - Math.hypot(px - ax - t * dx, py - ay - t * dy);
  }

  function roundedBox(px, py, hx, hy, corner) {
    const qx = Math.abs(px) - hx + corner, qy = Math.abs(py) - hy + corner;
    return corner - Math.hypot(Math.max(qx, 0), Math.max(qy, 0)) - Math.min(Math.max(qx, qy), 0);
  }

  function smoothMin(a, b, k) {
    const h = Math.max(0, Math.min(1, 0.5 + 0.5 * (b - a) / k));
    return b + (a - b) * h - k * h * (1 - h);
  }

  // ---------- 烘焙 ----------
  // 窗口大小、键数一变轨道宽就变：按 STEP 个设备像素一档烘、缩放着画，不每帧重烘（同游戏的 ArrowStep）
  const STEP = 4, LIMIT = 240;
  const cache = new Map();
  const clamp01 = v => v < 0 ? 0 : v > 1 ? 1 : v;

  function rgbOf(hex) {
    const n = parseInt(hex.slice(1), 16);
    return [n >> 16 & 255, n >> 8 & 255, n & 255];
  }

  /**
   * part：note（音符：边往里 rim 是白边，往外 rim/2 是暗影）、fill（接收器的底）、ring（接收器的轮廓，粗 rim）。
   * px 是外接正方形的边长、rim 是粗细，都是设备像素。color 是 #rrggbb。画不了（没有画布）时返回 null。
   */
  function bake(part, degrees, color, px, rim) {
    const pad = Math.ceil(rim) + 2, size = px + pad * 2, half = px / 2;
    const canvas = root.document && root.document.createElement('canvas');
    const g = canvas && canvas.getContext('2d');
    const image = g && g.createImageData ? g.createImageData(size, size) : null;
    if (!image || !image.data) return null;
    canvas.width = size;
    canvas.height = size;
    const data = image.data, fill = rgbOf(color);
    for (let y = 0; y < size; y++) {
      for (let x = 0; x < size; x++) {
        const d = distance((x + 0.5 - size / 2) / half, (y + 0.5 - size / 2) / half, degrees) * half; // 离边多少像素，里面为正
        let r = fill[0], gg = fill[1], b = fill[2], a;
        if (part === 'note') {
          const white = clamp01(rim - d + 0.5), body = clamp01(d + 0.5);
          r = (r + (255 - r) * white) * body;
          gg = (gg + (255 - gg) * white) * body;
          b = (b + (255 - b) * white) * body;
          a = clamp01(d + rim * 0.5 + 0.5) * (0.75 + 0.25 * body);
        } else if (part === 'ring') a = clamp01(d + 0.5) * clamp01(rim - d + 0.5);
        else a = clamp01(d + 0.5);
        const i = (y * size + x) * 4;
        data[i] = r; data[i + 1] = gg; data[i + 2] = b; data[i + 3] = a * 255;
      }
    }
    g.putImageData(image, 0, 0);
    return { canvas, px };
  }

  /**
   * 以 (cx, cy) 为中心画一个箭头；size 是外接正方形的边长、rim 是粗细（都是 CSS 像素），dpr 是设备像素比，
   * grow 大于 1 时放大画（命中时轮廓往外扩）。透明度跟着 g.globalAlpha。
   */
  function draw(g, part, degrees, color, cx, cy, size, rim, dpr, grow = 1) {
    const px = size * dpr;
    if (!(px >= 2)) return;
    const step = Math.max(8, Math.ceil(px / STEP) * STEP);
    const rimPx = Math.max(1, rim * dpr * step / px);
    const key = part + '|' + degrees + '|' + color + '|' + step + '|' + Math.round(rimPx * 4);
    let sprite = cache.get(key);
    if (sprite === undefined) {
      if (cache.size >= LIMIT) cache.clear();
      sprite = bake(part, degrees, color, step, rimPx);
      cache.set(key, sprite);
    }
    if (!sprite) return;
    const k = size * grow / sprite.px, w = sprite.canvas.width * k;
    g.drawImage(sprite.canvas, cx - w / 2, cy - w / 2, w, w);
  }

  const api = { direction, distance, draw };
  root.ArrowSprites = api;
  if (typeof module !== 'undefined' && module.exports) module.exports = api;
})(typeof window !== 'undefined' ? window : globalThis);
