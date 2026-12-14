using System;
using System.Collections.Generic;
using System.Globalization;
using Newtonsoft.Json.Linq;

namespace RhythmHint.Core;

/// <summary>轨道颜色类型（游戏的 TrackColorType，顺序一样）。</summary>
public enum TrackColorKind
{
    Single,
    Stripes,
    Glow,
    Blink,
    Switch,
    Rainbow,
    Volume,
}

/// <summary>颜色脉冲方向（游戏的 TrackColorPulse）。</summary>
public enum TrackPulseKind
{
    None,
    Forward,
    Backward,
}

/// <summary>0–1 的 RGBA 颜色（Core 不引用 Unity）。</summary>
public readonly record struct Rgba(float R, float G, float B, float A)
{
    public static readonly Rgba White = new(1, 1, 1, 1);

    public static Rgba Lerp(Rgba a, Rgba b, double k)
    {
        var t = (float)Math.Max(0, Math.Min(1, k));
        return new Rgba(a.R + ((b.R - a.R) * t), a.G + ((b.G - a.G) * t), a.B + ((b.B - a.B) * t), a.A + ((b.A - a.A) * t));
    }

    /// <summary>关卡文件里的颜色：「debb7b」或「debb7bff」（可带 #）；读不出来为 null。</summary>
    public static Rgba? Parse(string? hex)
    {
        if (hex == null)
        {
            return null;
        }

        var s = hex.Trim().TrimStart('#');
        if ((s.Length != 6 && s.Length != 8) || !uint.TryParse(s, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var v))
        {
            return null;
        }

        if (s.Length == 6)
        {
            v = (v << 8) | 0xff;
        }

        return new Rgba(((v >> 24) & 0xff) / 255f, ((v >> 16) & 0xff) / 255f, ((v >> 8) & 0xff) / 255f, (v & 0xff) / 255f);
    }

    /// <summary>同 Unity 的 Color.RGBToHSV（彩虹色要保留原色的饱和度和明度）。</summary>
    public void ToHsv(out float h, out float s, out float v)
    {
        var max = Math.Max(R, Math.Max(G, B));
        var min = Math.Min(R, Math.Min(G, B));
        var d = max - min;
        v = max;
        s = max > 0 ? d / max : 0;
        if (d <= 0)
        {
            h = 0;
            return;
        }

        h = max == R ? (G - B) / d : max == G ? 2 + ((B - R) / d) : 4 + ((R - G) / d);
        h /= 6;
        if (h < 0)
        {
            h += 1;
        }
    }

    /// <summary>同 Unity 的 Color.HSVToRGB（h 取 0–1）。</summary>
    public static Rgba FromHsv(double h, float s, float v, float a)
    {
        var hh = (float)(((h % 1) + 1) % 1) * 6;
        var i = (int)Math.Floor(hh);
        var f = hh - i;
        var p = v * (1 - s);
        var q = v * (1 - (s * f));
        var u = v * (1 - (s * (1 - f)));
        return (i % 6) switch
        {
            0 => new Rgba(v, u, p, a),
            1 => new Rgba(q, v, p, a),
            2 => new Rgba(p, v, u, a),
            3 => new Rgba(p, q, v, a),
            4 => new Rgba(u, p, v, a),
            _ => new Rgba(v, p, q, a),
        };
    }
}

/// <summary>
/// 一块砖的颜色设置（游戏 scrFloor.ColorFloor 的参数）：建关卡时由关卡设置和 ColorTrack 事件定下（游戏存在每块砖的 ffxChangeTrack 组件上，运行中不改）。
/// <see cref="Start"/> 是条纹从哪块砖开始数（startOfColorChange），<see cref="AnimDuration"/> 是动画一周的秒数，<see cref="Style"/> 是轨道样式（TrackStyle 的序号）。
/// </summary>
public readonly record struct FloorPaint(TrackColorKind Kind, Rgba Color1, Rgba Color2, double AnimDuration, TrackPulseKind Pulse, double PulseLength, int Start, int Style);

/// <summary>
/// 轨道颜色：任一时刻每块砖的颜色和样式（2026-12-14 用户：轨道预览自己画、照游戏画，能往回拖），只算不画。
/// 照游戏（反编译 scrFloor.Update / ColorFloor、ffxRecolorFloorPlus，2026-12-14）：
/// <list type="bullet">
/// <item>单色、条纹是固定颜色；条纹按 (砖号 − 起点) 的奇偶取两种颜色。</item>
/// <item>发光 lerp(色1, 色2, (1 − cos 2πτ/d)/2)，闪烁 lerp(色1, 色2, τ mod d / d)，切换 τ mod d 前半色1、后半色2，
///   彩虹按色1的饱和度、明度把色相转一圈；τ = 时间 + 脉冲错开（向前 (1 − (砖号 mod L)/L)·d，向后 (砖号 mod L)/L·d）。
///   游戏用的是真实时间（Time.time），预览用歌曲时间，拖动时一样能算。音量色游戏跟着音量变，预览不分析音频，停在色1。</item>
/// <item>RecolorTrack：触发时把 start..end（隔 gapLength）的砖换成新设置，没勾的参数沿用砖当时的；
///   单色、条纹在 duration 内按缓动从触发时显示的颜色过渡到新颜色（上一个过渡先直接到终点），其他类型立刻换。</item>
/// </list>
/// RepeatEvents、条件事件不展开（近似：只按 RecolorTrack 本身触发一次）。
/// </summary>
public sealed class TrackPaint
{
    private readonly FloorPaint[] _floors;
    private readonly Recolor[] _events;
    private readonly int[] _offsets;  // 砖 i 的事件下标在 _byFloor[_offsets[i].._offsets[i + 1]]，按触发时间排好
    private readonly int[] _byFloor;
    private readonly Func<string?, double, double> _ease;

