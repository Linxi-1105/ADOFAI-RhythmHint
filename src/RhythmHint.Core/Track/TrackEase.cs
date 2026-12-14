using System;
using System.Collections.Generic;

namespace RhythmHint.Core;

/// <summary>轨道事件用到的缓动种类（DOTween 的 Ease 同名）；不认识的名字（比如 Flash 系列）按 Linear。</summary>
internal enum TrackEaseKind : byte
{
    Linear,
    InSine, OutSine, InOutSine,
    InQuad, OutQuad, InOutQuad,
    InCubic, OutCubic, InOutCubic,
    InQuart, OutQuart, InOutQuart,
    InQuint, OutQuint, InOutQuint,
    InExpo, OutExpo, InOutExpo,
    InCirc, OutCirc, InOutCirc,
    InBack, OutBack, InOutBack,
    InElastic, OutElastic, InOutElastic,
    InBounce, OutBounce, InOutBounce,
}

/// <summary>
/// 缓动公式：DOTween 的名字和公式，多数同 Robert Penner；Elastic 用 DOTween 自己的写法（EaseManager）：
/// 默认振幅 1.70158（和 Back 的过冲量同一个数）、周期是时长的 0.3（InOut 0.45），相位按振幅错开。
/// Penner 原式振幅是 1，回弹小一截。和编辑器 trackfx.js 的 EASES 逐条对应。
/// </summary>
internal static class TrackEase
{
    private const double Back = 1.70158;
    private const double Back2 = Back * 1.525;
    private const double Amp = 1.70158;
    private const double Tau = 2 * Math.PI;
    private const double Period1 = 0.3;
    private const double Period2 = 0.45;
    private static readonly double Shift1 = Shift(Period1);
    private static readonly double Shift2 = Shift(Period2);

    // 名字区分大小写（谱面里写的就是枚举名）；建表时查一次，每帧按种类算，不查字典
    private static readonly Dictionary<string, TrackEaseKind> ByName = BuildNames();

    private static Dictionary<string, TrackEaseKind> BuildNames()
    {
        var names = new Dictionary<string, TrackEaseKind>(StringComparer.Ordinal);
        foreach (TrackEaseKind kind in Enum.GetValues(typeof(TrackEaseKind)))
        {
            names[kind.ToString()] = kind;
        }

        return names;
    }

    private static double Shift(double period) => period / Tau * Math.Asin(1 / Amp);

    /// <summary>谱面里的缓动名换成种类；null 和不认识的按 Linear。</summary>
    public static TrackEaseKind Parse(string? name) => name != null && ByName.TryGetValue(name, out var kind) ? kind : TrackEaseKind.Linear;

