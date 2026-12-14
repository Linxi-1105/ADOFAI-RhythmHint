using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace RhythmHint.Core;

/// <summary>不开游戏从关卡文件算出的砖块。</summary>
/// <param name="Floors">每块砖（含第 0 块起点砖），可直接交给 <see cref="FloorHits.From"/>。</param>
/// <param name="Crotchet">起始 BPM 下一拍的秒数（60 / settings.bpm），即 FloorHits.From 的 crotchet。</param>
public sealed record LevelTimes(IReadOnlyList<FloorInfo> Floors, double Crotchet);

/// <summary>
/// 只读 .adofai 关卡文件的文本，复现游戏载入关卡时算出的砖块数据（scrFloor 的 entryTime、angleLength、speed、
/// holdLength、auto、midSpin、tapsNeeded），供手序编辑器的曲库在后台线程估算没在游戏里载入过的关卡的难度。
/// 不引用 Unity，可在任意线程调用。
///
/// 依据（反编译的 Assembly-CSharp）：
/// - 砖块方向：scrLevelMaker.InstantiateFloatFloors（angleData，999 为中旋：出角等于入角，这块砖记 midSpin）；
///   老关卡（version &lt; 5 或 legacySpriteTiles，LevelData.Decode 的 isOldLevel）走 InstantiateStringFloors，
///   相对字母按入角加减（FloorHelper.PathIdToRadians）；新关卡的 pathData 先由 FloorHelper.MigratePathData 换成 angleData。
/// - 事件分到砖上：scnGame.ApplyEventsToFloors 里的 ApplyCoreEventsToFloors（只看事件所在的砖，不看 RepeatEvents）；
///   自动砖、星球数取自同一方法后半段的逐砖循环（AutoPlayTiles 的 enabled 从这块砖起一直生效）。
/// - 时间和转角：scrLevelMaker.CalculateFloorEntryTimes、CalculateSingleFloorAngleLength、CalculateFloorAngleLengths；
///   角度工具在 scrMisc（GetAngleMoved、GetTimeBetweenAngles、GetInverseAnglePerBeatMultiplanet）。
///
/// 时间起点（CalculateFloorEntryTimes）：第 0 块的 entryTime 为 0；第 1 块 = 起始一拍 × (倒计时拍数 − 1) + 第 0 块转角的时间，
/// 也就是第 1 块起含倒计时（settings.countdownTicks，默认 4；scrConductor.countdownSpeedMultiplier 恒为 1）。
/// 不含 offset；不含 pitch（游戏另存 entryTimePitchAdj = entryTime / pitch，GameReader 读的是 entryTime），所以这里也不管 pitch。
/// 第 0 块上的 Pause、Hold 不计入时间（游戏的累加从第 1 块开始）。
///
/// 只是近似或没做的：
/// - FreeRoam：只照 ApplyCoreEventsToFloors 加上额外拍数（max(转角拍数, duration − 转角拍数)），自由移动区里的砖不是 listFloors，
///   这里和 GameReader 一样不算；转角拍数按载入时的初始状态（顺时针、两颗星球、无长按）算，游戏用的是上一次算出的 angleLength。
/// - SetSpeed 的 angleOffset（砖中途变速）照游戏算这块砖的平均速度；BPM 为 0 或读不出的变速事件忽略（游戏会得出无穷大）。
/// - 最后一块砖的转角按事件处理后的状态算（游戏在事件处理之前算一次，第一次载入时都是 180°）；FloorHits 不用它。
/// - 主线关卡 pathData 里的速度、旋转标记字母（游戏编辑器专用）不认，当作不是砖跳过。
/// - 游戏 isFake 砖只在编辑器里出现，这里没有。
/// </summary>
public static class LevelTiming
{
    private const double Tau = Math.PI * 2;

    /// <summary>第 0 块的入角（scrLevelMaker.CalculateFloorAngleLengths）：从左边进来。</summary>
    private const double StartEntry = 4.71238898038469;

    /// <summary>老关卡 pathData 里算砖的字母（scrLevelMaker.InstantiateStringFloors）；别的字母是修饰，不算砖。</summary>
    private const string OldTileLetters = "UDLRQEZCthTFGByjHJMN!56789qWVYAxop";

