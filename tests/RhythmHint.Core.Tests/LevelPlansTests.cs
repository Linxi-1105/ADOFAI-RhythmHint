using Newtonsoft.Json.Linq;

namespace RhythmHint.Core.Tests;

public sealed class LevelPlansTests
{
    [Theory]
    [InlineData(FingeringStyle.GroupedTime, false)]
    [InlineData(FingeringStyle.Workbench4K, false)]
    [InlineData(FingeringStyle.TimeReset, true)]
    [InlineData(FingeringStyle.ReviewedTime, true)]
    public void UpgradePreservesOldFourKeyProfilesOnlyOnce(FingeringStyle style, bool auto)
    {
        var settings = new Settings { DefaultsRevision = 2, ResetWindowMs = 137,
            UseGroupedTime = style == FingeringStyle.GroupedTime, UseWorkbench4K = style == FingeringStyle.Workbench4K,
            UseReviewedTime = style == FingeringStyle.ReviewedTime };
        Assert.True(settings.MigrateDefaults());
        Assert.Equal(auto, settings.AutoKeyCount);
        Assert.Equal(4, settings.KeyCount);
        Assert.Equal(AccentStrength.Off, settings.ToFingering().Accent);
        Assert.Equal(137, settings.ResetWindowMs);

        settings.AutoKeyCount = true;
        Assert.False(settings.MigrateDefaults());
        Assert.True(settings.AutoKeyCount);
    }

    [Theory]
    [InlineData(.035, .25, 1)]
    [InlineData(.045, .25, 2)]
    [InlineData(.045, .60, 1)]
    [InlineData(.061, .90, 2)]
    public void GroupedTimeUsesTheLevelBeatForPseudoChords(double gap, double levelBeat, int expected)
    {
        var hits = new[] { new TileHit(1, 0, Angle: 180), new TileHit(2, gap, Angle: 22.5) };
        var options = new FingeringOptions { LevelBeat = levelBeat };
        var plans = Create(hits, options);
        foreach (var keys in KeyLayout.Modes)
        {
            var notes = plans.Automatic(keys);
            Assert.Equal(expected, notes.Count);
            Assert.Equal(2, notes.Sum(n => n.Lanes.Count));
            Assert.Equal(2, notes.Last().LastTileIndex);
        }
    }

    [Fact]
    public void EveryEditorVariantGetsItsOwnReferencesAndOnlySameKeyFiles()
    {
        var hits = Enumerable.Range(1, 24).Select(i => new TileHit(i, i * .05, Angle: 90)).ToArray();
        var options = new FingeringOptions { LevelBeat = .375 };
        var plans = Create(hits, options);
        var files = KeyLayout.Modes.Select(k => new FingeringCandidate(k + "K.json",
            CustomFingering.From(hits, plans.Automatic(k), false, k))).ToList();
        var variants = files.Select(f => new SessionVariant { Fingering = f.File }).ToList();
        foreach (var v in variants)
        {
            plans.AddReferences(v, files);
            var k = v.Fingering.Keys;
            Assert.Same(plans.Automatic(k), v.Standard);
            Assert.Equal(k == 4 ? 3 : 1, v.AdditionalReferences.Count);
            Assert.Equal(k == 4, v.AdditionalReferences.ContainsKey("accentRegular"));
            Assert.Equal(k == 4, v.AdditionalReferences.ContainsKey("accentHigh"));
            Assert.Equal("file:" + k + "K.json", Assert.Single(v.AdditionalReferences.Keys, id => id.StartsWith("file:")));
            Assert.All(v.AdditionalReferences.Values.SelectMany(list => list), n =>
                Assert.All(n.Lanes.Keys, lane => Assert.InRange(lane, 0, k - 1)));
        }

        var script = new EditorSession
        {
            Fingering = variants[0].Fingering,
            Standard = variants[0].Standard,
            AdditionalReferences = variants[0].AdditionalReferences,
            Variants = variants.Skip(1).ToArray(),
        }.ToScript();
        var json = JObject.Parse(script[script.IndexOf('{')..(script.LastIndexOf('}') + 1)]);
        Assert.Equal(new[] { "standard", "accentRegular", "accentHigh", "file:4K.json" },
            ((JObject)json["references"]!).Properties().Select(p => p.Name));
        Assert.NotNull(json["references"]!["file:4K.json"]);
        Assert.NotNull(json["variants"]![0]!["references"]!["file:6K.json"]);
        Assert.NotNull(json["variants"]![1]!["references"]!["file:8K.json"]);
    }

    [Fact]
    public void FourKeyPluginNeverChangesWideLayoutsOrTheCallersOptions()
    {
        var hits = Enumerable.Range(1, 16).Select(i => new TileHit(i, i * .15, Angle: 90)).ToArray();
        var options = new FingeringOptions { Accent = AccentStrength.High };
        var plans = Create(hits, options);
        Assert.Same(plans.For(AccentStrength.High, 4), plans.Automatic(4));
        Assert.NotSame(plans.For(AccentStrength.Off, 4), plans.Automatic(4));
        foreach (var keys in new[] { 6, 8 })
            Assert.Same(plans.For(AccentStrength.Off, keys), plans.Automatic(keys));
        Assert.Equal(AccentStrength.High, options.Accent);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void OnlyBoundLanesMoveAcrossStylesAndLayoutSizes(bool leftHanded)
    {
        var hits = Enumerable.Range(1, 32).Select(i => new TileHit(i, i < 20 ? i * .045 : 1 + (i - 20) * .35, Angle: 180)).ToArray();
        var s = new Settings { LeftHanded = leftHanded };
        var original = Create(hits, s.ToFingering());
        s.SwapRoles(4, 1);
        s.SwapRoles(6, 0);
        s.SwapRoles(8, 1);
        var custom = Create(hits, s.ToFingering());
        foreach (var (keys, a, b) in new[] { (4, 2, 3), (6, 1, 2), (8, 4, 5) })
        foreach (var style in Enum.GetValues<AccentStrength>())
        {
            var before = original.For(style, keys);
            var after = custom.For(style, keys);
            Assert.Equal(before.Count, after.Count);
            for (var i = 0; i < before.Count; i++)
            {
                var n = before[i];
                Assert.Equal((n.TileIndex, n.LastTileIndex, n.Time), (after[i].TileIndex, after[i].LastTileIndex, after[i].Time));
                Assert.Equal(n.Lanes.Select(p => (p.Key == a ? b : p.Key == b ? a : p.Key, p.Value)).Order(),
                    after[i].Lanes.Select(p => (p.Key, p.Value)));
            }
        }
    }

    private static LevelPlans Create(TileHit[] hits, FingeringOptions options)
    {
        var path = hits.Select(h => new PathPoint(h.TileIndex, h.TileIndex, 0, h.Time, true, Math.PI, 0)).ToArray();
        return new LevelPlans(hits, options, path);
    }
}
