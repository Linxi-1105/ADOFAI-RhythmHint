using System;
using System.Linq;

namespace RhythmHint.Core;

/// <summary>
/// 控制栏进度条上的偏差曲线（第四版原型）：横轴歌曲时间、中线完美、上方偏快下方偏慢；淡色竖线是每一下，
/// 橙色是滑动平均，快慢及更差的打点，没打中砖的是上方的空心点，结尾之后是虚线，死亡处一条红线。
/// 一局只画一次成 RGBA 图（IMGUI 每帧画几千个小方块太慢），播放头、已播放部分由控制栏每帧叠上去。
/// 行从下往上排（Unity Texture2D.LoadRawTextureData 的顺序）。
/// </summary>
public static class ReplayTimelineImage
{
    /// <summary>纵轴满格是多少毫秒（再大的贴边画）。</summary>
    public const double Range = 40;

    /// <summary>曲线放大几倍画（滑动平均的值小，原样画几乎是平的）。</summary>
    public const double CurveGain = 3;

    /// <summary>
    /// 进度条从哪个歌曲时间画起：从检查点开始的一局（游戏死后按键从检查点重来、练习模式）从这一局第一下前 2 秒起，
    /// 免得前面一大段空白像是没录上（2026-12-09 用户看到前半截空着，以为回放坏了）；从头打的从 0 起。
    /// </summary>
    public static double StartOf(ReplayRecording recording) =>
        recording.StartFloor > 0 && recording.Hits.Count > 0 ? Math.Max(0, recording.Hits[0].T - 2) : 0;

