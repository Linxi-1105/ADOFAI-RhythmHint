using System.Collections.Generic;

namespace RhythmHint.Core;

/// <summary>重开和修改排键时复用上一张谱的难度。只看估算器使用的时间、转角和原始音高。</summary>
public sealed class DifficultyCache
{
    private (double Time, double Angle)[]? _previous;
    private double _rate;
    private DifficultyEstimate _rating;

    public DifficultyEstimate Estimate(IReadOnlyList<TileHit> hits, double playbackRate = 1)
    {
        if (Matches(hits, playbackRate))
        {
            return _rating;
        }

        var result = DifficultyEstimator.Estimate(hits, playbackRate);
        var snapshot = new (double, double)[hits.Count];
        for (var i = 0; i < hits.Count; i++)
        {
            snapshot[i] = (hits[i].Time, hits[i].Angle);
        }

        _previous = snapshot;
        _rate = playbackRate;
        _rating = result;
        return result;
    }

    private bool Matches(IReadOnlyList<TileHit> hits, double rate)
    {
        if (_previous == null || _previous.Length != hits.Count || _rate != rate)
        {
            return false;
        }

        for (var i = 0; i < hits.Count; i++)
        {
            // 缺失的角度用 NaN 表示，Equals 允许两次都缺失。
            if (_previous[i].Time != hits[i].Time || !_previous[i].Angle.Equals(hits[i].Angle))
            {
                return false;
            }
        }

        return true;
    }
}