    /// <summary>pathData 绝对方向字母（度，逆时针、右为 0）；同 FloorHelper.TryGetPathInDegrees。</summary>
    private static readonly Dictionary<char, double> PathDegrees = new()
    {
        ['R'] = 0,
        ['p'] = 15,
        ['J'] = 30,
        ['E'] = 45,
        ['T'] = 60,
        ['o'] = 75,
        ['U'] = 90,
        ['q'] = 105,
        ['G'] = 120,
        ['Q'] = 135,
        ['H'] = 150,
        ['W'] = 165,
        ['L'] = 180,
        ['x'] = 195,
        ['N'] = 210,
        ['Z'] = 225,
        ['F'] = 240,
        ['V'] = 255,
        ['D'] = 270,
        ['Y'] = 285,
        ['B'] = 300,
        ['C'] = 315,
        ['M'] = 330,
        ['A'] = 345,
        ['!'] = 999,
    };

    /// <summary>新关卡 pathData 相对字母：在上一块的方向上加多少度（FloorHelper.MigratePathData）。</summary>
    private static readonly Dictionary<char, double> MigrateDeltas = new()
    {
        ['5'] = 72,
        ['6'] = -72,
        ['7'] = 52,
        ['8'] = -52,
        ['9'] = -30,
        ['h'] = 120,
        ['j'] = -120,
        ['t'] = 60,
        ['y'] = 300,
    };

    /// <summary>老关卡 pathData 相对字母：在入角上加多少弧度（FloorHelper.PathIdToRadians，顺时针为正；老关卡不会反向）。</summary>
    private static readonly Dictionary<char, double> OldDeltas = new()
    {
        ['t'] = Math.PI / 3,
        ['h'] = 2.094395160675049,
        ['y'] = -Math.PI / 3,
        ['j'] = -2.094395160675049,
        ['5'] = 1.8849555253982544,
        ['6'] = -1.8849555253982544,
        ['7'] = 2.243994951248169,
        ['8'] = -2.243994951248169,
        ['9'] = 3.665191411972046,
    };

    private sealed class Tile
    {
        public double Entry;
        public double Exit;
        public bool MidSpin;
        public bool Ccw;
        public int Planets = 2;
        public int Hold = -1;
        public double ExtraBeats;
        public double Speed = 1;
        public bool Auto;
        public int Taps = 1;
    }

    /// <summary>读一份关卡文件；读不出来（不是合法关卡、没有砖、BPM 不是正数）时返回 null。</summary>
    public static LevelTimes? Read(string levelText)
    {
        if (string.IsNullOrEmpty(levelText))
        {
            return null;
        }

        var spans = LevelHeader.TopLevel(levelText);
        if (!spans.TryGetValue("settings", out var settingsSpan) || Parse(levelText, settingsSpan) is not JObject settings)
        {
            return null;
        }

        var bpm = Num(settings, "bpm", 0);
        if (!(bpm > 0) || double.IsInfinity(bpm))
        {
            return null;
        }

        var tiles = ReadTiles(levelText, spans, settings);
        if (tiles == null || tiles.Count < 2)
        {
            return null;
        }

        var events = ReadEvents(levelText, spans, tiles.Count);
        if (events == null)
        {
            return null;
        }

        ApplyEvents(tiles, events, bpm);
        var countdown = (int)Num(settings, "countdownTicks", 4);
        return new LevelTimes(Compute(tiles, bpm, countdown), 60 / bpm);
    }

    /// <summary>每块砖的入角、出角（游戏的弧度：上为 0、顺时针为正）和中旋标记。</summary>
    private static List<Tile>? ReadTiles(string text, Dictionary<string, (int Start, int Length)> spans, JObject settings)
    {
        var degrees = new List<double>();
        if (spans.TryGetValue("angleData", out var angleSpan))
        {
            if (Parse(text, angleSpan) is not JArray array)
            {
                return null;
            }

            var previous = 0.0;
            foreach (var item in array)
            {
                previous = Num(item, previous);
                degrees.Add(previous);
            }

            return Build(degrees);
        }

        if (!spans.TryGetValue("pathData", out var pathSpan) || Parse(text, pathSpan) is not JValue { Type: JTokenType.String } pathToken)
        {
            return null;
        }

        var path = (string)pathToken!;
        var old = Num(settings, "version", 0) < 5 || Bool(settings["legacySpriteTiles"], false);
        if (old)
        {
            return BuildOld(path);
        }

        var last = 0.0;
        foreach (var c in path)
        {
            last = PathDegrees.TryGetValue(c, out var absolute) ? absolute
                : last + (MigrateDeltas.TryGetValue(c, out var delta) ? delta : 0);
            degrees.Add(last);
        }

        return Build(degrees);
    }

