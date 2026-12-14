using System;
using System.Collections.Generic;
using System.Globalization;

namespace RhythmHint.Core;

/// <summary>
/// 太鼓条音符下方的时值（2026-12-14 玩家看了「全节奏提示」视频 BV1XeyTzMEV4 后建议，用户定默认开）：
/// 这个音符到下一个音符的间隔是几分音符，一拍算四分音符，只写分母（8 = 半拍，12 = 三连音八分，16 = 四分之一拍）。
/// 照视频的写法：写「到下一个」（乐谱里音符时值的意思），一拍及更慢的不写，太密时隔开写。
/// 一拍多长按太鼓条上画的节拍线（<see cref="BeatGrid.Infer"/>），同手序编辑器的 musicBeat；
/// 不按 BPM 框里的砖块 BPM，那常是谱师为转角设的数（777 里到 7777）。
/// </summary>
public static class NoteValues
{
    /// <summary>间隔和标准时值相差多少还算这个时值（相对误差，同手序编辑器 model.js 的 noteValue）。</summary>
    public const double Tolerance = 0.03;

    /// <summary>
    /// 写得出来的分母，从慢到快：6 是四分三连音（2/3 拍），其余是半拍、三分之一拍……三十二分之一拍。
    /// 附点（3/4 拍、3/8 拍）、五连七连这类不在里面的不写：只写分母表达不了，写成别的数会误导。
    /// </summary>
    private static readonly int[] Denominators = { 6, 8, 12, 16, 24, 32, 48, 64, 96, 128 };

    /// <summary>分母的文字，每帧画时不用重新生成字符串。</summary>
    private static readonly string[] Texts = Array.ConvertAll(Denominators, d => d.ToString(CultureInfo.InvariantCulture));

    /// <summary>间隔 gap 秒、一拍 secondsPerBeat 秒时是几分音符；认不出、一拍及更慢时返回 0（不写）。</summary>
    public static int Of(double gap, double secondsPerBeat)
    {
        if (!(gap > 0) || !(secondsPerBeat > 0) || double.IsInfinity(gap) || double.IsInfinity(secondsPerBeat))
        {
            return 0;
        }

        var beats = gap / secondsPerBeat;
        foreach (var d in Denominators)
        {
            var target = 4.0 / d;
            if (Math.Abs(beats - target) <= Tolerance * target)
            {
                return d;
            }
        }

        return 0;
    }

    /// <summary>分母的文字（<see cref="Of"/> 的结果）；0 是空串。</summary>
    public static string Text(int value)
    {
        var i = Array.IndexOf(Denominators, value);
        return i >= 0 ? Texts[i] : value > 0 ? value.ToString(CultureInfo.InvariantCulture) : "";
    }

    /// <summary>字数（排开时量宽度用）。</summary>
    public static int Digits(int value) => value >= 100 ? 3 : value >= 10 ? 2 : 1;

    /// <summary>
    /// time 所在那一拍有多少秒：前后两条节拍线的间距；第一条之前取第一拍，最后一条之后取最后一拍。不到两条线时 0。
    /// </summary>
    public static double BeatAt(IReadOnlyList<BeatLine> lines, double time)
    {
        if (lines.Count < 2)
        {
            return 0;
        }

        var k = BeatGrid.FirstAtOrAfter(lines, time) - 1; // 最后一条早于 time 的
        k = Math.Max(0, Math.Min(lines.Count - 2, k));
        return lines[k + 1].Time - lines[k].Time;
    }

    /// <summary>
    /// 每个音符的时值：到下一个音符（按开始时刻，同编辑器的间隔列）的间隔，一拍取间隔正中那一拍的线距
    /// （音符压在节拍线上时不会因为舍入误差取到前一拍）。最后一个音符没有下一个，是 0。
    /// </summary>
    public static int[] Compute(IReadOnlyList<double> times, IReadOnlyList<BeatLine> beats)
    {
        var values = new int[times.Count];
        for (var i = 0; i + 1 < times.Count; i++)
        {
            var gap = times[i + 1] - times[i];
            values[i] = Of(gap, BeatAt(beats, times[i] + (gap / 2)));
        }

        return values;
    }

    /// <summary>
    /// 太密时隔开写（视频里也是这样）：从第一个音符往后，和上一个写出来的数字挨得太近（两个数字各一半宽 + 留白）的不写。
    /// 从这一关开头排定，滚动中写哪几个不变、不闪。宽度都折成太鼓条上的秒数（像素 ÷ 滚动速度）。
    /// </summary>
    /// <returns>写出来的时值；不写的是 0。</returns>
    public static int[] Spread(IReadOnlyList<int> values, IReadOnlyList<double> times, double digitSeconds, double padSeconds)
    {
        var shown = new int[values.Count];
        var last = -1;
        for (var i = 0; i < values.Count && i < times.Count; i++)
        {
            if (values[i] == 0)
            {
                continue;
            }

            if (last >= 0)
            {
                var need = ((Digits(values[last]) + Digits(values[i])) / 2.0 * digitSeconds) + padSeconds;
                if (times[i] - times[last] < need)
                {
                    continue;
                }
            }

            shown[i] = values[i];
            last = i;
        }

        return shown;
    }
}

/// <summary>
/// 一关太鼓条上写出来的时值：换了音符、节拍线或滚动速度（数字宽度折成的秒数）时重算，平时每帧只查表。
/// </summary>
public sealed class NoteValueLabels
{
    private IReadOnlyList<PlannedNote>? _notes;
    private IReadOnlyList<BeatLine>? _beats;
    private int _count = -1;
    private double _digitSeconds = double.NaN;
    private double[] _times = Array.Empty<double>();
    private int[] _values = Array.Empty<int>();
    private int[] _shown = Array.Empty<int>();

    /// <param name="digitSeconds">一个数字的宽度折成太鼓条上的秒数。</param>
    /// <param name="padSeconds">两个数字之间至少留白多少秒。</param>
    public void Prepare(IReadOnlyList<PlannedNote> notes, IReadOnlyList<BeatLine> beats, double digitSeconds, double padSeconds)
    {
        var sameNotes = ReferenceEquals(notes, _notes) && notes.Count == _count && ReferenceEquals(beats, _beats);
        if (!sameNotes)
        {
            _notes = notes;
            _beats = beats;
            _count = notes.Count;
            _times = new double[notes.Count];
            for (var i = 0; i < notes.Count; i++)
            {
                _times[i] = notes[i].Time;
            }

            _values = NoteValues.Compute(_times, beats);
        }

        if (!sameNotes || Math.Abs(digitSeconds - _digitSeconds) > 1e-6)
        {
            _digitSeconds = digitSeconds;
            _shown = NoteValues.Spread(_values, _times, digitSeconds, padSeconds);
        }
    }

    /// <summary>第 i 个音符下方写的时值，0 表示不写。</summary>
    public int this[int i] => i >= 0 && i < _shown.Length ? _shown[i] : 0;
}