    /// <summary>u 是 0–1 的进度（超出的先限进 0–1）。</summary>
    public static double Evaluate(TrackEaseKind kind, double u)
    {
        u = Math.Max(0, Math.Min(1, u));
        switch (kind)
        {
            case TrackEaseKind.InSine: return 1 - Math.Cos(u * Math.PI / 2);
            case TrackEaseKind.OutSine: return Math.Sin(u * Math.PI / 2);
            case TrackEaseKind.InOutSine: return -(Math.Cos(Math.PI * u) - 1) / 2;
            case TrackEaseKind.InQuad: return InPow(2, u);
            case TrackEaseKind.OutQuad: return OutPow(2, u);
            case TrackEaseKind.InOutQuad: return InOutPow(2, u);
            case TrackEaseKind.InCubic: return InPow(3, u);
            case TrackEaseKind.OutCubic: return OutPow(3, u);
            case TrackEaseKind.InOutCubic: return InOutPow(3, u);
            case TrackEaseKind.InQuart: return InPow(4, u);
            case TrackEaseKind.OutQuart: return OutPow(4, u);
            case TrackEaseKind.InOutQuart: return InOutPow(4, u);
            case TrackEaseKind.InQuint: return InPow(5, u);
            case TrackEaseKind.OutQuint: return OutPow(5, u);
            case TrackEaseKind.InOutQuint: return InOutPow(5, u);
            case TrackEaseKind.InExpo: return u == 0 ? 0 : Math.Pow(2, 10 * u - 10);
            case TrackEaseKind.OutExpo: return u == 1 ? 1 : 1 - Math.Pow(2, -10 * u);
            case TrackEaseKind.InOutExpo:
                return u == 0 ? 0 : u == 1 ? 1 : u < 0.5 ? Math.Pow(2, 20 * u - 10) / 2 : (2 - Math.Pow(2, -20 * u + 10)) / 2;
            case TrackEaseKind.InCirc: return 1 - Math.Sqrt(1 - u * u);
            case TrackEaseKind.OutCirc: return Math.Sqrt(1 - Math.Pow(u - 1, 2));
            case TrackEaseKind.InOutCirc:
                return u < 0.5 ? (1 - Math.Sqrt(1 - Math.Pow(2 * u, 2))) / 2 : (Math.Sqrt(1 - Math.Pow(-2 * u + 2, 2)) + 1) / 2;
            case TrackEaseKind.InBack: return (Back + 1) * u * u * u - Back * u * u;
            case TrackEaseKind.OutBack: return 1 + (Back + 1) * Math.Pow(u - 1, 3) + Back * Math.Pow(u - 1, 2);
            case TrackEaseKind.InOutBack:
                return u < 0.5
                    ? Math.Pow(2 * u, 2) * ((Back2 + 1) * 2 * u - Back2) / 2
                    : (Math.Pow(2 * u - 2, 2) * ((Back2 + 1) * (u * 2 - 2) + Back2) + 2) / 2;
            case TrackEaseKind.InElastic:
                return u == 0 ? 0 : u == 1 ? 1 : -Amp * Math.Pow(2, 10 * (u - 1)) * Math.Sin((u - 1 - Shift1) * Tau / Period1);
            case TrackEaseKind.OutElastic:
                return u == 0 ? 0 : u == 1 ? 1 : Amp * Math.Pow(2, -10 * u) * Math.Sin((u - Shift1) * Tau / Period1) + 1;
            case TrackEaseKind.InOutElastic: return u == 0 ? 0 : u == 1 ? 1 : InOutElastic(u);
            case TrackEaseKind.InBounce: return 1 - OutBounce(1 - u);
            case TrackEaseKind.OutBounce: return OutBounce(u);
            case TrackEaseKind.InOutBounce: return u < 0.5 ? (1 - OutBounce(1 - 2 * u)) / 2 : (1 + OutBounce(2 * u - 1)) / 2;
            default: return u;
        }
    }

    private static double InPow(int n, double u) => Math.Pow(u, n);

    private static double OutPow(int n, double u) => 1 - Math.Pow(1 - u, n);

    private static double InOutPow(int n, double u) => u < 0.5 ? Math.Pow(2, n - 1) * Math.Pow(u, n) : 1 - Math.Pow(-2 * u + 2, n) / 2;

    private static double InOutElastic(double u)
    {
        var v = u * 2 - 1;
        return v < 0
            ? -0.5 * Amp * Math.Pow(2, 10 * v) * Math.Sin((v - Shift2) * Tau / Period2)
            : Amp * Math.Pow(2, -10 * v) * Math.Sin((v - Shift2) * Tau / Period2) * 0.5 + 1;
    }

    private static double OutBounce(double u)
    {
        const double n = 7.5625, d = 2.75;
        if (u < 1 / d)
        {
            return n * u * u;
        }

        if (u < 2 / d)
        {
            u -= 1.5 / d;
            return n * u * u + 0.75;
        }

        if (u < 2.5 / d)
        {
            u -= 2.25 / d;
            return n * u * u + 0.9375;
        }

        u -= 2.625 / d;
        return n * u * u + 0.984375;
    }
}
