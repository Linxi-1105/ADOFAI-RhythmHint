using System;

namespace RhythmHint.Core;

/// <summary>回放里歌曲音源的情况（见 <see cref="MusicCheck"/>）。</summary>
public enum MusicState
{
    /// <summary>在放，位置也对。</summary>
    Fine,

    /// <summary>这一关没有歌。</summary>
    NoSong,

    /// <summary>按进度歌还没开始，或者已经放完（关卡比歌长）：本来就没有声音，不管。</summary>
    OutOfRange,

    /// <summary>全局声音还停着（AudioListener.pause）：什么都听不见。</summary>
    ListenerPaused,

    /// <summary>音源没在放。</summary>
    NotPlaying,

    /// <summary>在放，但位置和游戏进度差得多。</summary>
    Drifted,
}

/// <summary>
/// 回放里音乐还在不在（2026-12-14 用户：看回放时有时没有音乐）。游戏的进度按音频时钟算，不看歌放没放，
/// 所以音乐没了回放照样走；每次重开、继续播放后查一次歌曲音源，听不见时从该在的位置接着放。
/// </summary>
public static class MusicCheck
{
    /// <summary>歌曲位置和游戏进度差多少秒以上算错开。</summary>
    public const double DriftTolerance = 0.25;

    /// <summary>歌快放完的这一小段不查（音源到结尾会自己停）。</summary>
    private const double EndMargin = 0.05;

    public static MusicState Judge(bool hasClip, bool playing, bool listenerPaused, double time, double expected, double length)
    {
        if (!hasClip)
        {
            return MusicState.NoSong;
        }

        if (expected < 0 || expected >= length - EndMargin)
        {
            return MusicState.OutOfRange;
        }

        if (listenerPaused)
        {
            return MusicState.ListenerPaused;
        }

        if (!playing)
        {
            return MusicState.NotPlaying;
        }

        return Math.Abs(time - expected) > DriftTolerance ? MusicState.Drifted : MusicState.Fine;
    }

    /// <summary>
    /// 要不要动音源：只在确实听不见时（没在放、全局声音停着）。位置错开只记日志，先不去挪它：
    /// 「该在的位置」是照游戏核对音画同步的算法推的，没在游戏里核对过之前，挪错了反而把好好的音乐弄错位。
    /// </summary>
    public static bool NeedsResume(MusicState state) => state is MusicState.ListenerPaused or MusicState.NotPlaying;
}
