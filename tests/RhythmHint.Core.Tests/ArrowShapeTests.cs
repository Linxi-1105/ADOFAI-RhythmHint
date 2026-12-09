using System;
using System.IO;
using System.Xml.Serialization;
using RhythmHint.Core;

namespace RhythmHint.Core.Tests;

/// <summary>箭头式音符：各键数的方向、外形朝向，以及设置字段 NoteShape 只加不改。</summary>
public class ArrowShapeTests
{
    [Theory]
    [InlineData(4, new[] { 270, 180, 0, 90 })]
    [InlineData(6, new[] { 270, 315, 180, 0, 45, 90 })]
    [InlineData(8, new[] { 270, 180, 0, 90, 270, 180, 0, 90 })]
    public void DirectionsFollowTheAgreedLayout(int keys, int[] expected)
    {
        for (var lane = 0; lane < keys; lane++)
        {
            Assert.Equal(expected[lane], ArrowShape.Direction(keys, lane));
        }
    }

    [Fact]
    public void LanesOutsideTheKeyCountStillGetADirection()
    {
        // 换键数的过渡途中轨道号可能超出键数，不能在 OnGUI 里抛异常
        Assert.Equal(270, ArrowShape.Direction(4, 4));
        Assert.Equal(90, ArrowShape.Direction(6, 7));
        Assert.Equal(90, ArrowShape.Direction(4, -1));
    }

    [Theory]
    [InlineData(0, 0, -1)]   // 朝上：尖在屏幕上方（y 朝下为负）
    [InlineData(90, 1, 0)]   // 朝右
    [InlineData(180, 0, 1)]  // 朝下
    [InlineData(270, -1, 0)] // 朝左
    public void TipPointsTheRightWay(int degrees, double dx, double dy)
    {
        Assert.True(ArrowShape.Distance(0, 0, degrees) > 0, "中心在箭头里面");
        Assert.True(ArrowShape.Distance(dx * 0.75, dy * 0.75, degrees) > 0, "尖那一头在里面");
        Assert.True(ArrowShape.Distance(dx * 0.99, dy * 0.99, degrees) < 0, "外接正方形边上在外面");
        Assert.True(ArrowShape.Distance(-dx * 0.85 + (dy * 0.7), -dy * 0.85 + (dx * 0.7), degrees) < 0, "杆两侧在外面");
    }

    [Fact]
    public void ShapeFitsItsSquare()
    {
        foreach (var degrees in new[] { 0, 45, 90, 180, 270, 315 })
        {
            for (var i = 0; i < 64; i++)
            {
                var a = i * Math.PI * 2 / 64;
                Assert.True(ArrowShape.Distance(Math.Cos(a) * 1.05, Math.Sin(a) * 1.05, degrees) < 0, $"{degrees}° 在 {a:0.00} 方向超出了外接正方形");
            }
        }
    }

    [Theory]
    [InlineData(false, 0, false, false)]
    [InlineData(true, 0, true, false)]
    [InlineData(false, 1, false, true)]
    [InlineData(true, 1, false, true)]
    [InlineData(true, 7, true, false)] // 以后版本加的皮肤编号，认不出时退回 RoundNotes
    public void NoteShapeOverridesRoundNotes(bool round, int shape, bool ball, bool arrow)
    {
        var s = new Settings { RoundNotes = round, NoteShape = shape };
        Assert.Equal(ball, s.BallNotes);
        Assert.Equal(arrow, s.ArrowNotes);
    }

    [Fact]
    public void NoteShapeIsSavedAndHelpersAreNot()
    {
        var serializer = new XmlSerializer(typeof(Settings));
        using var writer = new StringWriter();
        serializer.Serialize(writer, new Settings { RoundNotes = true, NoteShape = 1 });
        var xml = writer.ToString();
        Assert.Contains("<NoteShape>1</NoteShape>", xml);
        Assert.Contains("<RoundNotes>true</RoundNotes>", xml);
        Assert.DoesNotContain("ArrowNotes", xml);
        Assert.DoesNotContain("BallNotes", xml);

        using var reader = new StringReader(xml);
        var back = (Settings)serializer.Deserialize(reader)!;
        Assert.True(back.ArrowNotes);
        Assert.Equal(0, new Settings().NoteShape);
    }

    [Fact]
    public void ResetDisplayClearsNoteShape()
    {
        var s = new Settings { NoteShape = 1 };
        s.ResetDisplay();
        Assert.False(s.ArrowNotes);
    }
}
