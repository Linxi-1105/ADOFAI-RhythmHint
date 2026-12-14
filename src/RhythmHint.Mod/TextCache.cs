using System.Globalization;

namespace RhythmHint;

/// <summary>
/// 打歌时每帧都要画的数字（BPM、音符序号、剩余时间）：同一个值只拼一次字符串，之后直接取。
/// 原来每帧 ToString、字符串插值，打歌时一直在产生垃圾，攒多了垃圾回收会卡一下（2026-12-14 验收）。
/// </summary>
internal static class TextCache
{
    private const int IntMax = 4096;
    private const int ClockMax = 6000; // 100 分钟以内的剩余时间

    private static readonly string?[] Ints = new string?[IntMax];
    private static readonly string?[] Clocks = new string?[ClockMax];

    /// <summary>整数（0–4095 缓存，其他照常拼）。</summary>
    public static string Int(int value)
    {
        if (value < 0 || value >= IntMax)
        {
            return value.ToString(CultureInfo.InvariantCulture);
        }

        return Ints[value] ??= value.ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>「分:秒」（秒数取整，100 分钟以内缓存）。</summary>
    public static string Clock(int seconds)
    {
        if (seconds < 0)
        {
            seconds = 0;
        }

        if (seconds >= ClockMax)
        {
            return Format(seconds);
        }

        return Clocks[seconds] ??= Format(seconds);
    }

    private static string Format(int seconds) =>
        (seconds / 60).ToString(CultureInfo.InvariantCulture) + ":" + (seconds % 60).ToString("00", CultureInfo.InvariantCulture);
}
