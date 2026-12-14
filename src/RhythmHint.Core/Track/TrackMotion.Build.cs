using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace RhythmHint.Core;

/// <summary>构造时的部分：把关卡事件展开成每一次触发，再建每个属性的缓动时间线和每块砖的出现 / 消失时刻。</summary>
public sealed partial class TrackMotion
{
    private const int Dx = 0, Dy = 1, Rot = 2, Sx = 3, Sy = 4, Alpha = 5, PropCount = 6;

    /// <summary>按拍重复最多展开几次：防谱面写了离谱的次数把预览卡住（按砖重复到最后一块为止，本来就有上限）。</summary>
    private const int MaxBeatRepeats = 10000;

    /// <summary>各属性的默认底值（没有 PositionTrack 的砖）：位移 0、旋转 0、缩放 1、透明度 1。</summary>
    private static readonly double[] DefaultBase = { 0, 0, 0, 1, 1, 1 };

    /// <summary>出现 / 消失动画的形态。名字不同、形态相同的合成一种（Grow、Shrink、Extend、Retract 都是缩放）；Other 是认不出的（有出现消失的时刻，没有形态）。</summary>
    private enum AnimKind : byte
    {
        None,
        Fade,
        Grow,
        GrowSpin,
        Scatter,
        ScatterFar,
        Drop,
        Rise,
        Other,
    }

    /// <summary>一段缓动：t0 到 t1 从 from 缓到 to。</summary>
    private readonly record struct Tween(double T0, double T1, double From, double To, TrackEaseKind Ease);

    /// <summary>PositionTrack 定下的旋转、缩放、透明度（位置游戏里已经挪好了，在 <see cref="TrackTile"/> 里）。</summary>
    private readonly record struct TileBase(double Rot, double Sx, double Sy, double Alpha)
    {
        public double this[int prop] => prop switch
        {
            TrackMotion.Rot => Rot,
            TrackMotion.Sx => Sx,
            TrackMotion.Sy => Sy,
            TrackMotion.Alpha => Alpha,
            _ => 0, // 位移的底值都是 0：位置游戏里已经挪好了
        };
    }

    /// <summary>一组砖在一个属性上：底值、砖数、按开始时间排好的缓动列表。同组的砖这个属性始终一样。</summary>
    private sealed class Group
    {
        public Group(double baseValue, int size, List<Tween> tweens)
        {
            Base = baseValue;
            Size = size;
            Tweens = tweens;
        }

        public double Base { get; }

        public int Size { get; set; }

        public List<Tween> Tweens { get; }
    }

    /// <summary>一个属性：砖下标 → 组号，和各组；Memo* 是 Near 每帧按组号缓存的值。</summary>
    private sealed class Channel
    {
        public Channel(int[] of, List<Group> groups)
        {
            Of = of;
            Groups = groups;
        }

        public int[] Of { get; }

        public List<Group> Groups { get; }

        public double[] MemoValue { get; set; } = Array.Empty<double>();

        public long[] MemoStamp { get; set; } = Array.Empty<long>();
    }

    /// <summary>重复事件的规则（见 <see cref="ModifierTables"/>）。Count、Gap 用 double：谱面可能写离谱的大数，展开时自然停下。</summary>
    private sealed record RepeatInfo(bool Beat, double Interval, double Count, double Gap, bool Here);

    /// <summary>
    /// 事件里的相对砖号 <c>[n, "ThisTile" | "Start" | "End"]</c> 换成路径下标（限在 0..last）；不是数组时为 null。
    /// n 不是数时按 0，第二项认不出时按 ThisTile；取整同 JS 的 Math.round（.5 往大的方向）。
    /// </summary>
    public static int? ResolveTile(JToken? reference, int floor, int last)
    {
        if (reference is not JArray array)
        {
            return null;
        }

        var n = Num(array.Count > 0 ? array[0] : null) ?? 0;
        var kind = Str(array.Count > 1 ? array[1] : null);
        var v = kind == "Start" ? n : kind == "End" ? last + n : floor + n;
        return (int)Math.Max(0, Math.Min(last, JsRound(v)));
    }