    /// <summary>scrLevelMaker.InstantiateFloatFloors：出角 = (90° − 方向)，999 时出角等于入角；下一块入角 = 出角 + 180°。</summary>
    private static List<Tile> Build(List<double> degrees)
    {
        var tiles = new List<Tile>(degrees.Count + 1) { new() { Entry = StartEntry } };
        foreach (var a in degrees)
        {
            var current = tiles[tiles.Count - 1];
            current.MidSpin = a == 999;
            current.Exit = current.MidSpin ? current.Entry : (90 - a) * Math.PI / 180;
            tiles.Add(new Tile { Entry = (current.Exit + Math.PI) % Tau });
        }

        Close(tiles);
        return tiles;
    }

    /// <summary>scrLevelMaker.InstantiateStringFloors：老关卡逐字母取出角，相对字母按入角加减。</summary>
    private static List<Tile> BuildOld(string path)
    {
        var tiles = new List<Tile> { new() { Entry = StartEntry } };
        foreach (var c in path)
        {
            if (OldTileLetters.IndexOf(c) < 0)
            {
                continue;
            }

            var current = tiles[tiles.Count - 1];
            current.MidSpin = c == '!';
            current.Exit = current.MidSpin ? current.Entry
                : PathDegrees.TryGetValue(c, out var absolute) ? (90 - absolute) * Math.PI / 180
                : Mod(current.Entry + OldDeltas[c], Tau);
            tiles.Add(new Tile { Entry = (current.Exit + Math.PI) % Tau });
        }

        Close(tiles);
        return tiles;
    }

    /// <summary>最后一块砖的出角是入角 + 180°（两个 InstantiateXxxFloors 的结尾）。</summary>
    private static void Close(List<Tile> tiles)
    {
        var last = tiles[tiles.Count - 1];
        last.Exit = last.Entry + Math.PI;
    }

    /// <summary>每块砖上开着的事件（"active": false 的不要，砖号越界的不要），按文件里的顺序。</summary>
    private static List<JObject>[]? ReadEvents(string text, Dictionary<string, (int Start, int Length)> spans, int count)
    {
        var perFloor = new List<JObject>[count];
        for (var i = 0; i < count; i++)
        {
            perFloor[i] = new List<JObject>();
        }

        if (!spans.TryGetValue("actions", out var actionsSpan))
        {
            return perFloor; // 没有事件：照常算
        }

        if (Parse(text, actionsSpan) is not JArray actions)
        {
            return null; // 事件读不出来：变速、长按都不知道，算出来的时间不可信
        }

        foreach (var item in actions)
        {
            if (item is not JObject e || !Bool(e["active"], true))
            {
                continue;
            }

            var floor = Num(e["floor"], -1);
            if (floor >= 0 && floor < count && floor == Math.Floor(floor))
            {
                perFloor[(int)floor].Add(e);
            }
        }

        return perFloor;
    }

    /// <summary>
    /// scnGame.ApplyEventsToFloors 的 ApplyCoreEventsToFloors：逐砖处理这块砖上的事件，旋转方向、速度、星球数、自动砖往后一直生效；
    /// 长按、多押、暂停只管这一块。
    /// </summary>
    private static void ApplyEvents(List<Tile> tiles, List<JObject>[] events, double bpm)
    {
        var multiplier = 1.0; // 相对起始 BPM 的倍率
        var ccw = false;
        var planets = 2;
        var auto = false;
        for (var i = 0; i < tiles.Count; i++)
        {
            var tile = tiles[i];
            var hasNext = i + 1 < tiles.Count;
            var speeds = new List<JObject>();
            foreach (var e in events[i])
            {
                switch (Str(e["eventType"]))
                {
                    case "Twirl":
                        ccw = !ccw; // 这块砖本身就反向
                        break;
                    case "SetSpeed":
                        speeds.Add(e);
                        break;
                    case "Pause":
                        if (hasNext && !tile.MidSpin)
                        {
                            tile.ExtraBeats += Num(e["duration"], 0);
                        }

                        break;
                    case "FreeRoam":
                        var duration = (int)Num(e["duration"], 0);
                        if (hasNext && duration >= 2)
                        {
                            var beats = InitialAngle(tile) / Math.PI;
                            tile.ExtraBeats += Math.Max(beats, duration - beats);
                        }

                        break;
                    case "Hold":
                        var hold = (int)Num(e["duration"], 0);
                        tile.Hold = hasNext && hold >= 0 ? hold : -1;
                        break;
                    case "MultiPlanet":
                        planets = Math.Min(Math.Max(Planets(e["planets"]), 2), 3);
                        if (i > 0 && tiles[i - 1].MidSpin)
                        {
                            tiles[i - 1].Planets = planets; // 中旋砖上切换星球数时，中旋那块也算新的星球数
                        }

                        break;
                    case "Multitap":
                        tile.Taps = (int)Num(e["taps"], 1);
                        break;
                    case "AutoPlayTiles":
                        auto = Bool(e["enabled"], false);
                        break;
                }
            }

            tile.Speed = speeds.Count > 0 ? Speed(tile, speeds, bpm, ccw, ref multiplier) : multiplier;
            tile.Ccw = ccw;
            tile.Planets = planets;
            tile.Auto = auto;
        }
    }

