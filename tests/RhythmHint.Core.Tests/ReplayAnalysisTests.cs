using System;
using System.Linq;
using RhythmHint.Core;
using Xunit;

namespace RhythmHint.Core.Tests;

public class ReplayAnalysisTests
{
    /// <summary>两个键交替打 60 下：J 平均偏慢 10、F 平均偏快 2；中间一下太快没前进（空按 Q）；一下自动砖。</summary>
    private static ReplayRecording Sample()
    {
        var recording = new ReplayRecording();
        for (var i = 0; i < 60; i++)
        {
            var t = 1 + i * 0.25;
            var label = i % 2 == 0 ? "J" : "F";
            var ms = i % 2 == 0 ? 10 + (i % 4 == 0 ? 2 : -2) : -2;
            recording.Keys.Add(new ReplayKey { T = t, Down = true, Key = i % 2, Label = label });
            recording.Hits.Add(new ReplayHit { Floor = i + 1, T = t, Ms = ms, Margin = "Perfect", Advanced = true, KeyIndex = recording.Keys.Count - 1 });
            if (i == 30)
            {
                recording.Keys.Add(new ReplayKey { T = t + 0.1, Down = true, Key = 9, Label = "Q" });
                recording.Hits.Add(new ReplayHit { Floor = i + 2, T = t + 0.1, Ms = -150, Margin = "TooEarly", Advanced = false, KeyIndex = recording.Keys.Count - 1 });
            }
        }

        recording.Hits.Add(new ReplayHit { Floor = 99, T = 50, Margin = "Auto", Advanced = true });
        recording.Hits[10].Margin = "VeryLate";
        recording.Hits[10].Ms = 50;
        return recording;
    }

    [Fact]
    public void SkipsAutoTilesAndKeepsGhostPresses()
    {
        var analysis = new ReplayAnalysis(Sample());
        Assert.Equal(61, analysis.Presses.Count);
        Assert.Equal(1, analysis.GhostCount);
        Assert.True(analysis.Presses.Select(p => p.T).SequenceEqual(analysis.Presses.Select(p => p.T).OrderBy(t => t)));
        Assert.Equal("Q", analysis.Presses.Single(p => p.Ghost).Key);
    }

    [Fact]
    public void MeanAndSpreadIgnoreGhosts()
    {
        var analysis = new ReplayAnalysis(Sample());
        Assert.Equal(60, analysis.StatCount);
        Assert.InRange(analysis.Mean, 4.0, 5.5);
        Assert.True(analysis.Spread > 0);
        Assert.Equal((int)Math.Round(analysis.Mean), analysis.SuggestedOffset);
    }

    [Fact]
    public void KeysAreSortedByPressesAndWorstKeyIsTheSlowOne()
    {
        var analysis = new ReplayAnalysis(Sample());
        Assert.Equal(new[] { "F", "J", "Q" }, analysis.Keys.Select(k => k.Key).ToArray());
        Assert.Equal("J", analysis.WorstKey?.Key);
        Assert.True(analysis.WorstKey!.Mean > 8);
        Assert.Equal(0, analysis.Keys.Single(k => k.Key == "Q").Hits);
    }

    [Fact]
    public void LatestImperfectHoldsUntilTheNextOne()
    {
        var analysis = new ReplayAnalysis(Sample());
        var veryLate = analysis.Presses.Single(p => p.Judgment == Judgment.VeryLate);
        Assert.Equal(veryLate.Index, analysis.LatestImperfect(veryLate.T + 1.0));
        var ghost = analysis.Presses.Single(p => p.Ghost);
        Assert.Equal(ghost.Index, analysis.LatestImperfect(ghost.T + 0.05));
        // 6 秒内全部完美时没有可显示的
        Assert.Equal(-1, analysis.LatestImperfect(ghost.T + 7.0));
    }

