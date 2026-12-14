using System;
using System.Linq;
using RhythmHint.Core;
using Xunit;

namespace RhythmHint.Core.Tests;

/// <summary>设置窗口回放页的分组、搜索、筛选和排序（2026-12-14 回放页重做）。</summary>
public class ReplayShelfTests
{
    private static ReplaySummary Run(string level, int hour, string result = "died", double accuracy = 0.95, int endFloor = 10,
        bool keep = false, string difficulty = "", string title = "") => new()
        {
            Path = $"{level}-{hour}.json",
            LevelPath = level,
            Title = title,
            RecordedAt = new DateTime(2026, 12, 14, hour, 0, 0),
            Result = result,
            Accuracy = accuracy,
            EndFloor = endFloor,
            FloorCount = 101,
            Keep = keep,
            Difficulty = difficulty,
        };

    [Fact]
    public void CurrentLevelComesFirstThenNewestPlayed()
    {
        var runs = new[] { Run(@"C:\a.adofai", 10), Run(@"C:\b.adofai", 12), Run(@"C:\c.adofai", 11), Run(@"C:\A.ADOFAI", 9) };

        var levels = ReplayShelf.Group(runs, currentLevel: @"c:\a.adofai");

        Assert.Equal(new[] { @"C:\a.adofai", @"C:\b.adofai", @"C:\c.adofai" }, levels.Select(l => l.LevelPath));
        Assert.True(levels[0].Current);
        Assert.Equal(new[] { 10, 9 }, levels[0].Runs.Select(r => r.RecordedAt.Hour)); // 一关里新的在前，路径不分大小写
        Assert.False(levels[1].Current);
    }

    [Fact]
    public void TitleFallsBackToTheLevelFileOrItsFolder()
    {
        var levels = ReplayShelf.Group(new[]
        {
            Run(@"C:\levels\Song\main.adofai", 10), Run(@"C:\x.adofai", 11, title: "Artist - Song"), Run(@"C:\levels\Other\Named.adofai", 9),
        });

        Assert.Equal("Artist - Song", levels[0].Title);
        Assert.Equal("Song", levels[1].Title); // main、level 这类默认名用文件夹名（2026-12-14）
        Assert.Equal("Named", levels[2].Title);
    }

    [Fact]
    public void TierComesFromTheLiveEstimateOrTheNewestRunThatRecordedOne()
    {
        var runs = new[] { Run("a", 12), Run("a", 11, difficulty: "U4"), Run("a", 10, difficulty: "G2"), Run("b", 9), Run("c", 8, difficulty: "P15") };

        var levels = ReplayShelf.Group(runs, currentLevel: "c", currentTier: DifficultyTiers.Parse("G12"));

        Assert.Equal(DifficultyTiers.Parse("G12"), levels.Single(l => l.LevelPath == "c").Tier); // 正在这一关里：用正在显示的估算
        Assert.Equal(DifficultyTiers.Parse("U4"), levels.Single(l => l.LevelPath == "a").Tier);  // 最近一局没记，用再早一局的
        Assert.Equal(0, levels.Single(l => l.LevelPath == "b").Tier);                             // 以前的回放都没记
    }

    [Fact]
    public void BestIsTheMostAccurateWinOrTheFarthestDeath()
    {
        var level = ReplayShelf.Group(new[] { Run("a", 9, "won", 0.97), Run("a", 10, "won", 0.99), Run("a", 11, endFloor: 80) })[0];
        Assert.Equal(0.99, level.BestWon!.Accuracy);
        Assert.Equal(80, level.Farthest!.EndFloor);

        var died = ReplayShelf.Group(new[] { Run("b", 9, endFloor: 30), Run("b", 10, endFloor: 70), Run("b", 11, "quit", endFloor: 90) })[0];
        Assert.Null(died.BestWon);
        Assert.Equal(70, died.Farthest!.EndFloor); // 中途退出的不算
    }

    [Fact]
    public void FiltersAndSortsTheRunsOfALevel()
    {
        var level = ReplayShelf.Group(new[]
        {
            Run("a", 9, "won", 0.96), Run("a", 10, accuracy: 0.99, keep: true), Run("a", 11, "won", 0.98), Run("a", 12, "quit"),
        })[0];

        Assert.Equal(new[] { 12, 11, 10, 9 }, ReplayShelf.Runs(level, ReplayFilter.All, ReplaySort.Newest).Select(r => r.RecordedAt.Hour));
        Assert.Equal(new[] { 11, 9 }, ReplayShelf.Runs(level, ReplayFilter.Won, ReplaySort.Newest).Select(r => r.RecordedAt.Hour));
        Assert.Equal(new[] { 10 }, ReplayShelf.Runs(level, ReplayFilter.Died, ReplaySort.Newest).Select(r => r.RecordedAt.Hour));
        Assert.Equal(new[] { 10 }, ReplayShelf.Runs(level, ReplayFilter.Kept, ReplaySort.Newest).Select(r => r.RecordedAt.Hour));
        // 通关的在前，再按准确率
        Assert.Equal(new[] { 11, 9, 10, 12 }, ReplayShelf.Runs(level, ReplayFilter.All, ReplaySort.Accuracy).Select(r => r.RecordedAt.Hour));
    }

    [Fact]
    public void SearchMatchesEveryWordInTheTitleOrFileName()
    {
        var levels = ReplayShelf.Group(new[]
        {
            Run(@"C:\l\avantgarde.adofai", 9, title: "Camellia - Avantgarde"),
            Run(@"C:\l\feral.adofai", 10, title: "Feral [Hard]"),
            Run(@"C:\l\rjx.adofai", 11),
        });

        Assert.Equal(3, ReplayShelf.Search(levels, "  ").Count);
        Assert.Equal("Camellia - Avantgarde", ReplayShelf.Search(levels, "AVANT").Single().Title);
        Assert.Equal("Camellia - Avantgarde", ReplayShelf.Search(levels, "camellia\u3000garde").Single().Title); // 全角空格也分词
        Assert.Equal(@"C:\l\rjx.adofai", ReplayShelf.Search(levels, "rjx").Single().LevelPath);                   // 没有标题时按文件名
        Assert.Empty(ReplayShelf.Search(levels, "feral avant"));
    }
}
