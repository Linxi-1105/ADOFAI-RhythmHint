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
