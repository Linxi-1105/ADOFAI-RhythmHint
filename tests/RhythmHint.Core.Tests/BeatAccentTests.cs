using RhythmHint.Core;

namespace RhythmHint.Core.Tests;

/// <summary>用间隔、原谱进砖方向和相对速度构造小段。生产代码不读歌名、砖号或审核稿。</summary>
public sealed class BeatAccentTests
{
    private const AccentStrength Off = AccentStrength.Off;
    private const AccentStrength Regular = AccentStrength.Regular;
    private const AccentStrength High = AccentStrength.High;

    private sealed class Phrase
    {
        private readonly List<TileHit> hits = new();
        private readonly Dictionary<int, TrackAxis> axes = new();
        private readonly Dictionary<int, double> speeds = new();
        private double time;

        public Phrase Add(string directions, double gap, double? angle = null, double speed = 1, int taps = 1)
        {
            foreach (char dir in directions)
            {
                var id = hits.Count + 1;
                time += gap;
                speeds[id] = speed;
                axes[id] = dir switch { 'V' => TrackAxis.Vertical, 'H' => TrackAxis.Horizontal, _ => TrackAxis.None };
                var turn = angle ?? (id == 1 || axes[id - 1] == axes[id] ? 180 : 90);
                hits.Add(new TileHit(id, time, Angle: turn, Taps: taps, Multitap: taps > 1));
            }
            return this;
        }

        public string Plan(AccentStrength mode, bool mirror = false, bool useRoll = true, bool withTrack = true)
        {
            var options = new FingeringOptions { Accent = mode, LeftHanded = mirror, UseRoll = useRoll };
            var rhythm = withTrack ? new FingeringRhythm(axes, speeds) : null;
            var notes = NotePlanner.Plan(hits, options, rhythm);
            Assert.Equal(hits.Select(h => h.Time), notes.Select(n => n.Time));
            return string.Concat(notes.Select(n =>
            {
                var keys = string.Concat(n.Lanes.Keys.Select(k => "DFJK"[k]));
                return keys.Length == 1 ? keys : "(" + keys + ")";
            }));
        }
    }

    [Fact]
    public void HigherDerivedLongShortRhythmDoesNotNeedCorners()
    {
        var phrase = new Phrase().Add("H", .23);
        for (var i = 1; i < 16; i++) phrase.Add("H", (i % 2 == 1 ? 2 : 1) * (3d / 26));
        Assert.StartsWith("JJFJFJFJ", phrase.Plan(Off));
        foreach (var mode in new[] { Regular, High })
        {
            Assert.StartsWith("JJFFJJFF", phrase.Plan(mode));
            Assert.Equal(phrase.Plan(mode), phrase.Plan(mode, withTrack: false));
        }
    }

    [Theory]
    [InlineData(.155)]
    [InlineData(.2)]
    public void OnlyHighRephasesFiveEvenRightAngles(double gap)
    {
        var phrase = new Phrase().Add("HVHVH", gap).Add("H", 4 * gap, 360).Add("VHVH", gap);
        Assert.Equal("JJJJJJJJJJ", phrase.Plan(Off));
        Assert.Equal(phrase.Plan(Off), phrase.Plan(Regular));
        Assert.Equal("JFJFJJFJFJ", phrase.Plan(High));
        Assert.Equal("FJFJFFJFJF", phrase.Plan(High, mirror: true));
        Assert.Equal(phrase.Plan(Off), phrase.Plan(High, withTrack: false));
        Assert.Equal("JJJJJJJJJJ", new Phrase().Add("HHHHHHHHHH", gap).Plan(High));
    }

    [Fact]
    public void HighNeedsTheOriginalClockAndRespectForSlowPassages()
    {
        var broken = new Phrase().Add("HVH", .155).Add("VH", .155, speed: 2);
        Assert.Equal("JJJJJ", broken.Plan(High));
        var slow = new Phrase().Add("HVHVH", .346).Add("H", .462).Add("VHVH", .346);
        Assert.Equal("JJJJJJJJJJ", slow.Plan(High));
        Assert.Equal("JJJJJ", new Phrase().Add("HVHVH", .201).Plan(High));
        Assert.Equal("JJJJJ", new Phrase().Add("HVHVH", .155, 135).Plan(High));
    }

    [Fact]
    public void SingleInsertionIsLeftToTheOtherHandWithoutRephasingTheRest()
    {
        var phrase = new Phrase().Add("HHHH", 1d / 6).Add("VH", 1d / 12).Add("HHH", 1d / 6);
        foreach (var mode in Enum.GetValues<AccentStrength>())
            Assert.Equal("JJJJFJJJJ", phrase.Plan(mode));
    }

    [Fact]
    public void FelysRollBridgesTwoCornerRunsButDoesNotFollowTheDouble()
    {
        const double step = 1d / 6;
        var phrase = new Phrase()
            .Add("HVHVHVHVHVHVHVH", step)
            .Add(".V", step / 2, 45)
            .Add("HVHVHVHVHVHVH", step)
            .Add("H", step, 180, taps: 2)
            .Add("H", step, 150).Add("VH", step / 2).Add("HH", step).Add("VHVHVH", step);
        var high = phrase.Plan(High);
        Assert.StartsWith("JFJFJFJFJFJFJFKJFJFJFJFJFJFJFJ(JK)JFJ", high);
        Assert.Equal("JFJ", phrase.Plan(Regular).Substring(14, 3));
        Assert.Equal("DFJ", phrase.Plan(High, mirror: true).Substring(14, 3));
        Assert.DoesNotContain("K", phrase.Plan(High, useRoll: false).Split('(')[0]);
    }