    /// <summary>横轴从 start 到 length（歌曲时间，秒）。</summary>
    public static byte[] Render(ReplayAnalysis analysis, double length, int width, int height, double start = 0)
    {
        var image = new Canvas(width, height);
        if (length - start <= 0 || width < 4 || height < 8)
        {
            return image.Pixels;
        }

        var end = analysis.Recording.EndT > 0 ? analysis.Recording.EndT : analysis.Presses.LastOrDefault()?.T ?? 0;
        double X(double t) => Math.Max(0, Math.Min(width - 1, (t - start) / (length - start) * (width - 1)));
        var mid = (height - 1) / 2.0;
        var half = mid - (height * 0.08);
        double Y(double ms) => mid - (Math.Max(-Range, Math.Min(Range, ms)) / Range * half); // 偏快（负）在上；行从下往上，所以减
        var xEnd = X(end);
        var unit = height / 92.0;

        // 完美范围的浅色带、中线
        image.Rect(0, Y(17), xEnd, Y(-17), 255, 255, 255, 0.035);
        image.Rect(0, mid - unit, xEnd, mid + unit, 255, 255, 255, 0.14);

        // 每一下一根淡色竖线
        foreach (var press in analysis.Presses.Where(p => p.Advanced))
        {
            var x = X(press.T);
            var y = Y(press.Ms);
            image.Rect(x - (0.75 * unit), Math.Min(y, mid), x + (0.75 * unit), Math.Max(y, mid), 255, 255, 255, 0.1);
        }

        // 滑动平均
        var curve = analysis.Curve();
        for (var i = 1; i < curve.Count; i++)
        {
            image.Line(X(curve[i - 1].T), Y(curve[i - 1].Mean * CurveGain), X(curve[i].T), Y(curve[i].Mean * CurveGain), 1.3 * unit, 0xFF, 0x9B, 0x5C, 1);
        }

        // 快慢及更差的打点、没打中砖的空心点
        foreach (var press in analysis.Presses)
        {
            var x = X(press.T);
            if (press.Ghost)
            {
                image.Ring(x, height - (8 * unit), 3.4 * unit, 1.6 * unit, 255, 255, 255, 0.8);
            }
            else if (press.Severity >= 2)
            {
                var rgb = JudgmentRules.Rgb(press.Judgment);
                image.Dot(x, press.Ms < 0 ? height - (9 * unit) : 9 * unit, 4 * unit, (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb, 1);
            }
        }

        // 结尾之后：虚线；死在这里时一条红线
        for (var x = xEnd + (8 * unit); x < width; x += 12 * unit)
        {
            image.Rect(x, mid - unit, Math.Min(width - 1, x + (5 * unit)), mid + unit, 255, 255, 255, 0.14);
        }

        if (analysis.Recording.Result.StartsWith("died", StringComparison.Ordinal))
        {
            image.Rect(xEnd - (2 * unit), 6 * unit, xEnd + (2 * unit), height - (6 * unit), 0xFF, 0x2A, 0x2A, 1);
        }

        return image.Pixels;
    }

    /// <summary>纵轴：偏差（毫秒）在图上的行（从下往上数，0 是最底下一行）。控制栏叠播放头、放大图用同一个比例。</summary>
    public static double Row(double ms, int height)
    {
        var mid = (height - 1) / 2.0;
        return mid - (Math.Max(-Range, Math.Min(Range, ms)) / Range * (mid - (height * 0.08)));
    }

    /// <summary>直的 alpha 混合画布（颜色不预乘）。</summary>
    private sealed class Canvas
    {
        private readonly int _w;
        private readonly int _h;

        public Canvas(int width, int height)
        {
            _w = width;
            _h = height;
            Pixels = new byte[Math.Max(0, width * height * 4)];
        }

        public byte[] Pixels { get; }

        public void Rect(double x0, double y0, double x1, double y1, byte r, byte g, byte b, double a)
        {
            var left = Math.Min(x0, x1);
            var right = Math.Max(x0, x1);
            var bottom = Math.Min(y0, y1);
            var top = Math.Max(y0, y1);
            for (var y = (int)Math.Floor(bottom); y <= (int)Math.Ceiling(top); y++)
            {
                var cy = Coverage(y, bottom, top);
                for (var x = (int)Math.Floor(left); x <= (int)Math.Ceiling(right); x++)
                {
                    Blend(x, y, r, g, b, a * cy * Coverage(x, left, right));
                }
            }
        }

        public void Dot(double cx, double cy, double radius, byte r, byte g, byte b, double a)
        {
            for (var y = (int)(cy - radius - 1); y <= (int)(cy + radius + 1); y++)
            {
                for (var x = (int)(cx - radius - 1); x <= (int)(cx + radius + 1); x++)
                {
                    var d = Math.Sqrt(((x - cx) * (x - cx)) + ((y - cy) * (y - cy)));
                    Blend(x, y, r, g, b, a * Math.Max(0, Math.Min(1, radius + 0.5 - d)));
                }
            }
        }

        public void Ring(double cx, double cy, double radius, double thickness, byte r, byte g, byte b, double a)
        {
            for (var y = (int)(cy - radius - thickness); y <= (int)(cy + radius + thickness); y++)
            {
                for (var x = (int)(cx - radius - thickness); x <= (int)(cx + radius + thickness); x++)
                {
                    var d = Math.Abs(Math.Sqrt(((x - cx) * (x - cx)) + ((y - cy) * (y - cy))) - radius);
                    Blend(x, y, r, g, b, a * Math.Max(0, Math.Min(1, (thickness / 2) + 0.5 - d)));
                }
            }
        }

        public void Line(double x0, double y0, double x1, double y1, double radius, byte r, byte g, byte b, double a)
        {
            var steps = Math.Max(1, (int)Math.Ceiling(Math.Max(Math.Abs(x1 - x0), Math.Abs(y1 - y0)) / Math.Max(0.5, radius * 0.5)));
            for (var i = 0; i <= steps; i++)
            {
                var t = i / (double)steps;
                Dot(x0 + ((x1 - x0) * t), y0 + ((y1 - y0) * t), radius, r, g, b, a);
            }
        }

        /// <summary>像素 [p, p+1) 被区间 [lo, hi] 盖住多少（抗锯齿边缘）。</summary>
        private static double Coverage(int p, double lo, double hi) => Math.Max(0, Math.Min(p + 1, hi + 0.5) - Math.Max(p, lo - 0.5));

        private void Blend(int x, int y, byte r, byte g, byte b, double a)
        {
            if (x < 0 || y < 0 || x >= _w || y >= _h || a <= 0)
            {
                return;
            }

            a = Math.Min(1, a);
            var i = ((y * _w) + x) * 4;
            var da = Pixels[i + 3] / 255.0;
            var oa = a + (da * (1 - a));
            if (oa <= 0)
            {
                return;
            }

            Pixels[i] = (byte)Math.Round(((r * a) + (Pixels[i] * da * (1 - a))) / oa);
            Pixels[i + 1] = (byte)Math.Round(((g * a) + (Pixels[i + 1] * da * (1 - a))) / oa);
            Pixels[i + 2] = (byte)Math.Round(((b * a) + (Pixels[i + 2] * da * (1 - a))) / oa);
            Pixels[i + 3] = (byte)Math.Round(oa * 255);
        }
    }
}