    /// <summary>fx.beat：<c>[[时间, 一拍几秒], …]</c>，跳过不是数组、时间不是数、一拍不是正数的项。</summary>
    private static (double[] Time, double[] Spb) ReadBeats(JToken? token)
    {
        var time = new List<double>();
        var spb = new List<double>();
        if (token is JArray beats)
        {
            foreach (var b in beats)
            {
                if (b is JArray pair && pair.Count > 1 && Num(pair[0]) is { } t && Num(pair[1]) is > 0 and var s)
                {
                    time.Add(t);
                    spb.Add(s);
                }
            }
        }

        return (time.ToArray(), spb.ToArray());
    }

    /// <summary>fx.actions 里砖号对得上路径的事件（JSON 对象，floor 是路径里有的砖号）。</summary>
    private List<(JObject A, int Floor)> ReadActions(JToken? token)
    {
        var actions = new List<(JObject, int)>();
        if (token is JArray all)
        {
            foreach (var item in all)
            {
                if (item is JObject a && FloorOf(a["floor"]) is { } floor && _indexOf.ContainsKey(floor))
                {
                    actions.Add((a, floor));
                }
            }
        }

        return actions;
    }

    /// <summary>
    /// 重复事件、条件事件按砖号、标签建表（游戏里两者都只管同一块砖上带这个标签的事件）。
    /// repeat：砖号 → 标签 → 规则；同一块砖同一个标签后写的算数。
    /// 按拍（repeatType 不是 Floor，老谱面没写）：在本砖每隔 interval 拍再触发 repetitions 次；
    /// 按砖（Floor）：往后每隔 gapLength 块砖、到那块砖时再触发一次，共 floorCount 次；executeOnCurrentFloor 时 ThisTile 跟着那块砖。
    /// interval 不大于 0 的按拍重复游戏里也按砖走（开源重写 Re_ADOJAS 照游戏写的判断，这里照搬；这时次数仍取 repetitions）。缺的参数用游戏编辑器的默认值。
    /// judged：砖号 → 标签 → 完美时会不会触发（条件事件里写了 perfectTag 的为 true，只写在失误、失败等别的判定里的为 false）。
    /// </summary>
    private static (Dictionary<int, Dictionary<string, RepeatInfo>> Repeat, Dictionary<int, Dictionary<string, bool>> Judged) ModifierTables(
        List<(JObject A, int Floor)> actions)
    {
        var repeat = new Dictionary<int, Dictionary<string, RepeatInfo>>();
        var judged = new Dictionary<int, Dictionary<string, bool>>();
        foreach (var (a, floor) in actions)
        {
            var type = Str(a["eventType"]);
            if (type == "RepeatEvents")
            {
                var byFloor = Str(a["repeatType"]) == "Floor";
                var interval = byFloor ? -1 : Num(a["interval"]) ?? 1;
                var info = new RepeatInfo(
                    interval > 0, interval,
                    Math.Max(0, JsRound((byFloor ? Num(a["floorCount"]) : Num(a["repetitions"])) ?? 1)),
                    Math.Max(1, JsRound(Num(a["gapLength"]) ?? 1)),
                    a["executeOnCurrentFloor"] is JValue { Type: JTokenType.Boolean, Value: true });
                foreach (var tag in Tags(a["tag"]))
                {
                    TableOf(repeat, floor)[tag] = info;
                }
            }
            else if (type == "SetConditionalEvents")
            {
                foreach (var property in a.Properties())
                {
                    var key = property.Name;
                    if (key == "eventTag" || !key.EndsWith("Tag", StringComparison.Ordinal))
                    {
                        continue;
                    }

                    var table = TableOf(judged, floor);
                    foreach (var tag in Tags(property.Value))
                    {
                        if (tag != "NONE")
                        {
                            table[tag] = (table.TryGetValue(tag, out var perfect) && perfect) || key == "perfectTag";
                        }
                    }
                }
            }
        }

        return (repeat, judged);
    }