    [Fact]
    public void TwoMatchingClocksBridgeAStraightWithoutRequiringASlowStep()
    {
        var phrase = new Phrase().Add("HVHVHHHHHVHVH", .1875);
        Assert.Equal("JJJJJJJJJJJJJ", phrase.Plan(Off));
        Assert.Equal("JFJFJFJFJFJFJ", phrase.Plan(High));
        var misaligned = new Phrase().Add("HVHVHHHHVHVH", .1875);
        Assert.Equal("JJ", misaligned.Plan(High).Substring(5, 2));
    }

    [Fact]
    public void IcedustKeepsThePulseAcrossMissingOffbeatsThenRejoins()
    {
        const double step = 15d / 92;
        var phrase = new Phrase()
            .Add("HVHVH", step).Add("H", 2 * step).Add("VHVHVH", step)
            .Add("HHH", 2 * step).Add("VHVHVHHH", step)
            .Add("HH", 2 * step, 360).Add("HHHHHH", step)
            .Add("H", 2 * step).Add("VHVH", step);
        var high = phrase.Plan(High);
        Assert.Equal("JFJFJ" + "JFJFJFJ" + "JJ" + "JFJFJFJFJ" + "J" + "JFJFJFJ" + "JFJFJ", high);
    }

    [Fact]
    public void ContinuousFastAlternationIsNotAutomaticallyConvertedToRolls()
    {
        var phrase = new Phrase().Add(new string('H', 528), 1d / 15);
        foreach (var mode in Enum.GetValues<AccentStrength>())
            Assert.Equal(string.Concat(Enumerable.Repeat("JF", 264)), phrase.Plan(mode));
    }

    [Fact]
    public void NativeTripleLeavesTheNextIndexFreeForASingle()
    {
        var phrase = new Phrase().Add("H", .5, taps: 3).Add("H", .125);
        foreach (var mode in Enum.GetValues<AccentStrength>())
            Assert.Equal("(DJK)F", phrase.Plan(mode));
    }

    [Fact]
    public void AccentDoesNotIntroduceShortReturnsOrSeparateRollsInMixedPhrases()
    {
        var random = new Random(1901);
        var steps = new[] { .036, .0625, .075, .083, .095, .115, .13, .15, .167, .19, .20, .23, .3, .57 };
        for (var trial = 0; trial < 200; trial++)
        {
            var hits = new List<TileHit>();
            var axes = new Dictionary<int, TrackAxis>();
            var speeds = new Dictionary<int, double>();
            var time = 0d;
            while (hits.Count < 220)
            {
                var gap = steps[random.Next(steps.Length)];
                var count = random.Next(2, 12);
                var ratio = random.Next(3) + 1;
                for (var i = 0; i < count; i++)
                {
                    time += i % 2 == 0 ? gap : gap * ratio;
                    var id = hits.Count + 1;
                    var taps = random.Next(20) == 0 ? 2 : 1;
                    var hold = random.Next(90) == 0 ? .5 : 0;
                    hits.Add(new TileHit(id, time, hold, 90, taps, taps > 1));
                    axes[id] = i % 2 == 0 ? TrackAxis.Horizontal : TrackAxis.Vertical;
                    speeds[id] = 1;
                }
            }

            var rhythm = new FingeringRhythm(axes, speeds);
            var options = new FingeringOptions
            {
                JackWindow = new[] { .1, .15, .22, .3 }[trial % 4],
                ResetWindow = new[] { .1, .13, .165 }[trial % 3],
                OuterRoll = trial % 5 != 0,
            };
            var baseline = NotePlanner.Plan(hits, options, rhythm);
            foreach (var mode in new[] { Regular, High })
            {
                options.Accent = mode;
                var result = NotePlanner.Plan(hits, options, rhythm);
                var originalTime = Enumerable.Repeat(double.NegativeInfinity, 4).ToArray();
                var newTime = (double[])originalTime.Clone();
                Assert.Equal(baseline.Count, result.Count);
                for (var i = 0; i < result.Count; i++)
                {
                    var note = result[i];
                    var basis = baseline[i];
                    Assert.Equal((basis.TileIndex, basis.LastTileIndex, basis.Time), (note.TileIndex, note.LastTileIndex, note.Time));
                    if (basis.IsChord || basis.Lanes.Values.Any(v => v > 0)) Assert.Equal(basis.Lanes, note.Lanes);
                    foreach (var lane in note.Lanes.Keys)
                    {
                        if (note.Time - newTime[lane] < options.JackWindow - 1e-6)
                            Assert.True(basis.Lanes.ContainsKey(lane) && note.Time - originalTime[lane] < options.JackWindow - 1e-6,
                                $"trial {trial} {mode} at {i} lane {lane}");
                        newTime[lane] = note.Time;
                        if (!note.IsChord && lane is 0 or 3)
                        {
                            var partner = result[i + (options.OuterRoll ? 1 : -1)];
                            Assert.Equal(Lanes.Partner(lane), Assert.Single(partner.Lanes.Keys));
                        }
                    }
                    foreach (var lane in basis.Lanes.Keys) originalTime[lane] = basis.Time;
                }
            }
        }
    }
}