    /// <summary>
    /// 一块砖上的 SetSpeed（ApplyCoreEventsToFloors）：按 angleOffset 分组，每组最后一个是 Bpm 时直接取 beatsPerMinute，
    /// 否则从头依次套用（Multiplier 在当前 BPM 上乘 bpmMultiplier）。全都在砖的起点（angleOffset 0）时这块砖的速度就是新倍率；
    /// 有砖中途变速时，这块砖的速度取走完它的平均速度。之后的砖沿用最后的倍率。
    /// </summary>
    private static double Speed(Tile tile, List<JObject> events, double bpm, bool ccw, ref double multiplier)
    {
        var offsets = events.Select(e => Num(e["angleOffset"], 0)).Distinct().OrderBy(o => o).ToList();
        var tileDegrees = Math.Abs(tile.Entry - tile.Exit) < 0.001 ? 360 : GetAngleMoved(tile.Entry, tile.Exit, !ccw) * 180 / Math.PI;
        var seconds = offsets[0] / 180 * (60 / (bpm * multiplier));
        var midway = false;
        foreach (var offset in offsets)
        {
            var group = events.Where(e => Num(e["angleOffset"], 0) == offset).ToList();
            var next = offsets.FirstOrDefault(o => o > offset); // 游戏用 List.Find，找不到得 0
            if (next == 0)
            {
                next = tileDegrees;
            }

            double newBpm;
            if (IsBpm(group[group.Count - 1]))
            {
                newBpm = Num(group[group.Count - 1]["beatsPerMinute"], 0);
            }
            else
            {
                newBpm = 0;
                for (var k = 0; k < group.Count; k++)
                {
                    newBpm = IsBpm(group[k]) ? Num(group[k]["beatsPerMinute"], 0)
                        : (k == 0 ? bpm * multiplier : newBpm) * Num(group[k]["bpmMultiplier"], 1);
                }
            }

            if (!(newBpm > 0) || double.IsInfinity(newBpm))
            {
                continue; // 游戏里会除以 0；这里当作没有这一组
            }

            seconds += (next - offset) / 180 * (60 / newBpm);
            midway |= offset > 0 && offset <= tileDegrees;
            multiplier = newBpm / bpm;
        }

        return midway && seconds > 0 ? 60 / seconds * (tileDegrees / 180) / bpm : multiplier;
    }

    /// <summary>SetSpeed 的 speedType：Bpm 或 Multiplier（字符串或枚举序号），没写按 Bpm（老关卡只有 beatsPerMinute）。</summary>
    private static bool IsBpm(JObject e) => e["speedType"] switch
    {
        JValue { Type: JTokenType.String } v => !string.Equals((string)v!, "Multiplier", StringComparison.OrdinalIgnoreCase),
        JValue { Type: JTokenType.Integer } v => (long)v! != 1,
        _ => true,
    };

    /// <summary>MultiPlanet 的 planets：数字，或枚举名 TwoPlanets / ThreePlanets（PlanetCount）。</summary>
    private static int Planets(JToken? token) => token is JValue { Type: JTokenType.String } v
        ? (string)v! switch
        {
            "ThreePlanets" => 3,
            "TwoPlanets" => 2,
            _ => (int)Num(token, 2),
        }
        : (int)Num(token, 2);