    [Fact]
    public void GroupsNearSimultaneousPresses()
    {
        // 没有按键的判定是自动砖这类星球自己前进的，不算一下（2026-12-14），这里每一下都给上按键
        var recording = new ReplayRecording();
        foreach (var (floor, t, ms) in new[] { (1, 1.000, 1), (2, 1.019, 8), (3, 1.300, 0) })
        {
            recording.Keys.Add(new ReplayKey { T = t, Down = true, Label = "J" });
            recording.Hits.Add(new ReplayHit { Floor = floor, T = t, Ms = ms, Margin = "Perfect", Advanced = true, KeyIndex = recording.Keys.Count - 1 });
        }
        var analysis = new ReplayAnalysis(recording);
        Assert.Equal(2, analysis.GroupAt(1).Count);
        Assert.Single(analysis.GroupAt(2));
        Assert.Empty(analysis.GroupAt(5));
    }

    [Fact]
    public void MistakeNavigationSkipsTheCurrentOne()
    {
        var analysis = new ReplayAnalysis(Sample());
        var veryLate = analysis.Presses.Single(p => p.Judgment == Judgment.VeryLate).T;
        var ghost = analysis.Presses.Single(p => p.Ghost).T;
        Assert.Equal(veryLate, analysis.NextMistake(0, 1));
        Assert.Equal(ghost, analysis.NextMistake(veryLate, 1));
        Assert.Equal(veryLate, analysis.NextMistake(ghost, -1));
        Assert.Null(analysis.NextMistake(ghost, 1));
    }

    [Fact]
    public void HistogramClampsToTheEnds()
    {
        var analysis = new ReplayAnalysis(Sample());
        var bins = analysis.Histogram(12, 60);
        Assert.Equal(60, bins.Sum());
        Assert.True(bins[6] > 0);
    }

    [Fact]
    public void TimelineImageDrawsTheCenterLineAndTheDeathMarker()
    {
        var recording = Sample();
        recording.EndT = 16;
        recording.Result = "died";
        var analysis = new ReplayAnalysis(recording);
        const int w = 400, h = 46;
        var pixels = ReplayTimelineImage.Render(analysis, 20, w, h);
        Assert.Equal(w * h * 4, pixels.Length);
        byte AlphaAt(int x, int y) => pixels[(((y * w) + x) * 4) + 3];
        Assert.True(AlphaAt(10, (h - 1) / 2) > 0);                  // 中线
        var deathX = (int)Math.Round(16 / 20.0 * (w - 1));
        Assert.True(pixels[(((h / 2 * w) + deathX) * 4)] > 200);    // 死亡红线（红色通道）
        Assert.Equal(0, AlphaAt(w - 3, 2));                         // 结尾之后的上方是空的
    }

    [Fact]
    public void TimelineOfACheckpointRunStartsJustBeforeItsFirstHit()
    {
        var fromZero = Sample();
        Assert.Equal(0, ReplayTimelineImage.StartOf(fromZero));

        var fromCheckpoint = Sample();
        fromCheckpoint.StartFloor = 723;
        var first = fromCheckpoint.Hits[0].T;
        Assert.Equal(Math.Max(0, first - 2), ReplayTimelineImage.StartOf(fromCheckpoint));

        // 从 start 画起：死亡红线按 (t - start) / (length - start) 落位
        fromCheckpoint.EndT = 16;
        fromCheckpoint.Result = "died";
        const int w = 400, h = 46;
        var pixels = ReplayTimelineImage.Render(new ReplayAnalysis(fromCheckpoint), 20, w, h, 8);
        var deathX = (int)Math.Round((16 - 8) / (20.0 - 8) * (w - 1));
        Assert.True(pixels[(((h / 2 * w) + deathX) * 4)] > 200);
    }

    [Fact]
    public void CurveHasOnePointPerHit()
    {
        var analysis = new ReplayAnalysis(Sample());
        var curve = analysis.Curve();
        Assert.Equal(60, curve.Count);
        Assert.All(curve, point => Assert.InRange(point.Mean, -60, 60));
    }
}
