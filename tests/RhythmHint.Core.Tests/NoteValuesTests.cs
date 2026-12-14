using RhythmHint.Core;
using Xunit;

namespace RhythmHint.Core.Tests;

/// <summary>太鼓条音符下方的时值（2026-12-14 玩家看了全节奏提示视频后建议）。</summary>
public class NoteValuesTests
{
    private const double Beat = 0.5; // 120 BPM

    private static List<BeatLine> Lines(params double[] times) => times.Select((t, i) => new BeatLine(t, i % 4 == 0)).ToList();

    [Theory]
    [InlineData(1.0 / 2, 8)]   // 半拍
    [InlineData(1.0 / 3, 12)]  // 三连音八分
    [InlineData(1.0 / 4, 16)]
    [InlineData(1.0 / 6, 24)]
    [InlineData(1.0 / 8, 32)]
    [InlineData(1.0 / 12, 48)]
    [InlineData(1.0 / 16, 64)]
    [InlineData(1.0 / 24, 96)]
    [InlineData(1.0 / 32, 128)]
    [InlineData(2.0 / 3, 6)]   // 四分三连音
    public void CommonSubdivisionsAreNamedByTheirDenominator(double beats, int expected) =>
        Assert.Equal(expected, NoteValues.Of(beats * Beat, Beat));

    [Theory]
    [InlineData(1.0)]    // 一拍：视频里不写
    [InlineData(2.0)]
    [InlineData(0.75)]   // 附点八分
    [InlineData(0.375)]  // 附点十六分
    [InlineData(0.2)]    // 五连音
    [InlineData(1.0 / 7)]
    public void BeatsAndUnnamedGapsAreNotWritten(double beats) =>
        Assert.Equal(0, NoteValues.Of(beats * Beat, Beat));

    [Fact]
    public void SmallTimingErrorsStillCount()
    {
        Assert.Equal(16, NoteValues.Of(0.25 * Beat * 1.025, Beat));
        Assert.Equal(16, NoteValues.Of(0.25 * Beat * 0.975, Beat));
        Assert.Equal(0, NoteValues.Of(0.25 * Beat * 1.06, Beat));
    }

    [Theory]
    [InlineData(0, Beat)]
    [InlineData(-0.1, Beat)]
    [InlineData(double.NaN, Beat)]
    [InlineData(double.PositiveInfinity, Beat)]
    [InlineData(0.125, 0)]
    [InlineData(0.125, double.NaN)]
    [InlineData(0.125, double.PositiveInfinity)]
    public void BadNumbersAreNotWritten(double gap, double spb) => Assert.Equal(0, NoteValues.Of(gap, spb));

    [Fact]
    public void TextAndDigits()
    {
        Assert.Equal("16", NoteValues.Text(16));
        Assert.Equal("128", NoteValues.Text(128));
        Assert.Equal("", NoteValues.Text(0));
        Assert.Same(NoteValues.Text(12), NoteValues.Text(12)); // 每帧画时不新建字符串
        Assert.Equal(1, NoteValues.Digits(8));
        Assert.Equal(2, NoteValues.Digits(64));
        Assert.Equal(3, NoteValues.Digits(128));
    }

    [Fact]
    public void BeatLengthFollowsTheBeatLines()
    {
        // 0–1 秒每拍 0.5 秒，之后每拍 0.25 秒（真的换了速度）
        var lines = Lines(0, 0.5, 1.0, 1.25, 1.5);

        Assert.Equal(0.5, NoteValues.BeatAt(lines, 0.7), 9);
        Assert.Equal(0.25, NoteValues.BeatAt(lines, 1.1), 9);
        Assert.Equal(0.5, NoteValues.BeatAt(lines, -2), 9);   // 第一条之前取第一拍
        Assert.Equal(0.25, NoteValues.BeatAt(lines, 9), 9);   // 最后一条之后取最后一拍
        Assert.Equal(0, NoteValues.BeatAt(Lines(0), 0.3));    // 不到两条线：不知道一拍多长
        Assert.Equal(0, NoteValues.Of(0.125, NoteValues.BeatAt(Lines(), 0.3)));
    }