    /// <param name="floors">每块砖的初始设置，下标即砖号。</param>
    /// <param name="times">每块砖星球到达的时刻（秒，和音符同一个时钟），下标即砖号。</param>
    /// <param name="fx">TrackEffects.Extract 的结果（只读其中的 RecolorTrack）；没有就是不变色。</param>
    /// <param name="spbAt">某一时刻一拍几秒（换算事件的拍数）。</param>
    /// <param name="ease">缓动（名字、0–1 进度），用移动轨道那份 DOTween 缓动表；不给时线性。</param>
    public TrackPaint(IReadOnlyList<FloorPaint> floors, IReadOnlyList<double> times, JObject? fx, Func<double, double> spbAt, Func<string?, double, double>? ease = null)
    {
        _ease = ease ?? ((_, u) => u);
        _floors = new FloorPaint[floors.Count];
        for (var i = 0; i < floors.Count; i++)
        {
            _floors[i] = floors[i];
        }

        var events = new List<Recolor>();
        if (fx?["actions"] is JArray actions)
        {
            foreach (var token in actions)
            {
                if (token is JObject a && (string?)a["eventType"] == "RecolorTrack" && Read(a, times, spbAt, _floors.Length) is { } e)
                {
                    events.Add(e);
                }
            }
        }

        events.Sort((x, y) => x.T0.CompareTo(y.T0));
        _events = events.ToArray();

        // 每块砖受哪些事件影响：先数个数，再按时间顺序填（CSR）
        _offsets = new int[_floors.Length + 1];
        foreach (var e in _events)
        {
            for (var i = e.From; i <= e.To; i += e.Step)
            {
                _offsets[i + 1]++;
            }
        }

        for (var i = 0; i < _floors.Length; i++)
        {
            _offsets[i + 1] += _offsets[i];
        }

        _byFloor = new int[_offsets[_floors.Length]];
        var fill = new int[_floors.Length];
        for (var k = 0; k < _events.Length; k++)
        {
            var e = _events[k];
            for (var i = e.From; i <= e.To; i += e.Step)
            {
                _byFloor[_offsets[i] + fill[i]++] = k;
            }
        }
    }

    public int Count => _floors.Length;

    /// <summary>砖 i 在 t 时刻的颜色。</summary>
    public Rgba ColorAt(int i, double t)
    {
        if (i < 0 || i >= _floors.Length)
        {
            return Rgba.White;
        }

        var cur = _floors[i];
        var prev = cur;
        var last = -1;
        for (var k = _offsets[i]; k < _offsets[i + 1]; k++)
        {
            var e = _events[_byFloor[k]];
            if (e.T0 > t)
            {
                break;
            }

            prev = cur;
            cur = e.Apply(cur);
            last = _byFloor[k];
        }

        var shown = Raw(cur, i, t);
        if (last < 0)
        {
            return shown;
        }

        var ev = _events[last];
        if ((cur.Kind == TrackColorKind.Single || cur.Kind == TrackColorKind.Stripes) && ev.Duration > 0 && t < ev.T0 + ev.Duration)
        {
            var from = Raw(prev, i, ev.T0);
            return Rgba.Lerp(from, shown, _ease(ev.Ease, Math.Max(0, Math.Min(1, (t - ev.T0) / ev.Duration))));
        }

        return shown;
    }

    /// <summary>砖 i 在 t 时刻的轨道样式（TrackStyle 序号）。</summary>
    public int StyleAt(int i, double t)
    {
        if (i < 0 || i >= _floors.Length)
        {
            return 0;
        }

        var style = _floors[i].Style;
        for (var k = _offsets[i]; k < _offsets[i + 1]; k++)
        {
            var e = _events[_byFloor[k]];
            if (e.T0 > t)
            {
                break;
            }

            style = e.Style ?? style;
        }

        return style;
    }

