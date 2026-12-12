namespace RhythmHint.Core.Tests;

/// <summary>
/// 判定线位置（2.0.0，GitHub Issue #2 玩家：判定位置不能调）：设置 <see cref="Settings.JudgeLineRaise"/> 和下落面板里判定线离底边多高
/// （<see cref="JudgeLinePosition"/>，Mod 的 OverlayLayout 按它算判定线、按键框、判定圈、接收器的位置）。
/// </summary>
public class JudgeLineTests
{
    private static readonly string Fixtures = Path.Combine(FindRoot(), "tests", "RhythmHint.Core.Tests", "fixtures", "settings");

    private static string FindRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "Directory.Build.props")))
        {
            dir = dir.Parent;
        }

        return dir?.FullName ?? throw new InvalidOperationException("找不到仓库根目录（Directory.Build.props）");
    }

    public static TheoryData<string> Samples => new(Directory.GetFiles(Fixtures, "*.xml", SearchOption.AllDirectories)
        .Select(f => Path.GetRelativePath(Fixtures, f).Replace('\\', '/')).OrderBy(f => f, StringComparer.Ordinal));

    [Fact]
    public void NewInstallKeepsTheOriginalPosition() => Assert.Equal(0f, new Settings().JudgeLineRaise);

    [Theory]
    [MemberData(nameof(Samples))]
    public void OldSettingsFilesKeepTheOriginalPosition(string sample)
    {
        // 老设置文件里没有这一项：读进来是 0（原来的位置），读完修正也不动它
        var path = Path.Combine(Directory.CreateTempSubdirectory("rhythmhint-judgeline-").FullName, "Settings.xml");
        try
        {
            File.Copy(Path.Combine(Fixtures, sample), path);
            var load = SettingsFile.Load<Settings>(path, new DateTime(2026, 12, 9, 12, 0, 0));

            Assert.Equal(SettingsReadResult.Read, load.Result);
            Assert.DoesNotContain("JudgeLineRaise", File.ReadAllText(path), StringComparison.Ordinal);
            Assert.Equal(0f, load.Value.JudgeLineRaise);
            Assert.DoesNotContain(nameof(Settings.JudgeLineRaise), load.Value.Normalize());
        }
        finally
        {
            Directory.Delete(Path.GetDirectoryName(path)!, recursive: true);
        }
    }

    [Fact]
    public void ValuesThePlayerSetAreWrittenAndReadBack()
    {
        var dir = Directory.CreateTempSubdirectory("rhythmhint-judgeline-").FullName;
        try
        {
            var path = Path.Combine(dir, "Settings.xml");
            using (var writer = new StreamWriter(path))
            {
                new System.Xml.Serialization.XmlSerializer(typeof(Settings)).Serialize(writer, new Settings { JudgeLineRaise = 0.25f });
            }

            var load = SettingsFile.Load<Settings>(path, new DateTime(2026, 12, 9, 12, 0, 0));

            Assert.Equal(SettingsReadResult.Read, load.Result);
            Assert.Equal(0.25f, load.Value.JudgeLineRaise);
            Assert.Empty(load.Value.Normalize());
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Theory]
    [InlineData(-0.3f, 0f)]
    [InlineData(0.8f, JudgeLinePosition.MaxRaise)]
    [InlineData(float.PositiveInfinity, 0f)] // 不是有限数：换回默认值（同别的小数设置）
    [InlineData(float.NegativeInfinity, 0f)]
    [InlineData(float.NaN, 0f)]
    public void OutOfRangeValuesAreClampedOnLoad(float value, float expected)
    {
        // 手改 Settings.xml、以后改了滑块范围再降级：读完修正夹回滑块能调到的范围
        var s = new Settings { JudgeLineRaise = value };

        var changed = s.Normalize();

        Assert.Contains(nameof(Settings.JudgeLineRaise), changed);
        Assert.Equal(expected, s.JudgeLineRaise);
        Assert.Empty(s.Normalize());
    }

    [Fact]
    public void TheSliderGoesFromTheOriginalPositionToHalfThePanel()
    {
        Assert.Equal((0d, 0.5d), Settings.SliderRanges[nameof(Settings.JudgeLineRaise)]);
        Assert.Equal(0.5f, JudgeLinePosition.MaxRaise);
    }

    [Fact]
    public void AppearancePageResetRestoresTheOriginalPosition()
    {
        var s = new Settings { JudgeLineRaise = 0.3f };

        s.ResetKeys();
        s.ResetFingering();
        s.ResetPreview();
        s.ResetGeneral();
        s.ResetReplay();
        Assert.Equal(0.3f, s.JudgeLineRaise); // 别的页不碰它

        s.ResetDisplay();
        Assert.Equal(0f, s.JudgeLineRaise);
    }

    [Theory]
    [InlineData(952f, 1f)] // 1080p，太鼓条开着：面板高 1080 − 128
    [InlineData(1080f, 1f)] // 太鼓条、BPM 框都关着
    [InlineData(634.67f, 0.6667f)] // 720p
    [InlineData(824f, 2f)] // 1080p、面板缩放 2：面板高 1080 − 256
    public void AtZeroTheLineStaysWhereItWasBefore(float panelHeight, float scale)
    {
        // 2.0.0 之前：横条判定线离底边 = 按键框 64 + 下面留 16；圆形、箭头判定圈圆心离底边 = 半径 29（按轨道宽缩）+ 18
        Assert.Equal((64 * scale) + (16 * scale), JudgeLinePosition.Bars(panelHeight, scale, 0), 3);
        foreach (var unit in new[] { scale, scale * 56 / 68, scale * 48 / 68 }) // 4K、6K、8K
        {
            Assert.Equal((29 * unit) + (18 * scale), JudgeLinePosition.Round(panelHeight, scale, unit, 0), 3);
        }
    }

    [Fact]
    public void RaisingMovesEveryStyleUpByTheSameShareOfThePanel()
    {
        const float panel = 952f;
        const float scale = 1f;
        var unit = scale * 56 / 68f;
        foreach (var raise in new[] { 0.1f, 0.25f, 0.5f })
        {
            Assert.Equal(80 + (raise * panel), JudgeLinePosition.Bars(panel, scale, raise), 3);
            Assert.Equal(JudgeLinePosition.Round(panel, scale, unit, 0) + (raise * panel), JudgeLinePosition.Round(panel, scale, unit, raise), 3);
        }
    }

    [Theory]
    [InlineData(-1f, 0f)]
    [InlineData(0.75f, 0.5f)]
    [InlineData(float.NaN, 0f)]
    [InlineData(float.PositiveInfinity, 0f)]
    public void LayoutClampsHandEditedValuesToo(float raise, float used)
    {
        // 设置读进来已经夹过；布局再夹一次，判定线怎么都不会画出面板
        Assert.Equal(used, JudgeLinePosition.ClampRaise(raise));
        Assert.Equal(80 + (used * 952), JudgeLinePosition.Bars(952, 1, raise), 3);
    }

    [Theory]
    [InlineData(720, 0.5f)]
    [InlineData(1080, 1f)]
    [InlineData(1080, 2f)]
    [InlineData(2160, 2f)]
    public void TheHighestLineStillLeavesRoomForNotesToFall(int screenHeight, float uiScale)
    {
        // 屏幕高、面板缩放取各种组合，太鼓条开着（面板最矮）：抬到最高时判定线上方还剩至少面板高度的三成给音符下落
        var scale = screenHeight / 1080f * uiScale;
        var panel = screenHeight - (128 * scale);
        foreach (var unit in new[] { scale, scale * 48 / 68 })
        {
            var bars = JudgeLinePosition.Bars(panel, scale, JudgeLinePosition.MaxRaise);
            var round = JudgeLinePosition.Round(panel, scale, unit, JudgeLinePosition.MaxRaise);
            Assert.InRange(bars, 0, panel * 0.7f);
            Assert.InRange(round + (JudgeLinePosition.CircleRadius * unit), 0, panel * 0.7f);
        }
    }
}