    private static Dictionary<string, T> TableOf<T>(Dictionary<int, Dictionary<string, T>> map, int floor)
    {
        if (!map.TryGetValue(floor, out var table))
        {
            map[floor] = table = new Dictionary<string, T>(StringComparer.Ordinal);
        }

        return table;
    }

    /// <summary>
    /// 关卡事件 → 每一次触发（存进 <see cref="_firings"/>）。
    /// 带标签的移动轨道按同一块砖上的重复事件展开成多次（第 0 次就是它自己）；出现消失动画、PositionTrack 不重复（游戏里也只用一次）。
    /// 条件事件管的事件只在判定时触发：预览不判定、按全程完美算，完美时触发的在本砖照常触发一次（近似：游戏里是落到砖上判完美时），
    /// 只在失误、失败、过早等判定时触发的不触发。
    /// </summary>
    private void Expand(List<(JObject A, int Floor)> actions)
    {
        var (repeat, judged) = ModifierTables(actions);
        foreach (var (a, floor) in actions)
        {
            var type = Str(a["eventType"]);
            if (type is "RepeatEvents" or "SetConditionalEvents")
            {
                continue;
            }

            var tags = Tags(a["eventTag"]);
            var index = _indexOf[floor];
            if (judged.TryGetValue(floor, out var cond) && tags.Any(cond.ContainsKey) && !tags.Any(t => cond.TryGetValue(t, out var perfect) && perfect))
            {
                continue;
            }

            RepeatInfo? info = null;
            if (type == "MoveTrack" && repeat.TryGetValue(floor, out var reps))
            {
                foreach (var tag in tags) // 几个标签取第一个对得上的
                {
                    if (reps.TryGetValue(tag, out info))
                    {
                        break;
                    }
                }
            }

            if (info != null)
            {
                RepeatInto(a, index, info);
            }
            else
            {
                _firings.Add(Fire(a, index, 0));
            }
        }
    }

    /// <summary>事件在第 index 块砖上触发，再晚 beats 拍（加上 angleOffset，180 度一拍）：拍数按那块砖的速度换算成秒。</summary>
    private TrackFiring Fire(JObject a, int index, double beats)
    {
        var time = _path[index].Time;
        var spb = SpbAt(time);
        return new TrackFiring(a, index, spb, time + ((Num(a["angleOffset"]) ?? 0) / 180 + beats) * spb);
    }

    /// <summary>
    /// 一个被重复的移动轨道。按砖重复、ThisTile 不跟着走的，在本砖上推迟到星球到那块砖的拍数：
    /// 每块砖按自己的速度折成拍数（游戏按砖块转过的角度算，和变速无关），再按本砖的速度换算成秒。
    /// </summary>
    private void RepeatInto(JObject a, int index, RepeatInfo r)
    {
        var floor = _path[index].Tile;
        for (long k = 0; k <= r.Count; k++)
        {
            if (r.Beat)
            {
                if (k > MaxBeatRepeats)
                {
                    break;
                }

                _firings.Add(Fire(a, index, r.Interval * k));
                continue;
            }

            var tile = floor + k * r.Gap;
            if (tile > int.MaxValue || !_indexOf.TryGetValue((int)tile, out var target))
            {
                break; // 过了最后一块砖
            }

            _firings.Add(r.Here ? Fire(a, target, 0) : Fire(a, index, BeatsTo(target) - BeatsTo(index)));
        }
    }

    /// <summary>从第 0 块砖到第 i 块砖经过了几拍（每块砖按它自己的速度折算）。第一次用到时算好。</summary>
    private double BeatsTo(int i)
    {
        if (_beatSum == null)
        {
            var sum = new double[_path.Length];
            for (var j = 1; j < _path.Length; j++)
            {
                sum[j] = sum[j - 1] + (_path[j].Time - _path[j - 1].Time) / SpbAt(_path[j - 1].Time);
            }

            _beatSum = sum;
        }

        return _beatSum[i];
    }