    /// <summary>一组设置在 t 时刻显示的颜色（不含 RecolorTrack 的过渡）。</summary>
    public static Rgba Raw(FloorPaint p, int i, double t)
    {
        var d = p.AnimDuration > 1e-6 ? p.AnimDuration : 1;
        var tau = t + Pulse(p, i, d);
        switch (p.Kind)
        {
            case TrackColorKind.Stripes:
                return (i - p.Start) % 2 == 0 ? p.Color1 : p.Color2;
            case TrackColorKind.Glow:
                return Rgba.Lerp(p.Color1, p.Color2, (1 - Math.Cos(Math.PI * 2 * (tau / d))) / 2);
            case TrackColorKind.Blink:
                return Rgba.Lerp(p.Color1, p.Color2, Mod(tau, d) / d);
            case TrackColorKind.Switch:
                return Mod(tau, d) < d / 2 ? p.Color1 : p.Color2;
            case TrackColorKind.Rainbow:
                p.Color1.ToHsv(out _, out var s, out var v);
                return Rgba.FromHsv(tau / d, s, v, p.Color1.A);
            default:
                return p.Color1; // 单色；音量色不分析音频，停在色1
        }
    }

    private static double Pulse(FloorPaint p, int i, double d)
    {
        var len = p.PulseLength > 0 ? p.PulseLength : 1;
        return p.Pulse switch
        {
            TrackPulseKind.Forward => (1 - (1 / len * (i % len))) * d,
            TrackPulseKind.Backward => 1 / len * (i % len) * d,
            _ => 0,
        };
    }

    private static double Mod(double a, double b) => a - (b * Math.Floor(a / b));

    private static Recolor? Read(JObject a, IReadOnlyList<double> times, Func<double, double> spbAt, int count)
    {
        var floor = (int?)Num(a["floor"]);
        if (floor is not { } f || f < 0 || f >= count || f >= times.Count)
        {
            return null;
        }

        var time = times[f];
        var spb = spbAt(time);
        var t0 = time + ((Num(a["angleOffset"]) ?? 0) / 180 * spb);
        var duration = Math.Max(0, Num(a["duration"]) ?? 0) * spb;
        var from = Tile(a["startTile"], f, count - 1) ?? f;
        var to = Tile(a["endTile"], f, count - 1) ?? from;
        if (from > to)
        {
            (from, to) = (to, from);
        }

        var step = Math.Max(1, (int)Math.Round(Num(a["gapLength"]) ?? 0) + 1);
        return new Recolor(
            t0, duration, (string?)a["ease"], from, to, step,
            Enum<TrackColorKind>(a["trackColorType"]),
            Rgba.Parse((string?)a["trackColor"]),
            Rgba.Parse((string?)a["secondaryTrackColor"]),
            Num(a["trackColorAnimDuration"]),
            Enum<TrackPulseKind>(a["trackColorPulse"]),
            Num(a["trackPulseLength"]),
            Enum<TrackStyleKind>(a["trackStyle"]) is { } st ? (int)st : null);
    }

    /// <summary>相对砖号 [n, "ThisTile" | "Start" | "End"] 换成砖号（同 trackfx.js 的 resolveTile）。</summary>
    private static int? Tile(JToken? token, int floor, int last)
    {
        if (token is not JArray { Count: >= 1 } arr)
        {
            return null;
        }

        var n = Num(arr[0]) ?? 0;
        var rel = arr.Count > 1 ? (string?)arr[1] : null;
        var v = rel == "Start" ? n : rel == "End" ? last + n : floor + n;
        return (int)Math.Max(0, Math.Min(last, Math.Round(v)));
    }

    private static double? Num(JToken? token) =>
        token is { Type: JTokenType.Integer or JTokenType.Float } && (double)token is var v && !double.IsNaN(v) && !double.IsInfinity(v) ? v : null;

    private static T? Enum<T>(JToken? token)
        where T : struct, Enum =>
        token is { Type: JTokenType.String } && System.Enum.TryParse<T>((string?)token, out var v) ? v : null;

    /// <summary>轨道样式（游戏的 TrackStyle，顺序一样）：只在读 RecolorTrack 时用来认名字。</summary>
    private enum TrackStyleKind
    {
        Standard,
        Neon,
        NeonLight,
        Basic,
        Gems,
        Minimal,
    }

    /// <summary>一个 RecolorTrack：没写（没勾）的参数为 null，沿用砖当时的。</summary>
    private sealed record Recolor(
        double T0, double Duration, string? Ease, int From, int To, int Step,
        TrackColorKind? Kind, Rgba? Color1, Rgba? Color2, double? AnimDuration, TrackPulseKind? Pulse, double? PulseLength, int? Style)
    {
        public FloorPaint Apply(FloorPaint p) => new(
            Kind ?? p.Kind,
            Color1 ?? p.Color1,
            Color2 ?? p.Color2,
            AnimDuration ?? p.AnimDuration,
            Pulse ?? p.Pulse,
            PulseLength ?? p.PulseLength,
            Kind != null ? From : p.Start,
            Style ?? p.Style);
    }
}