    /// <summary>
    /// scrLevelMaker.CalculateFloorEntryTimes 和 CalculateSingleFloorAngleLength、CalculateFloorAngleLengths。
    /// </summary>
    private static List<FloorInfo> Compute(List<Tile> tiles, double bpm, int countdownTicks)
    {
        var crotchet = 60 / bpm;
        var floors = new List<FloorInfo>(tiles.Count);
        var first = tiles[0];

        // 第 0 块：倒计时减一拍 + 第 0 块的转角（不按星球数、中旋修正，也没有转满一圈的特例）
        var firstMoved = GetAngleMoved(first.Entry, first.Exit, !first.Ccw);
        var time = (crotchet * (countdownTicks - 1)) + (firstMoved / Math.PI * (crotchet / first.Speed));
        floors.Add(Info(0, 0, first, ((countdownTicks - 1) * Math.PI) + firstMoved));

        for (var i = 1; i < tiles.Count; i++)
        {
            var tile = tiles[i];
            var beat = crotchet / tile.Speed; // 这块砖上一拍几秒
            var moved = Moved(tile, tiles[i - 1].MidSpin);
            var angle = moved;
            if (moved <= 1E-06 || moved >= 6.283184307179586)
            {
                angle = tile.MidSpin ? 0 : Tau; // 发夹弯：转满一圈
            }

            if (tile.Hold > 0)
            {
                angle += tile.Hold * Tau; // 长按 n：多转 n 圈
            }

            floors.Add(Info(i, time, tile, angle));
            if (i + 1 >= tiles.Count)
            {
                break;
            }

            // 时间用的阈值和转角略有不同（游戏两处常数不一样），照抄
            var span = moved <= 1E-06 || moved >= 6.283184482025146 ? (tile.MidSpin ? 0 : 2 * beat) : moved / Math.PI * beat;
            time += span;
            if (tile.Hold > 0)
            {
                time += tile.Hold * 2 * beat;
            }

            time += tile.ExtraBeats * beat;
        }

        return floors;
    }

    private static FloorInfo Info(int seq, double time, Tile tile, double radians) =>
        new(seq, time, tile.Hold > -1, tile.Auto || tile.MidSpin, radians * 180 / Math.PI, tile.Speed, tile.Taps);

    /// <summary>
    /// 星球在这块砖上转过的角度（弧度，未处理转满一圈）：三颗星球时少转 60°（GetInverseAnglePerBeatMultiplanet）；
    /// 中旋砖不修正；上一块是中旋且三颗星球时再退一圈加 60°。
    /// </summary>
    private static double Moved(Tile tile, bool previousMidSpin)
    {
        var sign = tile.Ccw ? -1 : 1;
        var shift = InverseAnglePerBeat(tile.Planets) * sign;
        if (tile.MidSpin)
        {
            shift = 0;
        }

        if (previousMidSpin && tile.Planets > 2)
        {
            shift -= (Tau + InverseAnglePerBeat(tile.Planets)) * sign;
        }

        return GetAngleMoved(tile.Entry + shift, tile.Exit + (tile.MidSpin ? shift : 0), !tile.Ccw);
    }

    /// <summary>FreeRoam 用的转角：载入时砖块的初始状态（顺时针、两颗星球、无长按）下的 angleLength。</summary>
    private static double InitialAngle(Tile tile)
    {
        var moved = GetAngleMoved(tile.Entry, tile.Exit, true);
        return moved <= 1E-06 || moved >= 6.283184307179586 ? (tile.MidSpin ? 0 : Tau) : moved;
    }

    private static double InverseAnglePerBeat(int planets) => 3.1415926 * (planets - 2.0) / planets;

    private static double GetAngleMoved(double entry, double exit, bool clockwise) => Mod((exit - entry) * (clockwise ? 1 : -1), Tau);

    private static double Mod(double x, double m) => ((x % m) + m) % m;

    /// <summary>容错地解析一段 JSON（游戏写的文件常有尾随逗号、注释）；解析失败为 null。</summary>
    private static JToken? Parse(string text, (int Start, int Length) span)
    {
        try
        {
            return JToken.Parse(text.Substring(span.Start, span.Length));
        }
        catch (JsonReaderException)
        {
            return null;
        }
    }

    private static string Str(JToken? token) => token is JValue { Type: JTokenType.String } v ? (string)v! : string.Empty;

    private static double Num(JObject o, string key, double fallback) => Num(o[key], fallback);

    private static double Num(JToken? token, double fallback) => token?.Type switch
    {
        JTokenType.Integer or JTokenType.Float => (double)token,
        JTokenType.String when double.TryParse((string)token!, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) => v,
        _ => fallback,
    };

    /// <summary>布尔值：true / false，或老关卡的 "Enabled" / "Disabled"、"true" / "false"。</summary>
    private static bool Bool(JToken? token, bool fallback) => token?.Type switch
    {
        JTokenType.Boolean => (bool)token,
        JTokenType.String => (string)token! switch
        {
            var s when s.Equals("Enabled", StringComparison.OrdinalIgnoreCase) || s.Equals("true", StringComparison.OrdinalIgnoreCase) => true,
            var s when s.Equals("Disabled", StringComparison.OrdinalIgnoreCase) || s.Equals("false", StringComparison.OrdinalIgnoreCase) => false,
            _ => fallback,
        },
        _ => fallback,
    };
}