    /// <summary>PositionTrack：这块砖固定的旋转、缩放、透明度。同一块砖的几个事件按先后叠上去。</summary>
    private void BuildBase()
    {
        foreach (var f in _firings)
        {
            var a = f.Action;
            if (Str(a["eventType"]) != "PositionTrack")
            {
                continue;
            }

            var b = _base.TryGetValue(f.Index, out var old) ? old : new TileBase(0, 1, 1, 1);
            if (Num(a["rotation"]) is { } rotation)
            {
                b = b with { Rot = rotation };
            }

            var scale = a["scale"];
            if (Num(scale) is { } both)
            {
                b = b with { Sx = both / 100, Sy = both / 100 };
            }
            else if (scale is JArray xy)
            {
                if (Num(xy.Count > 0 ? xy[0] : null) is { } x)
                {
                    b = b with { Sx = x / 100 };
                }

                if (Num(xy.Count > 1 ? xy[1] : null) is { } y)
                {
                    b = b with { Sy = y / 100 };
                }
            }

            if (Num(a["opacity"]) is { } opacity)
            {
                b = b with { Alpha = opacity / 100 };
            }

            _base[f.Index] = b;
        }
    }

    /// <summary>一个属性的初始分组：按底值分，没有 PositionTrack（或底值和默认一样）的砖都在第 0 组。</summary>
    private Channel NewChannel(int prop)
    {
        var of = new int[_path.Length];
        var groups = new List<Group> { new(DefaultBase[prop], _path.Length, new List<Tween>()) };
        var byBase = new Dictionary<double, int> { [DefaultBase[prop]] = 0 };
        foreach (var pair in _base)
        {
            var value = pair.Value[prop];
            var key = value + 0.0; // -0 和 0 当成同一个底值（同 JS 的 Map），哈希也一样
            if (!byBase.TryGetValue(key, out var g))
            {
                byBase[key] = g = groups.Count;
                groups.Add(new Group(value, 0, new List<Tween>()));
            }

            if (g != 0)
            {
                of[pair.Key] = g;
                groups[g].Size++;
                groups[0].Size--;
            }
        }

        return new Channel(of, groups);
    }

    /// <summary>
    /// MoveTrack（按触发时刻排好，同一时刻按展开顺序）：每块受影响的砖、每个写了的属性，从触发那一刻的当前值缓到目标值。
    /// 旋转相对砖块原来（PositionTrack 定）的角度。
    /// </summary>
    private void BuildMoves()
    {
        for (var p = 0; p < PropCount; p++)
        {
            _channels[p] = NewChannel(p);
        }

        var moves = _firings.Where(f => Str(f.Action["eventType"]) == "MoveTrack").OrderBy(f => f.T0).ToList(); // OrderBy 是稳定排序
        var hits = new int[_path.Length + 1]; // Cover 用的计数，用完清零；组数不会超过砖数 + 1
        var touched = new List<int>();
        var groups = new List<Group>();
        var targets = new List<(int Prop, double To)>();
        foreach (var (a, index, spb, t0) in moves)
        {
            var s = ResolveTile(a["startTile"], index, _last) ?? index;
            var e = ResolveTile(a["endTile"], index, _last) ?? s;
            if (s > e)
            {
                (s, e) = (e, s);
            }

            var stepValue = Math.Max(1, JsRound(Num(a["gapLength"]) ?? 0) + 1);
            var step = stepValue > e - s ? e - s + 1 : (int)stepValue; // 一步跨过整个范围的只剩第一块，免得越界
            var t1 = t0 + Math.Max(0, Num(a["duration"]) ?? 0) * spb;
            var ease = TrackEase.Parse(Str(a["ease"]));

            targets.Clear();
            if (a["positionOffset"] is JArray offset)
            {
                if (Num(offset.Count > 0 ? offset[0] : null) is { } x)
                {
                    targets.Add((Dx, x * TileLength));
                }

                if (Num(offset.Count > 1 ? offset[1] : null) is { } y)
                {
                    targets.Add((Dy, y * TileLength));
                }
            }

            var scale = a["scale"];
            if (Num(scale) is { } both)
            {
                targets.Add((Sx, both / 100));
                targets.Add((Sy, both / 100));
            }
            else if (scale is JArray xy)
            {
                if (Num(xy.Count > 0 ? xy[0] : null) is { } x)
                {
                    targets.Add((Sx, x / 100));
                }

                if (Num(xy.Count > 1 ? xy[1] : null) is { } y)
                {
                    targets.Add((Sy, y / 100));
                }
            }

            if (Num(a["opacity"]) is { } opacity)
            {
                targets.Add((Alpha, opacity / 100));
            }

            // 每组从这一刻组里的当前值缓到目标值（同组的砖这一刻的值一样）
            foreach (var (prop, to) in targets)
            {
                Cover(_channels[prop], s, e, step, hits, touched, groups);
                foreach (var g in groups)
                {
                    g.Tweens.Add(new Tween(t0, t1, Sample(g, t0), to, ease));
                }
            }

            if (Num(a["rotationOffset"]) is { } rotation)
            {
                Cover(_channels[Rot], s, e, step, hits, touched, groups);
                foreach (var g in groups)
                {
                    g.Tweens.Add(new Tween(t0, t1, Sample(g, t0), g.Base + rotation, ease));
                }
            }
        }

        foreach (var ch in _channels)
        {
            ch.MemoValue = new double[ch.Groups.Count];
            ch.MemoStamp = new long[ch.Groups.Count];
        }
    }

