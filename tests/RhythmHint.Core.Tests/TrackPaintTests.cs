using Newtonsoft.Json.Linq;
using RhythmHint.Core;
using Xunit;

namespace RhythmHint.Core.Tests;

public class TrackPaintTests
{
    private static readonly Rgba Red = new(1, 0, 0, 1);
    private static readonly Rgba Blue = new(0, 0, 1, 1);

    /// <summary>n 块砖，每块隔 0.5 秒（一拍 0.5 秒），同一种初始设置。</summary>
    private static TrackPaint Paint(FloorPaint p, int n = 8, string actions = "[]")
    {
        var floors = new FloorPaint[n];
        var times = new double[n];
        for (var i = 0; i < n; i++)
        {
            floors[i] = p;
            times[i] = i * 0.5;
        }

        var fx = new JObject { ["actions"] = JArray.Parse(actions) };
        return new TrackPaint(floors, times, fx, _ => 0.5);
    }

    private static FloorPaint Single(Rgba c) => new(TrackColorKind.Single, c, c, 2, TrackPulseKind.None, 10, 0, 0);

    [Fact]
    public void ColorsAreReadFromLevelHex()
    {
        Assert.Equal(new Rgba(1, 0, 0, 1), Rgba.Parse("ff0000"));
        var half = Rgba.Parse("#0000ff80")!.Value;
        Assert.Equal(1f, half.B);
        Assert.Equal(128 / 255f, half.A, 4);
        Assert.Null(Rgba.Parse("zz"));
    }

    [Fact]
    public void StripesAlternateFromTheStartTile()
    {
        var paint = Paint(new FloorPaint(TrackColorKind.Stripes, Red, Blue, 2, TrackPulseKind.None, 10, 3, 0));
        Assert.Equal(Red, paint.ColorAt(3, 0));
        Assert.Equal(Blue, paint.ColorAt(4, 0));
        Assert.Equal(Blue, paint.ColorAt(2, 0));
        Assert.Equal(Red, paint.ColorAt(5, 0));
    }

    [Fact]
    public void GlowBlinkAndSwitchFollowTheGamesFormulas()
    {
        var glow = Paint(new FloorPaint(TrackColorKind.Glow, Red, Blue, 2, TrackPulseKind.None, 10, 0, 0));
        Assert.Equal(Red, glow.ColorAt(0, 0));
        Assert.Equal(Blue, glow.ColorAt(0, 1)); // (1 − cos π)/2 = 1
        var blink = Paint(new FloorPaint(TrackColorKind.Blink, Red, Blue, 2, TrackPulseKind.None, 10, 0, 0));
        Assert.Equal(0.5f, blink.ColorAt(0, 1).B, 3);
        var sw = Paint(new FloorPaint(TrackColorKind.Switch, Red, Blue, 2, TrackPulseKind.None, 10, 0, 0));
        Assert.Equal(Red, sw.ColorAt(0, 0.9));
        Assert.Equal(Blue, sw.ColorAt(0, 1.1));
    }

    [Fact]
    public void PulseShiftsEachTileAlongTheTrack()
    {
        // 向前：错开 (1 − (砖号 mod L)/L)·d；L = 4、d = 2：砖 1 错开 1.5 秒，切换色在 t = 0 时已过半
        var sw = Paint(new FloorPaint(TrackColorKind.Switch, Red, Blue, 2, TrackPulseKind.Forward, 4, 0, 0));
        Assert.Equal(Blue, sw.ColorAt(1, 0));
        Assert.Equal(Red, sw.ColorAt(0, 0)); // 砖 0 错开整整一周（2 秒），τ = 2 落回前半
    }

    [Fact]
    public void RecolorTrackTweensSingleColorsOverItsDuration()
    {
        // 第 2 块砖（1 秒）把 1..3 号砖在 2 拍（1 秒）内换成蓝色；没写的参数沿用
        var paint = Paint(Single(Red), actions: """
            [{ "floor": 2, "eventType": "RecolorTrack", "startTile": [-1, "ThisTile"], "endTile": [1, "ThisTile"],
               "trackColor": "0000ff", "duration": 2, "ease": "Linear" }]
            """);
        Assert.Equal(Red, paint.ColorAt(2, 0.99));
        Assert.Equal(0.5f, paint.ColorAt(2, 1.5).B, 3);
        Assert.Equal(Blue, paint.ColorAt(2, 2.5));
        Assert.Equal(Blue, paint.ColorAt(1, 2.5));
        Assert.Equal(Red, paint.ColorAt(4, 2.5)); // 范围外
        Assert.Equal(Red, paint.ColorAt(0, 2.5));
    }

    [Fact]
    public void RecolorTrackSkipsTilesByGapAndSwitchesStyle()
    {
        var paint = Paint(Single(Red), actions: """
            [{ "floor": 0, "eventType": "RecolorTrack", "startTile": [0, "Start"], "endTile": [0, "End"], "gapLength": 1,
               "trackColor": "0000ff", "trackStyle": "Neon", "duration": 0 }]
            """);
        Assert.Equal(Blue, paint.ColorAt(0, 0.1));
        Assert.Equal(Red, paint.ColorAt(1, 0.1));
        Assert.Equal(Blue, paint.ColorAt(2, 0.1));
        Assert.Equal(1, paint.StyleAt(2, 0.1));
        Assert.Equal(0, paint.StyleAt(1, 0.1));
    }

    [Fact]
    public void AnimatedTypesSwitchImmediately()
    {
        var paint = Paint(Single(Red), actions: """
            [{ "floor": 0, "eventType": "RecolorTrack", "startTile": [0, "ThisTile"], "endTile": [0, "ThisTile"],
               "trackColorType": "Switch", "trackColor": "ff0000", "secondaryTrackColor": "0000ff", "trackColorAnimDuration": 2, "duration": 4 }]
            """);
        Assert.Equal(Blue, paint.ColorAt(0, 1.5));
    }
}
