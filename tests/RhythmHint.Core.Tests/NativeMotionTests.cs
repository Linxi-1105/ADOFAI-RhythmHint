using System;
using RhythmHint.Core;

namespace RhythmHint.Core.Tests;

public class NativeMotionTests
{
    [Theory]
    [InlineData(-10.75, 24)]
    [InlineData(0.125, 23)]
    [InlineData(1404.375, 26)]
    public void TextureSamplingKeepsFractionalCenterAcrossPixelBoundaries(double center, int pixels)
    {
        for (int i = 0; i < 300; i++)
        {
            var target = center + i * 5.431;
            var axis = SpriteAxis.Place(target, pixels);
            Assert.InRange(axis.Shift, -.500001, .500001);
            Assert.Equal(target, axis.Start + pixels * .5 + axis.Shift, 9);
        }
    }

    [Theory]
    [InlineData(144)]
    [InlineData(240)]
    [InlineData(300)]
    public void DrawEndsBetweenRefreshesEvenWhenTheCostChanges(double hz)
    {
        var period = 1 / hz;
        foreach (var cost in new[] { .001, .002, .0025 })
        {
            var target = 100 + 23 * period - .45 * period - cost;
            var now = target - .0008;
            var delay = FrameCadence.Delay(now, 100, period, cost);
            Assert.Equal(target, now + delay, 9);
        }
    }

    [Fact]
    public void NeverWaitForAWholeRefreshOrUseStaleTiming()
    {
        var period = 1.0 / 300;
        var target = 100 + 23 * period - .45 * period - .002;
        Assert.Equal(0, FrameCadence.Delay(target + .0001, 100, period, .002));
        Assert.Equal(0, FrameCadence.Delay(102, 100, period, .002));
        Assert.Equal(0, FrameCadence.Delay(target, 100, 0, .002));
        Assert.Equal(0, FrameCadence.Delay(target, 100, period, .004));
    }

    // 2026-12-09 帧记录（300 Hz，一帧开帧到画完提示约 2.7 ms）：画完的时刻落在刷新前最后 0–0.2 个周期时，
    // 原来会等 1.8–2.5 ms 把它推到下一次刷新去对齐，这样等过的帧 88% 错过了一次刷新，面板就卡一下。
    // 赶得上这次刷新的帧不等；只有等了也仍在这次刷新之前画完时才等
    [Theory]
    [InlineData(.05)]
    [InlineData(.1)]
    [InlineData(.2)]
    [InlineData(.3)]
    public void NeverPushAFrameThatStillMakesThisRefreshToTheNextOne(double beforeRefresh)
    {
        var period = 1.0 / 300;
        foreach (var cost in new[] { .001, .0025, .003 })
        {
            var now = 100 + (23 * period) - (beforeRefresh * period) - cost; // 不等的话在刷新前 beforeRefresh 个周期画完
            Assert.Equal(0, FrameCadence.Delay(now, 100, period, cost));
        }
    }

    [Fact]
    public void WaitingNeverMovesTheFinishPastTheRefreshItWouldHaveMade()
    {
        var period = 1.0 / 300;
        // 从刷新后 0.01 个周期扫到刷新前 0.01 个周期；正好落在刷新那一刻算不清赶没赶上，不扫
        for (var phase = .01; phase < 1; phase += .01)
        {
            foreach (var cost in new[] { .0005, .001, .002, .0025, .003 })
            {
                var finish = (40 + phase) * period; // 相对锚点，不等的话画完的时刻
                var now = 100 + finish - cost;
                var delay = FrameCadence.Delay(now, 100, period, cost);
                var refresh = Math.Ceiling(finish / period - 1e-9) * period;
                Assert.True(finish + delay <= refresh + 1e-9, $"phase {phase:F2} cost {cost}: 等了 {delay * 1000:F2} ms 后画完晚于原本赶得上的刷新");
            }
        }
    }

    // 2026-12-08 用户：F8 设置窗口里有时出帧不稳。原来只在关卡里、设置窗口关着时对齐（Overlay 的 _playing），
    // 设置页的演示、开着 F8 时仍在走的关卡都退回原来的出帧。现在按音符在不在动来定，和设置窗口开没开无关
    [Theory]
    [InlineData(true, false, false, true)] // 关卡里在打，开没开 F8 都一样
    [InlineData(false, false, true, true)] // 菜单里开着 F8，设置页的演示在动
    [InlineData(true, true, false, false)] // 关卡暂停：音符不动
    [InlineData(false, false, false, false)] // 菜单里没有演示
    public void AlignsWheneverHintsAreMoving(bool levelShown, bool paused, bool demoRunning, bool expected)
    {
        Assert.Equal(expected, FrameCadence.Wanted(enabled: true, anyPanel: true, levelShown, paused, demoRunning));
        Assert.False(FrameCadence.Wanted(enabled: false, anyPanel: true, levelShown, paused, demoRunning));
        Assert.False(FrameCadence.Wanted(enabled: true, anyPanel: false, levelShown, paused, demoRunning));
    }
}