    /// <summary>
    /// s..e（隔 step 块）这些砖在一个属性上要加一段缓动：把涉及的组填进 into，由调用方给每组加。
    /// 整组都被盖住的直接用；只盖住一部分的，把盖住的砖拆成新组（复制已有的缓动列表），所以同组的砖缓动始终一样。
    /// </summary>
    private static void Cover(Channel ch, int s, int e, int step, int[] hits, List<int> touched, List<Group> into)
    {
        var of = ch.Of;
        var groups = ch.Groups;
        touched.Clear();
        into.Clear();
        for (var i = s; i <= e; i += step)
        {
            if (hits[of[i]]++ == 0)
            {
                touched.Add(of[i]);
            }
        }

        var split = false;
        foreach (var g in touched)
        {
            var whole = groups[g];
            if (hits[g] == whole.Size)
            {
                into.Add(whole);
                hits[g] = 0;
                continue;
            }

            var part = new Group(whole.Base, hits[g], new List<Tween>(whole.Tweens));
            whole.Size -= part.Size;
            groups.Add(part);
            hits[g] = groups.Count; // 记下新组号 + 1，下面把盖住的砖挪过去
            into.Add(part);
            split = true;
        }

        if (!split)
        {
            return;
        }

        for (var i = s; i <= e; i += step)
        {
            var moved = hits[of[i]];
            if (moved != 0)
            {
                of[i] = moved - 1;
            }
        }

        foreach (var g in touched)
        {
            hits[g] = 0;
        }
    }

    /// <summary>
    /// AnimateTrack：每块砖用的出现 / 消失方式（这块砖及以前最后一个事件定的，没有用关卡设置），再算每块砖出现、消失的时刻：
    /// showFrom 之前、showUntil 之后完全看不见，appearEnd 之前在出现、fadeFrom 之后在消失，中间原样。没有动画的那一头是 ±无穷。
    /// 出现：星球到这块砖前 beatsAhead 拍开始，消失：星球到过这块砖 beatsBehind 拍后开始；动画时长取半拍（0.12–0.6 秒，近似）。
    /// </summary>
    private void BuildAnimations(JObject? settings)
    {
        // 关卡设置按 JS 的 `||`：空字符串、0、false 当没写；写了别的类型当认不出的动画
        var appear = SettingAnim(settings?["trackAnimation"]);
        var ahead = Num(settings?["beatsAhead"]) ?? 3;
        var disappear = SettingAnim(settings?["trackDisappearAnimation"]);
        var behind = Num(settings?["beatsBehind"]) ?? 4;

        var events = _firings.Where(f => Str(f.Action["eventType"]) == "AnimateTrack").OrderBy(f => f.Index).ToList();
        var k = 0;
        for (var i = 0; i < _path.Length; i++)
        {
            while (k < events.Count && events[k].Index <= i)
            {
                var a = events[k++].Action;
                if (Str(a["trackAnimation"]) is { } appearName)
                {
                    appear = AnimOf(appearName);
                }

                ahead = Num(a["beatsAhead"]) ?? ahead;
                if (Str(a["trackDisappearAnimation"]) is { } disappearName)
                {
                    disappear = AnimOf(disappearName);
                }

                behind = Num(a["beatsBehind"]) ?? behind;
            }

            _appear[i] = appear;
            _disappear[i] = disappear;
            var time = _path[i].Time;
            var spb = SpbAt(time);
            var dur = Math.Max(0.12, Math.Min(0.6, spb / 2));
            _showFrom[i] = _appearEnd[i] = double.NegativeInfinity;
            _fadeFrom[i] = _showUntil[i] = double.PositiveInfinity;
            if (appear != AnimKind.None)
            {
                _showFrom[i] = time - ahead * spb;
                _appearEnd[i] = _showFrom[i] + dur;
            }

            if (disappear != AnimKind.None)
            {
                _fadeFrom[i] = time + behind * spb;
                _showUntil[i] = _fadeFrom[i] + dur;
            }
        }
    }

