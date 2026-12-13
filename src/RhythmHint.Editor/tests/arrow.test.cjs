// 箭头音符的外形和方向：和游戏（src/RhythmHint.Core/ArrowShape.cs）逐点一致。
// 下面的期望值是 2026-12-13 用 ArrowShape.Distance 算出来的；改了 C# 的外形要同时改 arrow.js 和这里。
const { test } = require('node:test');
const assert = require('node:assert/strict');
const A = require('../arrow.js');

test('arrow directions match the game', () => {
  assert.deepEqual([0, 1, 2, 3].map(i => A.direction(4, i)), [270, 180, 0, 90]);
  assert.deepEqual([0, 1, 2, 3, 4, 5].map(i => A.direction(6, i)), [270, 315, 180, 0, 45, 90]);
  assert.deepEqual([0, 1, 2, 3, 4, 5, 6, 7].map(i => A.direction(8, i)), [270, 180, 0, 90, 270, 180, 0, 90]);
  assert.equal(A.direction(4, 5), 180, 'lanes past the key count repeat in groups of four');
});

test('arrow shape distances match ArrowShape.Distance', () => {
  const samples = [
    [0, 0, 0, 0.29999999999999993], [0, -0.86, 0, -0.0125], [0.5, 0.2, 90, 0.11313708498984755],
    [-0.3, 0.7, 180, -0.09899494936611675], [0.7, -0.7, 45, -0.11018832957726758], [0.1, 0.9, 315, -0.247367729021006],
    [1, 1, 270, -0.6563607062283692], [-0.6, 0.1, 0, 0.24205844122715703], [0.25, -0.4, 0, 0.13599242404917491],
  ];
  for (const [x, y, d, expected] of samples) assert.ok(Math.abs(A.distance(x, y, d) - expected) < 1e-12, `${x},${y},${d}: ${A.distance(x, y, d)}`);
});

test('drawing without a canvas does nothing instead of throwing', () => {
  let drawn = 0;
  A.draw({ drawImage: () => drawn++ }, 'note', 0, '#f57829', 10, 10, 30, 1.5, 1);
  assert.equal(drawn, 0);
});
