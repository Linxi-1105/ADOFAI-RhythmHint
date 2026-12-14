using System;
using System.Collections.Generic;
using System.Linq;

namespace RhythmHint.Core;

/// <summary>
/// 回放里玩家的一下：按下（或长按结尾的松开，<see cref="Release"/>），以及不死模式下的漏按（没有按键）。
/// 自动砖、中旋这类星球自己前进的不算（2026-12-14 用户：要考虑游戏里各种特殊砖）。
/// </summary>
/// <param name="Index">在 <see cref="ReplayAnalysis.Presses"/> 里的序号。</param>
/// <param name="T">按下时的歌曲时间（秒）。</param>
/// <param name="Ms">偏差（毫秒，正值偏慢）。</param>
/// <param name="Judgment">判定。</param>
/// <param name="Floor">打的砖；没打中砖（太快没前进、过载）时是它本来要打的砖。</param>
/// <param name="Key">键名；不知道时为空。</param>
/// <param name="Advanced">让星球前进了（打中砖）。</param>
public sealed record ReplayPress(int Index, double T, double Ms, Judgment Judgment, int Floor, string Key, bool Advanced)
{
    /// <summary>没打中砖的按键（太快没前进、过载）。</summary>
    public bool Ghost => !Advanced;

    public int Severity => JudgmentRules.Severity(Judgment);

    /// <summary>长按砖结尾判的松开（不是按下）。</summary>
    public bool Release { get; init; }

    /// <summary>
    /// 有真实按下时刻、偏差可以算进平均和分布的：打中了砖、不是长按结尾的松开、不是漏按和过载
    /// （漏按没有按下，「偏差」是星球越过砖的时刻；过载的那一下不是打砖的时机）。
    /// </summary>
    public bool Timed => Advanced && !Release && Judgment is not (Judgment.Miss or Judgment.Overload);
}

/// <summary>一个键的统计。</summary>
public sealed record ReplayKeyStat(string Key, int Presses, int Hits, double Mean, double Spread);

/// <summary>
/// 回放的统计（右侧卡片、进度条曲线、本局总结用）。只看录下来的数据，算一次。
/// 偏差的平均和稳定度（标准差）只算有真实按下时刻的（<see cref="ReplayPress.Timed"/>）、偏差在 ±100 毫秒内的，离谱的几下不把平均拉偏。
/// </summary>
public sealed class ReplayAnalysis
{
    /// <summary>算平均、稳定度时只取这个范围内的偏差（毫秒）。</summary>
    public const double StatRange = 100;

    /// <summary>「最需要注意的键」至少要打中这么多下才比较，免得偶尔按几下的键排在前面。</summary>
    public const int MinHitsForKey = 15;

    private readonly List<ReplayPress> _presses = new();

    public ReplayAnalysis(ReplayRecording recording)
    {
        Recording = recording;
        foreach (var hit in recording.Hits.OrderBy(h => h.T))
        {
            if (JudgmentRules.FromGameName(hit.Margin) is not Judgment judgment)
            {
                continue;
            }

            var linked = hit.KeyIndex >= 0 && hit.KeyIndex < recording.Keys.Count ? recording.Keys[hit.KeyIndex] : null;
            if (linked == null && judgment is not (Judgment.Miss or Judgment.Overload))
            {
                continue; // 没有对应按键的普通判定：自动砖等星球自己前进的，不是玩家按的
            }

            _presses.Add(new ReplayPress(_presses.Count, hit.T, hit.Ms, judgment, hit.Floor, linked?.Label ?? string.Empty, hit.Advanced)
            {
                Release = linked is { Down: false },
            });
        }

        var stat = _presses.Where(p => p.Timed && Math.Abs(p.Ms) <= StatRange).Select(p => p.Ms).ToList();
        StatCount = stat.Count;
        Mean = stat.Count > 0 ? stat.Average() : 0;
        Spread = stat.Count > 1 ? Math.Sqrt(stat.Sum(v => (v - Mean) * (v - Mean)) / stat.Count) : 0;
        foreach (var press in _presses)
        {
            Counts[press.Judgment] = Counts.TryGetValue(press.Judgment, out var n) ? n + 1 : 1;
        }

        GhostCount = _presses.Count(p => p.Ghost);
        Keys = BuildKeys(recording, _presses);
        WorstKey = Keys.Where(k => k.Hits >= MinHitsForKey).OrderByDescending(k => Math.Abs(k.Mean)).FirstOrDefault();
    }

    public ReplayRecording Recording { get; }

    public IReadOnlyList<ReplayPress> Presses => _presses;

    /// <summary>参与平均、稳定度的下数。</summary>
    public int StatCount { get; }

    /// <summary>平均偏差（毫秒，正值偏慢）。</summary>
    public double Mean { get; }

    /// <summary>稳定度：偏差的标准差（毫秒，越小越稳）。</summary>
    public double Spread { get; }

    public Dictionary<Judgment, int> Counts { get; } = new();

    public int GhostCount { get; }

    /// <summary>各键，按按下次数从多到少。</summary>
    public IReadOnlyList<ReplayKeyStat> Keys { get; }

    /// <summary>平均偏差离 0 最远的键（至少打中 <see cref="MinHitsForKey"/> 下）；没有时为 null。</summary>
    public ReplayKeyStat? WorstKey { get; }

    /// <summary>
    /// 建议的输入偏移调整（毫秒，正值表示调大）：平均偏慢就调大，让判定往后挪。
    /// 下数太少（不到 50）或平均不到 3 毫秒时不建议，为 0。
    /// </summary>
    public int SuggestedOffset => StatCount >= 50 && Math.Abs(Mean) >= 3 ? (int)Math.Round(Mean) : 0;

