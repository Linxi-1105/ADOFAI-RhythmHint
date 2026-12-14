"""校准时序模型。输入由 tools/Difficulty.cs sequence 导出，输出路径须显式给出。"""
import argparse
import csv
import json
import os
import re
import struct
import unicodedata
from pathlib import Path

for name in ("OMP_NUM_THREADS", "OPENBLAS_NUM_THREADS", "MKL_NUM_THREADS"):
    os.environ[name] = "1"

import numpy as np
from scipy.linalg import solve
from scipy.spatial.distance import cdist
from sklearn.model_selection import GroupKFold, GroupShuffleSplit


def group_name(title):
    # 仅用于划分数据，不作为模型输入。常见后缀可以叠加。
    s = re.sub(r"\s+", " ", unicodedata.normalize("NFKC", title).strip().casefold())
    while s:
        base = re.sub(
            r"\s*(?:\([^()]*(?:nerfed|remake|key[s]? limit|judgement limit|4k limit|no limit)[^()]*\)"
            r"|\[(?:featured ver\.|easy|medium|hard|[0-9]+ key)\]|『crown』| nerfed)$", "", s
        ).strip()
        if not base or base == s:
            break
        s = base
    return s


def kernel(a, b):
    d = a.shape[1]
    r = cdist(a, b, "euclidean") / np.sqrt(d)
    return (1 + r) * np.exp(-r) + a @ b.T / d + 1


def fit(x, y, train, test, output=None):
    mean = x[train].mean(0)
    scale = x[train].std(0).clip(min=0.00001)
    z = np.clip((x - mean) / scale, -5, 5)
    offset = y[train].mean()
    weights = solve(kernel(z[train], z[train]) + 0.05 * np.eye(len(train)),
                    y[train] - offset, assume_a="pos")
    if output:
        with output.open("wb") as file:
            file.write(struct.pack("<4siid", b"RHK1", x.shape[1], len(train), offset))
            for arr in (mean, scale, z[train], weights):
                file.write(np.ascontiguousarray(arr, dtype="<f8").tobytes())
    return kernel(z[test], z[train]) @ weights + offset


def tier(scores):
    return np.floor(np.clip(scores, 1, 60) + 0.5).astype(int)


def show(label, target, scores):
    delta = tier(scores) - target
    error = abs(delta)
    print(f"{label}，{len(scores)} 张，平均差 {error.mean():.4f} 档，"
          f"偏差 {delta.mean():+.3f}，差 ≤2 档 {np.mean(error <= 2):.1%}，差 >5 档 {np.mean(error > 5):.1%}")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("csv", type=Path)
    parser.add_argument("index", type=Path, help="校准谱目录的 index.json")
    parser.add_argument("--write", type=Path, help="写入模型文件，省略时只校验")
    args = parser.parse_args()
    index = json.loads(args.index.read_text(encoding="utf-8-sig"))
    with args.csv.open(encoding="utf-8-sig", newline="") as file:
        reader = csv.DictReader(file)
        names = reader.fieldnames[5:]
        rows = list(reader)
    core = Path(__file__).resolve().parents[1] / "src" / "RhythmHint.Core"
    expected = []
    for file, field in (("DifficultyEstimator.cs", "Names"), ("DifficultySequence.cs", "Extra")):
        source = (core / file).read_text(encoding="utf-8")
        block = re.search(field + r" =\s*\{(.*?)\};", source, re.S).group(1)
        expected.extend(re.findall(r'"([^"]+)"', block))
    if names != expected or len(names) != 38 or not rows:
        raise ValueError("特征顺序或数量不符，请用当前版本的 sequence 重新导出")
    x = np.array([[float(r[k]) for k in names] for r in rows])
    y = np.array([int(r["actual"]) for r in rows])
    old = np.array([float(r["score"]) for r in rows])
    groups = np.array([group_name(index[r["id"]]["song"]) for r in rows])
    if not np.isfinite(x).all() or np.any((y < 1) | (y > 60)):
        raise ValueError("输入含无效数值或档位")
    seen = {}
    for row, group in zip(x, groups):
        if seen.setdefault(tuple(row[:15]), group) != group:
            raise ValueError("相同基础特征跨组，请先核对同曲分组")
    train, test = next(GroupShuffleSplit(n_splits=1, random_state=1214, test_size=0.2)
                       .split(x, groups=groups))
    show("按组留出", y[test], fit(x, y, train, test))
    predictions = []
    for seed in range(3):
        p = np.empty(len(y))
        for train, test in GroupKFold(10, shuffle=True, random_state=seed).split(x, groups=groups):
            p[test] = fit(x, y, train, test)
        predictions.append(p)
    show("三轮同曲十折（逐轮统计）", np.tile(y, 3), np.concatenate(predictions))
    all_rows = np.arange(len(x))
    full = fit(x, y, all_rows, all_rows, args.write)
    show("全量拟合（仅核验）", y, full)
    print(f"对比 C# 当前模型，最大分差 {abs(old-full).max():.3g}，不同档位 {np.sum(tier(old) != tier(full))} 张")


if __name__ == "__main__":
    main()