    private static AnimKind SettingAnim(JToken? token)
    {
        if (token is JValue { Type: JTokenType.String, Value: string name })
        {
            return name.Length == 0 ? AnimKind.None : AnimOf(name);
        }

        return Truthy(token) ? AnimKind.Other : AnimKind.None;
    }

    private static AnimKind AnimOf(string name) => name switch
    {
        "None" => AnimKind.None,
        "Fade" => AnimKind.Fade,
        "Grow" or "Shrink" or "Extend" or "Retract" => AnimKind.Grow,
        "Grow_Spin" or "Shrink_Spin" => AnimKind.GrowSpin,
        "Assemble" or "Scatter" => AnimKind.Scatter,
        "Assemble_Far" or "Scatter_Far" => AnimKind.ScatterFar,
        "Drop" => AnimKind.Drop,
        "Rise" => AnimKind.Rise,
        _ => AnimKind.Other,
    };

    // ---------- 读 JSON：照 trackfx.js 的写法（num、typeof === 'string'、真值） ----------

    /// <summary>有限的数（整数或小数）；别的（缺失、null、字符串、NaN、无穷）为 null。同 trackfx.js 的 num()。</summary>
    private static double? Num(JToken? token)
    {
        if (token is JValue { Type: JTokenType.Integer or JTokenType.Float } value)
        {
            var d = (double)value;
            return double.IsNaN(d) || double.IsInfinity(d) ? null : d;
        }

        return null;
    }

    private static string? Str(JToken? token) => token is JValue { Type: JTokenType.String, Value: string s } ? s : null;

    /// <summary>砖号：是整数值的数才算（2.0 也算 2，同 JS）。</summary>
    private static int? FloorOf(JToken? token) =>
        Num(token) is { } d && d == Math.Floor(d) && d >= int.MinValue && d <= int.MaxValue ? (int)d : null;

    /// <summary>空格分开的几个标签；不是字符串时没有标签。</summary>
    private static string[] Tags(JToken? token) =>
        Str(token) is { } s ? s.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries) : Array.Empty<string>();

    /// <summary>JS 的真值：null、缺失、false、0、NaN、空字符串为假，对象和数组为真。</summary>
    private static bool Truthy(JToken? token) => token switch
    {
        null => false,
        JValue { Type: JTokenType.Null or JTokenType.Undefined } => false,
        JValue { Type: JTokenType.Boolean } b => (bool)b,
        JValue { Type: JTokenType.Integer or JTokenType.Float } n => (double)n is var d && d != 0 && !double.IsNaN(d),
        JValue { Type: JTokenType.String } s => ((string?)s)?.Length > 0,
        _ => true,
    };

    /// <summary>同 JS 的 Math.round：.5 往大的方向取（C# 的 Math.Round 默认取偶数）。</summary>
    private static double JsRound(double x)
    {
        var r = Math.Floor(x);
        return x - r >= 0.5 ? r + 1 : r;
    }
}
