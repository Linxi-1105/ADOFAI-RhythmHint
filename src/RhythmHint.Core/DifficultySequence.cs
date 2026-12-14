using System;
using System.Collections.Generic;
using System.Linq;

namespace RhythmHint.Core;

/// <summary>追加短时按键负荷、成串速度、节奏可预测性和音型重复度，顺序对应嵌入的模型。</summary>
internal static class DifficultySequence
{
    internal static readonly string[] Extra = {
        "span20_4", "span20_8", "span20_16", "span20_32",
        "load30_80", "load30_130", "load30_300", "load30_500",
        "cond_1", "cond_2", "cond_4", "reg_8", "same8_4", "same8_8", "change8_1",
        "width_25", "width_40", "order_40", "width_65",
        "read2q0_2", "read2q0_4", "read4q0_2", "read4q0_4"
    };

    public static double[]? Measure(double[] t, DifficultyFeatures original)
    {
        // 已按关卡音高换算、排好序。小于 20 个点不在校准范围内，沿用旧模型。
        if (t.Length < 20 || !Finite(t[0]) || !Finite(t[t.Length - 1]) ||
            !(t[t.Length - 1] > t[0]) || t[t.Length - 1] - t[0] >= 1099511627776.0)
        {
            return null;
        }

        var f = new List<double>(38);
        f.AddRange(original.Values);
        // 同样的总密度，短串爆发和长串持续的难度不同。
        foreach (int count in new[] { 4, 8, 16, 32 })
        {
            int k = Math.Min(t.Length - 1, count);
            var rates = new double[t.Length - k];
            for (int i = 0; i < rates.Length; i++) rates[i] = k / (t[i + k] - t[i] + 0.03);
            f.Add(LogTop(rates, 20));
        }
        foreach (int ms in new[] { 80, 130, 300, 500 })
        {
            var loads = new double[t.Length];
            for (int i = 0, j = 0; i < t.Length; i++)
            {
                while (j < t.Length && t[j] <= t[i] + ms / 1000.0) j++;
                loads[i] = j - i;
            }
            f.Add(LogTop(loads, 30));
        }
        // H(ABCD)-H(ABC) 近似已知前三个间隔后，下一个间隔有多难猜。
        foreach (int k in new[] { 1, 2, 4, 8 })
        {
            var gap = new double[t.Length - k];
            for (int i = 0; i < gap.Length; i++) gap[i] = Math.Max(.001, (t[i + k] - t[i]) / k);
            var q = Bins(gap, 4, .007);
            if (k < 8)
            {
                f.Add(Entropy(q, 4) - Entropy(q, 3));
                continue;
            }
            f.Add(Entropy(q, 2) - Entropy(q, 1));
            foreach (int lag in new[] { 4, 8 })
            {
                int same = 0;
                for (int j = lag; j < q.Length; j++) if (q[j] == q[j - lag]) same++;
                f.Add((double)same / (q.Length - lag));
            }
            double change = 0;
            for (int i = 8; i < gap.Length; i++)
                change += Math.Min(1, Math.Abs(Math.Log(gap[i] / gap[i - 8]))) / (gap[i] + gap[i - 8] + .035);
            f.Add(Math.Log(1 + change / (gap.Length - 8)));
        }
        // 三种成串间隔分别统计，避免只靠一个固定分界来区分伪多押和轮指。
        foreach (int ms in new[] { 25, 40, 65 })
        {
            var widths = new List<double>();
            var steps = new List<double>();
            int start = 0;
            for (int j = 1; j < t.Length; j++)
            {
                if (t[j] - t[j - 1] < ms / 1000.0) continue;
                widths.Add(j - start);
                steps.Add(t[j] - t[start]);
                start = j;
            }
            widths.Add(t.Length - start);
            f.Add(LogTop(widths.ToArray(), 25));
            if (ms == 40) f.Add(Math.Log(1 + Words(Bins(steps.ToArray(), 4, .01), 3).Distinct().Count()));
        }
        var intervals = new double[t.Length - 1];
        for (int i = 0; i < intervals.Length; i++) intervals[i] = t[i + 1] - t[i];
        foreach (int resolution in new[] { 2, 4 })
        {
            int[] q = Bins(intervals, resolution, .008);
            foreach (int size in new[] { 2, 4 }) f.Add(Novelty(t, Words(q, size)));
        }
        if (f.Count != 15 + Extra.Length || !f.All(Finite)) return null;
        return f.ToArray();
    }

    private static bool Finite(double x) => !double.IsNaN(x) && !double.IsInfinity(x);
    private static int[] Bins(double[] dt, int resolution, double min)
    {
        var q = new int[dt.Length];
        for (int i = 0; i < q.Length; i++)
            q[i] = (int)Math.Round(Math.Log(Math.Max(min, Math.Min(dt[i], 1))) / Math.Log(2) * resolution) + 32;
        return q;
    }

    private static int[] Words(int[] q, int size)
    {
        var words = new int[Math.Max(0, q.Length - size + 1)];
        for (int i = 0; i < words.Length; i++)
            for (int j = 0; j < size; j++) words[i] = words[i] * 64 + q[i + j];
        return words;
    }

    private static double Entropy(int[] q, int size)
    {
        int[] words = Words(q, size);
        var counts = new Dictionary<int, int>();
        foreach (int word in words) counts[word] = counts.TryGetValue(word, out int v) ? v + 1 : 1;
        double h = 0;
        foreach (int n in counts.Values)
        {
            double p = (double)n / words.Length;
            h -= p * Math.Log(p);
        }
        return h;
    }

    // 同一音型再次出现得越快，权重越小。首次出现或距上次至少五秒给满权重。
    private static double Novelty(double[] t, int[] words)
    {
        var last = new Dictionary<int, double>();
        var prefix = new double[words.Length + 1];
        var score = new double[words.Length];
        for (int i = 0; i < words.Length; i++)
        {
            double dt = last.TryGetValue(words[i], out double before) ? t[i] - before : 5;
            prefix[i + 1] = prefix[i] + Math.Min(1, Math.Log(1 + 4 * dt) / Math.Log(21));
            last[words[i]] = t[i];
        }
        for (int i = 0, j = 0; i < words.Length; i++)
        {
            while (j < words.Length && t[j] < t[i] + 4) j++;
            score[i] = (prefix[j] - prefix[i]) / 4;
        }
        return LogTop(score, 50);
    }

    private static double LogTop(double[] values, int k)
    {
        // 只保留最大的 k 项，不把整首谱的窗口全部排序。k 最大为 50。
        int m = Math.Min(k, values.Length);
        Array.Sort(values, 0, m);
        for (int i = m; i < values.Length; i++)
        {
            var value = values[i];
            if (value <= values[0])
            {
                continue;
            }

            int j = 1;
            while (j < m && value > values[j])
            {
                values[j - 1] = values[j];
                j++;
            }

            values[j - 1] = value;
        }

        double sum = 0;
        for (int i = m - 1; i >= 0; i--)
        {
            sum += values[i];
        }

        return Math.Log(1 + sum / m);
    }
}
