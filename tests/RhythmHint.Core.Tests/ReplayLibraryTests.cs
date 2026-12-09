using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using RhythmHint.Core;
using Xunit;

namespace RhythmHint.Core.Tests;

public sealed class ReplayLibraryTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "rhythmhint-replay-tests-" + Guid.NewGuid().ToString("N"));

    public ReplayLibraryTests() => Directory.CreateDirectory(_folder);

    public void Dispose() => Directory.Delete(_folder, true);

    private static ReplayRecording Recording(string title, string level, DateTime at, string result = "died") => new()
    {
        ModVersion = "2.0.0",
        LevelPath = level,
        LevelHash = "hash",
        Title = title,
        RecordedAt = at,
        StartFloor = 3,
        Speed = 1.2,
        Result = result,
        EndFloor = 51,
        EndT = 42.5,
        FloorCount = 101,
        Accuracy = 0.9876,
        SongLength = 120,
        Keys = new List<ReplayKey> { new() { T = 1, Down = true, Key = 30, Label = "A" }, new() { T = 1.1, Down = false, Key = 30, Label = "A" } },
        Hits = new List<ReplayHit> { new() { Floor = 4, T = 1, Ms = -3, Margin = "Perfect", Advanced = true, KeyIndex = 0 } },
    };

    private string Save(ReplayRecording r)
    {
        var path = Path.Combine(_folder, ReplayLibrary.FileName(r));
        r.Save(path);
        return path;
    }

    [Fact]
    public void SummaryReadsEveryHeaderFieldWithoutKeysAndHits()
    {
        var at = new DateTime(2026, 12, 9, 10, 20, 30, DateTimeKind.Local);
        var path = Save(Recording("Artist - Song", @"C:\levels\a\main.adofai", at));

        var s = ReplayLibrary.Summary(path);

        Assert.NotNull(s);
        Assert.Equal(path, s!.Path);
        Assert.Equal("2.0.0", s.ModVersion);
        Assert.Equal(@"C:\levels\a\main.adofai", s.LevelPath);
        Assert.Equal("Artist - Song", s.Title);
        Assert.Equal(at, s.RecordedAt);
        Assert.Equal(3, s.StartFloor);
        Assert.Equal(1.2, s.Speed);
        Assert.True(s.Died);
        Assert.False(s.Won);
        Assert.Equal(51, s.EndFloor);
        Assert.Equal(42.5, s.EndT);
        Assert.Equal(0.9876, s.Accuracy);
        Assert.Equal(120, s.SongLength);
        Assert.Equal(0.51, s.Progress, 6);
    }

    [Fact]
    public void ListIsNewestFirstAndFiltersByLevel()
    {
        Save(Recording("A", @"C:\l\a.adofai", new DateTime(2026, 12, 9, 10, 0, 0)));
        Save(Recording("B", @"C:\l\b.adofai", new DateTime(2026, 12, 9, 11, 0, 0)));
        Save(Recording("A", @"C:\L\A.adofai", new DateTime(2026, 12, 9, 12, 0, 0), "won"));

        var all = ReplayLibrary.List(_folder);
        var a = ReplayLibrary.List(_folder, levelPath: @"c:\l\a.adofai");

        Assert.Equal(new[] { 12, 11, 10 }, all.Select(s => s.RecordedAt.Hour));
        Assert.Equal(new[] { 12, 10 }, a.Select(s => s.RecordedAt.Hour));
        Assert.True(ReplayLibrary.Latest(_folder, @"C:\l\a.adofai")!.Won);
        Assert.Single(ReplayLibrary.List(_folder, 1));
    }

    [Fact]
    public void SkipsFilesThatAreNotReplaysOrFromNewerVersions()
    {
        Save(Recording("A", "a", new DateTime(2026, 12, 9, 10, 0, 0)));
        File.WriteAllText(Path.Combine(_folder, "20261209-110000 other.json"), "{\"format\":\"rhythmhint-fingering\",\"schemaVersion\":1}");
        File.WriteAllText(Path.Combine(_folder, "20261209-120000 newer.json"), "{\"format\":\"rhythmhint-replay\",\"schemaVersion\":99,\"title\":\"X\"}");
        File.WriteAllText(Path.Combine(_folder, "20261209-130000 broken.json"), "{\"format\":\"rhythmhint-rep");

        var list = ReplayLibrary.List(_folder);

        Assert.Single(list);
        Assert.Equal("A", list[0].Title);
    }

    [Fact]
    public void MissingFolderIsEmpty() => Assert.Empty(ReplayLibrary.List(Path.Combine(_folder, "none")));

    [Fact]
    public void LoadRoundTripsKeysAndHits()
    {
        var path = Save(Recording("A", "a", new DateTime(2026, 12, 9, 10, 0, 0)));

        var r = ReplayLibrary.Load(path);

        Assert.Equal(2, r.Keys.Count);
        Assert.Equal("Perfect", r.Hits[0].Margin);
    }

    [Fact]
    public void FileNameDropsInvalidCharactersAndLimitsLength()
    {
        var at = new DateTime(2026, 12, 9, 1, 2, 3);
        Assert.Equal("20261209-010203 A_B _ C.json", ReplayLibrary.FileName(Recording("A/B : C", "a", at)));
        Assert.Equal("20261209-010203.json", ReplayLibrary.FileName(Recording("  ", "a", at)));
        Assert.True(ReplayLibrary.FileName(Recording(new string('x', 200), "a", at)).Length <= "20261209-010203 ".Length + 60 + ".json".Length);
    }
}
