using System;

namespace RhythmHint.Core;

/// <summary>
/// 越过判定点还没按到的提示（按晚了、在等检查点）：照旧往下走，同时渐渐淡掉。
/// 2026-12-13 用户：原来越过判定点 0.15 秒后突然消失，不自然。下落面板三种样式和太鼓条共用。
/// dt 是离判定还有多少秒（过了为负）；按到时提示照旧马上收起（由判定处的闪光接上）。
/// </summary>
public static class PassedNote
{
    /// <summary>越过判定点多久后完全淡掉（同原来不再画的时刻）。</summary>
    public const double FadeSeconds = 0.15;

    /// <summary>不透明度：到判定点之前为 1，过了以后先慢后快淡到 0（smoothstep），稍晚一点按到的几乎看不出淡。</summary>
    public static float Opacity(double dt)
    {
        if (dt >= 0)
        {
            return 1;
        }

        var t = Math.Min(1, -dt / FadeSeconds);
        return (float)(1 - (t * t * (3 - (2 * t))));
    }

    /// <summary>完全淡掉了，不用画。</summary>
    public static bool Gone(double dt) => dt <= -FadeSeconds;
}
