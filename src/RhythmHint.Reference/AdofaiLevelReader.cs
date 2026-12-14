using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using RhythmHint.Core;

namespace RhythmHint.Reference;

/// <summary>离线读出的一关：砖块时间（原曲秒数）、起始一拍的秒数、播放倍率，以及离线时间可能不准、校准时该跳过的事件。</summary>
/// <param name="Floors">每块砖（第 0 块是起点），交给 <see cref="FloorHits.From"/> 得到要按的砖。</param>
/// <param name="Crotchet">起始 BPM 一拍的秒数。</param>
/// <param name="PlaybackRate">settings.pitch / 100：实际播放比原曲快多少倍。</param>
/// <param name="Unsupported">离线结果可能和游戏里不同的事件（有的话校准时跳过这一关）。</param>
public sealed record AdofaiLevel(List<FloorInfo> Floors, double Crotchet, double PlaybackRate, IReadOnlyCollection<string> Unsupported)
{
    /// <summary>要按的砖（和游戏里的 Mod 同一套 FloorHits 规则）。</summary>
    public List<TileHit> Hits() => FloorHits.From(Floors, Crotchet);
}

/// <summary>
/// 难度校准、真实谱面测试、离线排键对照读 .adofai 的入口。砖块时间就是 Core 的 <see cref="LevelTiming"/>（游戏内曲库估算难度用的同一份），
/// 这里只把结果换成校准工具用的形状、读不出时抛异常，并标出校准要跳过的关卡：
/// 自由移动区（LevelTiming 只是近似，见 <see cref="LevelTimes.Approximated"/>）和 ScaleMargin（改判定区间，不改时间，但难度估算没算它）。
/// </summary>
public static class AdofaiLevelReader
{
    /// <summary>不改时间、但让这一关的难度和估算对不上的事件。</summary>
    private static readonly HashSet<string> CalibrationSkips = new(StringComparer.Ordinal) { "ScaleMargin" };

    public static AdofaiLevel Parse(string text) => Parse(text, out _);

    /// <summary>同时返回每块砖出去的方向（度，999 是中旋），供离线排键对照使用。</summary>
    /// <exception cref="FormatException">不是合法关卡、没有砖、BPM 不是正数，或事件读不出来。</exception>
    public static AdofaiLevel Parse(string text, out double[] angles)
    {
        var times = LevelTiming.Read(text) ?? throw new FormatException("读不出关卡：不是合法的 .adofai、没有砖、bpm 不是正数，或事件读不出来。");
        angles = times.Angles.ToArray();
        var unsupported = new SortedSet<string>(times.Approximated, StringComparer.Ordinal);
        unsupported.UnionWith(UsedEvents(text, CalibrationSkips));
        return new AdofaiLevel(times.Floors.ToList(), times.Crotchet, times.PlaybackRate, unsupported);
    }

    /// <summary>关卡里出现过（没关掉）的这几种事件。</summary>
    private static IEnumerable<string> UsedEvents(string text, HashSet<string> kinds)
    {
        if (LevelJson.TryParse(text) is not JObject { } root || root["actions"] is not JArray actions)
        {
            return Enumerable.Empty<string>();
        }

        return actions.OfType<JObject>()
            .Where(e => e["active"]?.Type != JTokenType.Boolean || (bool)e["active"]!)
            .Select(e => e["eventType"]?.Type == JTokenType.String ? (string)e["eventType"]! : string.Empty)
            .Where(kinds.Contains)
            .Distinct()
            .ToList();
    }
}