    [Fact]
    public void EachNoteShowsTheGapToTheNextNote()
    {
        // 照视频：写在前一个球下面的是到下一个的间隔（乐谱里时值的意思）；最后一个没有下一个
        var lines = Lines(0, 0.5, 1.0, 1.5, 2.0);
        var times = new[] { 0.0, 0.125, 0.375, 0.5 + (0.5 / 3), 0.5 + (1.0 / 3), 1.5 };

        Assert.Equal(new[] { 16, 8, 0, 12, 0, 0 }, NoteValues.Compute(times, lines));
        // 0.375 → 0.6667 是 7/12 拍，认不出；0.8333 → 1.5 是 4/3 拍，比一拍慢
    }

    [Fact]
    public void TempoChangesUseTheBeatTheGapIsIn()
    {
        // 1 秒起每拍 0.25 秒：同样 0.0625 秒的间隔，之前是 32 分、之后是 16 分
        var lines = Lines(0, 0.5, 1.0, 1.25, 1.5, 1.75);
        var times = new[] { 0.5, 0.5625, 1.0, 1.0625 };

        Assert.Equal(new[] { 32, 0, 16, 0 }, NoteValues.Compute(times, lines));
    }

    [Fact]
    public void NoteOnABeatLineUsesTheBeatAfterIt()
    {
        // 音符正压在变速处的节拍线上、时间差一点点：按间隔正中取拍，不会取到变速前那一拍
        var lines = Lines(0, 0.5, 1.0, 1.25);
        var times = new[] { 1.0 - 1e-9, 1.0625 };

        Assert.Equal(16, NoteValues.Compute(times, lines)[0]);
    }

    [Fact]
    public void DenseRunsAreSpreadOutFromTheStart()
    {
        // 32 分连打，相邻两个数字放不下：隔一个写一个；数字 0 的不挡别人
        var times = Enumerable.Range(0, 8).Select(i => i * 0.02).ToList();
        var values = new[] { 32, 32, 32, 32, 32, 32, 32, 0 };

        var shown = NoteValues.Spread(values, times, digitSeconds: 0.012, padSeconds: 0.01);

        Assert.Equal(new[] { 32, 0, 32, 0, 32, 0, 32, 0 }, shown);
        Assert.Equal(shown, NoteValues.Spread(values, times, 0.012, 0.01)); // 同样的输入同样的结果，滚动中不闪
    }

    [Fact]
    public void WideNumbersNeedMoreRoom()
    {
        // 一位数要隔 0.03 秒，三位数要隔 0.07 秒
        var times = new[] { 0.0, 0.035, 0.075 };

        Assert.Equal(new[] { 8, 8, 8 }, NoteValues.Spread(new[] { 8, 8, 8 }, times, 0.02, 0.01));
        Assert.Equal(new[] { 128, 0, 128 }, NoteValues.Spread(new[] { 128, 128, 128 }, times, 0.02, 0.01));
    }

    [Fact]
    public void LabelsAreCachedUntilNotesOrSpeedChange()
    {
        var lines = Lines(0, 0.5, 1.0, 1.5, 2.0);
        var notes = new List<PlannedNote> { new(0, 0), new(1, 0.0625), new(2, 0.125), new(3, 0.375) };
        var labels = new NoteValueLabels();

        labels.Prepare(notes, lines, 0.001, 0.001);
        Assert.Equal(new[] { 32, 32, 8, 0 }, Enumerable.Range(0, 4).Select(i => labels[i]));

        labels.Prepare(notes, lines, 0.05, 0.01); // 滚动变慢：数字放不下，隔开写
        Assert.Equal(new[] { 32, 0, 8, 0 }, Enumerable.Range(0, 4).Select(i => labels[i]));

        var others = new List<PlannedNote> { new(0, 0), new(1, 0.25) };
        labels.Prepare(others, lines, 0.05, 0.01); // 换关
        Assert.Equal(new[] { 8, 0 }, Enumerable.Range(0, 2).Select(i => labels[i]));
        Assert.Equal(0, labels[5]);
        Assert.Equal(0, labels[-1]);
    }
}
