using RhythmHint.Core;
using Xunit;

namespace RhythmHint.Core.Tests;

/// <summary>回放里的音乐检查（2026-12-14 用户：看回放时有时没有音乐）。</summary>
public class MusicCheckTests
{
    [Fact]
    public void PlayingAtTheRightPlaceIsFine() =>
        Assert.Equal(MusicState.Fine, MusicCheck.Judge(true, true, false, 126.40, 126.52, 140));

    [Fact]
    public void SilentMusicIsResumed()
    {
        var stopped = MusicCheck.Judge(true, false, false, 0, 126.5, 140);
        var paused = MusicCheck.Judge(true, true, true, 126.5, 126.5, 140);

        Assert.Equal(MusicState.NotPlaying, stopped);
        Assert.Equal(MusicState.ListenerPaused, paused);
        Assert.True(MusicCheck.NeedsResume(stopped));
        Assert.True(MusicCheck.NeedsResume(paused));
    }

    [Fact]
    public void DriftIsOnlyReportedNotMoved()
    {
        var state = MusicCheck.Judge(true, true, false, 3.2, 126.5, 140);

        Assert.Equal(MusicState.Drifted, state);
        Assert.False(MusicCheck.NeedsResume(state));
    }

    [Theory]
    [InlineData(-0.5)]   // 关卡偏移：进度到了，歌还没开始
    [InlineData(139.98)] // 歌快放完
    [InlineData(150)]    // 关卡比歌长，歌已经放完
    public void OutsideTheSongIsLeftAlone(double expected)
    {
        var state = MusicCheck.Judge(true, false, false, 0, expected, 140);

        Assert.Equal(MusicState.OutOfRange, state);
        Assert.False(MusicCheck.NeedsResume(state));
    }

    [Fact]
    public void LevelWithoutSongIsLeftAlone() =>
        Assert.False(MusicCheck.NeedsResume(MusicCheck.Judge(false, false, false, 0, 10, 0)));

    [Fact]
    public void PlayingAtZeroVolumeIsSilentUnlessTheLevelItselfIsMuted()
    {
        // 2026-12-14 用户录到：从检查点开局的回放 isPlaying=True、位置对，但 volume=0，一直没声音
        var silent = MusicCheck.Judge(true, true, false, 100.634, 100.645, 130.6, volume: 0, levelVolume: 1);
        Assert.Equal(MusicState.Silent, silent);
        Assert.True(MusicCheck.NeedsVolume(silent));
        Assert.False(MusicCheck.NeedsResume(silent));
        Assert.Equal(MusicState.Fine, MusicCheck.Judge(true, true, false, 100.634, 100.645, 130.6, volume: 0, levelVolume: 0));
        Assert.Equal(MusicState.Fine, MusicCheck.Judge(true, true, false, 100.634, 100.645, 130.6, volume: 0.8, levelVolume: 0.8));
    }
}
