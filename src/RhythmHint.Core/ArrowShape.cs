using System;

namespace RhythmHint.Core;

/// <summary>
/// 箭头式音符（2026-12-08 用户：除了横条和圆形另做一个箭头式皮肤）的方向和外形，不引用 Unity，Mod 按它烘纹理。
/// 方向（2026-12-08 用户同意）：4K ← ↓ ↑ →；6K ← ↖ ↓ ↑ ↗ →；8K 每只手一套 ← ↓ ↑ →。其他键数按 4 个一组重复。
/// 外形（2026-12-09 改）：第一版是三角形宽头加细杆、翼尖是尖的，用户转达资深 4K 玩家的意见「太锐了不合适」，并给了一套 Malody 4K 皮肤作参考。
/// 现在按那套皮肤的比例自己画（不用它的图片）：两条和杆一样粗的臂在尖端合成 90°，臂的末端是圆头，杆底倒圆角，臂和杆之间留一道带小圆角的缺口。
/// </summary>
public static class ArrowShape
{
    private static readonly int[] Four = { 270, 180, 0, 90 };
    private static readonly int[] Six = { 270, 315, 180, 0, 45, 90 };

    /// <summary>
    /// 第 lane 条轨道的箭头指向，单位度：0 朝上、90 朝右、180 朝下、270 朝左（顺时针，和屏幕上看到的一致）。
    /// 换键数的过渡途中音符的轨道号可能超出键数，这时照 4 个一组重复，不出错。
    /// </summary>
    public static int Direction(int keys, int lane) =>
        keys == 6 && lane is >= 0 and < 6 ? Six[lane] : Four[((lane % 4) + 4) % 4];

    // 朝上的箭头，坐标在 [-1, 1]，y 朝上。比例量自参考皮肤：臂和杆一样粗（占外接正方形边长约三成），翼展 ±0.875，尖到杆底 0.86 到 -0.84
    private const double Thickness = 0.61;    // 臂、杆的粗细
    private const double Tip = 0.86;          // 尖端的 y
    private const double ArmLength = 1.11;    // 臂中线从尖端起的长度，末端是半圆
    private const double StemHalfWidth = 0.305;
    private const double StemTop = 0.3;       // 杆的上端藏在头部里面
    private const double StemBottom = -0.84;
    private const double StemCorner = 0.18;   // 杆底的圆角
    private const double TipRounding = 0.05;  // 尖端略倒圆
    private const double NotchRounding = 0.06; // 臂和杆之间缺口的圆角

    private static readonly double Diagonal = Math.Sqrt(0.5);

    /// <summary>
    /// 点 (x, y) 到箭头边的有符号距离（单位同外形坐标，[-1, 1]）：里面为正、外面为负。
    /// x 朝右、y 朝下（纹理按屏幕坐标烘），degrees 是 <see cref="Direction"/> 给的指向。
    /// </summary>
    public static double Distance(double x, double y, int degrees)
    {
        // 屏幕坐标转回「朝上」的外形坐标：先把 y 翻成朝上，再按指向反着转回去
        var a = degrees * Math.PI / 180;
        var sx = x;
        var sy = -y;
        var px = (sx * Math.Cos(a)) - (sy * Math.Sin(a));
        var py = (sx * Math.Sin(a)) + (sy * Math.Cos(a));
        return Upward(px, py);
    }

    /// <summary>朝上的箭头：两条臂（圆头粗线段）并上杆（圆角矩形），缺口倒圆；再用尖端的 90° 楔形裁掉臂起点的圆头，尖端略倒圆。</summary>
    private static double Upward(double px, double py)
    {
        var r = Thickness / 2;
        var startX = r * Diagonal;
        var startY = Tip - (r * Diagonal);
        var endX = startX - (ArmLength * Diagonal);
        var endY = startY - (ArmLength * Diagonal);
        var arms = Math.Max(
            Capsule(px, py, startX, startY, endX, endY, r),
            Capsule(px, py, -startX, startY, -endX, endY, r));
        var stem = RoundedBox(px, py - ((StemTop + StemBottom) / 2), StemHalfWidth, (StemTop - StemBottom) / 2, StemCorner);
        var body = -SmoothMin(-arms, -stem, NotchRounding);
        var wedge = (Tip - Math.Abs(px) - py) * Diagonal;
        return SmoothMin(body, wedge, TipRounding);
    }

    /// <summary>圆头线段：到线段 a–b 的距离比 r 小多少（里面为正）。</summary>
    private static double Capsule(double px, double py, double ax, double ay, double bx, double by, double r)
    {
        var dx = bx - ax;
        var dy = by - ay;
        var t = Math.Max(0, Math.Min(1, (((px - ax) * dx) + ((py - ay) * dy)) / ((dx * dx) + (dy * dy))));
        var ex = px - ax - (t * dx);
        var ey = py - ay - (t * dy);
        return r - Math.Sqrt((ex * ex) + (ey * ey));
    }

    /// <summary>以原点为中心、半宽 hx、半高 hy、圆角 corner 的矩形（里面为正）。</summary>
    private static double RoundedBox(double px, double py, double hx, double hy, double corner)
    {
        var qx = Math.Abs(px) - hx + corner;
        var qy = Math.Abs(py) - hy + corner;
        var outside = Math.Sqrt((Math.Max(qx, 0) * Math.Max(qx, 0)) + (Math.Max(qy, 0) * Math.Max(qy, 0)));
        return corner - outside - Math.Min(Math.Max(qx, qy), 0);
    }

    /// <summary>带圆角的取小（多项式平滑）：两条边相交处按 k 倒圆。</summary>
    private static double SmoothMin(double a, double b, double k)
    {
        var h = Math.Max(0, Math.Min(1, 0.5 + (0.5 * (b - a) / k)));
        return b + ((a - b) * h) - (k * h * (1 - h));
    }
}