    /// <summary>不完美得较厉害的（快、慢及更差）和没打中砖的，按时间先后（上一处、下一处失误用）。</summary>
    public IEnumerable<ReplayPress> Mistakes => _presses.Where(p => p.Severity >= 2 || p.Ghost);

    /// <summary>偏差最大的几下（按偏差大小选，按时间先后排）。</summary>
    public IReadOnlyList<ReplayPress> Worst(int count) =>
        _presses.Where(p => p.Timed).OrderByDescending(p => Math.Abs(p.Ms)).Take(count).OrderBy(p => p.T).ToList();

    /// <summary>偏差分布：bins 个格子，覆盖 ±range 毫秒，范围外的算进两端。</summary>
    public int[] Histogram(int bins, double range)
    {
        var result = new int[bins];
        foreach (var press in _presses)
        {
            if (!press.Timed)
            {
                continue;
            }

            var bin = (int)Math.Floor((Math.Max(-range, Math.Min(range - 1e-9, press.Ms)) + range) / (2 * range) * bins);
            result[Math.Max(0, Math.Min(bins - 1, bin))]++;
        }

        return result;
    }

    /// <summary>进度条上的偏差曲线：每一下前后各 halfWindow 下的滑动平均（只取 ±60 毫秒内的）。</summary>
    public IReadOnlyList<(double T, double Mean)> Curve(int halfWindow = 12)
    {
        var hits = _presses.Where(p => p.Timed).ToList();
        var result = new List<(double, double)>(hits.Count);
        for (var i = 0; i < hits.Count; i++)
        {
            double sum = 0;
            var n = 0;
            for (var j = Math.Max(0, i - halfWindow); j < Math.Min(hits.Count, i + halfWindow); j++)
            {
                if (Math.Abs(hits[j].Ms) <= 60)
                {
                    sum += hits[j].Ms;
                    n++;
                }
            }

            result.Add((hits[i].T, n > 0 ? sum / n : 0));
        }

        return result;
    }

    /// <summary>歌曲时间 t 之前（含）的最后一下；没有时 −1。</summary>
    public int LastAt(double t)
    {
        int lo = 0, hi = _presses.Count - 1, found = -1;
        while (lo <= hi)
        {
            var mid = (lo + hi) / 2;
            if (_presses[mid].T <= t + 1e-9)
            {
                found = mid;
                lo = mid + 1;
            }
            else
            {
                hi = mid - 1;
            }
        }

        return found;
    }

    /// <summary>和第 index 下几乎同时按的几下（双押砖、伪双押、附近多按的键）：相邻两下间隔不到 window 秒的连成一组，最多 max 下。</summary>
    public IReadOnlyList<ReplayPress> GroupAt(int index, double window = 0.045, int max = 4)
    {
        if (index < 0 || index >= _presses.Count)
        {
            return Array.Empty<ReplayPress>();
        }

        int a = index, b = index;
        while (a > 0 && _presses[a].T - _presses[a - 1].T < window)
        {
            a--;
        }

        while (b < _presses.Count - 1 && _presses[b + 1].T - _presses[b].T < window)
        {
            b++;
        }

        return _presses.Skip(a).Take(Math.Min(max, b - a + 1)).ToList();
    }

    /// <summary>
    /// 播放时右侧卡片显示的那一下：t 之前 lookback 秒内最近一处不完美（含没打中砖的）；这段全部完美时 −1。
    /// 播放中卡片停在它上面，不跟着每一下刷新（2026-12-09 定的第四版：播放时不能飞速变化）。
    /// </summary>
    public int LatestImperfect(double t, double lookback = 6)
    {
        for (var i = LastAt(t); i >= 0 && t - _presses[i].T <= lookback; i--)
        {
            if (_presses[i].Severity >= 1 || _presses[i].Ghost)
            {
                return i;
            }
        }

        return -1;
    }

    /// <summary>下一处 / 上一处失误（快、慢及更差，或没打中砖）的时间；没有时 null。</summary>
    public double? NextMistake(double t, int direction, double gap = 0.05)
    {
        if (direction > 0)
        {
            return Mistakes.Where(p => p.T > t + gap).Select(p => (double?)p.T).FirstOrDefault();
        }

        return Mistakes.Where(p => p.T < t - gap).Select(p => (double?)p.T).LastOrDefault();
    }

    private static List<ReplayKeyStat> BuildKeys(ReplayRecording recording, List<ReplayPress> presses)
    {
        var downs = recording.Keys.Where(k => k.Down && k.Label.Length > 0).GroupBy(k => k.Label).ToDictionary(g => g.Key, g => g.Count());
        var result = new List<ReplayKeyStat>();
        foreach (var pair in downs)
        {
            var key = pair.Key;
            var count = pair.Value;
            var hits = presses.Where(p => p.Key == key && p.Timed && Math.Abs(p.Ms) <= StatRange).Select(p => p.Ms).ToList();
            var mean = hits.Count > 0 ? hits.Average() : 0;
            var spread = hits.Count > 1 ? Math.Sqrt(hits.Sum(v => (v - mean) * (v - mean)) / hits.Count) : 0;
            result.Add(new ReplayKeyStat(key, count, hits.Count, mean, spread));
        }

        return result.OrderByDescending(k => k.Presses).ThenBy(k => k.Key, StringComparer.Ordinal).ToList();
    }
}
