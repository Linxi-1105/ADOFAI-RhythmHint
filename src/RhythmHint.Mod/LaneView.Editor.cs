using RhythmHint.Core;
using UnityEngine;

namespace RhythmHint;

/// <summary>
/// 手序编辑器按任意位置画音符和接收器（2026-12-14 用户：「这个按键的样式用原 mode 的样式，不要单独去做」）。
/// 和下落面板同一套画法：横条、圆形、箭头三种跟着设置（<see cref="Settings.BallNotes"/>、<see cref="Settings.ArrowNotes"/>），
/// 尺寸按编辑器的轨道宽缩放（unit = 轨道宽 ÷ 面板 4K 的轨道宽 68）。不读 <see cref="OverlayFrame"/>，按下、命中由编辑器自己给。
/// 编辑器的淡入淡出走 WindowSkin.Alpha，调用前要同步给 <see cref="Painter.Alpha"/>（见 EditorLayer 的 PainterAlpha）。
/// </summary>
internal static partial class LaneView
{
    /// <summary>面板 4K 时的轨道宽（1080p 像素）：编辑器的尺寸按它缩放。</summary>
    private const float PanelLaneWidth = 68f;

    internal static float EditorUnit(float laneWidth) => laneWidth / PanelLaneWidth;

    /// <summary>音符占的范围（中线在 y）：选中框、拖动时的落点都按它画。</summary>
    internal static Rect EditorNoteBounds(Settings s, float laneX, float laneWidth, float y)
    {
        var unit = EditorUnit(laneWidth);
        var cx = laneX + (laneWidth / 2);
        if (s.ArrowNotes)
        {
            var size = ArrowSize * unit * 0.87f; // 箭头本身约占纹理的 0.87
            return new Rect(cx - (size / 2), y - (size / 2), size, size);
        }

        if (s.BallNotes)
        {
            var r = BallRadius * unit;
            return new Rect(cx - r, y - r, r * 2, r * 2);
        }

        var inset = 6 * unit;
        var h = 16 * unit;
        return new Rect(laneX + inset, y - (h / 2), laneWidth - (inset * 2), h);
    }

    /// <summary>音符选中框的圆角：圆形、箭头是圆，横条是小圆角。</summary>
    internal static float EditorNoteRadius(Settings s, Rect bounds) => s.ArrowNotes || s.BallNotes ? bounds.width / 2 : 5;

    /// <summary>一个音符（中线在 y）；tail 是长按尾巴往上画多少像素（0 为不是长按）。</summary>
    internal static void EditorNote(Settings s, float laneX, float laneWidth, float y, int lane, int keys, Color color, float tail)
    {
        var unit = EditorUnit(laneWidth);
        var x = laneX + (laneWidth / 2);
        if (s.ArrowNotes)
        {
            var rim = ArrowRim * unit;
            if (tail > 0)
            {
                BallSkin.HoldBody(x, y, y - tail, ArrowHoldRadius * unit, color, rim);
            }

            NoteSprites.Arrow(new Vector2(x, y), ArrowSize * unit, color, rim, ArrowShape.Direction(keys, lane));
        }
        else if (s.BallNotes)
        {
            var r = BallRadius * unit;
            var rim = BallRim * unit;
            if (tail > 0)
            {
                BallSkin.HoldBody(x, y, y - tail, r, color, rim);
            }

            NoteSprites.Ball(new Vector2(x, y), r, color, rim);
        }
        else
        {
            var bar = EditorNoteBounds(s, laneX, laneWidth, y);
            if (tail > 0)
            {
                Painter.Rect(Painter.Span(bar.x + (bar.width * 0.25f), y, bar.width * 0.5f, tail), color.WithAlpha(0.6f), 3 * unit);
            }

            NoteSprites.Bar(bar, color, unit);
        }
    }

    /// <summary>判定线：一条细线串起各条轨道（和面板一样的颜色）。</summary>
    internal static void EditorJudgeLine(float x, float width, float hitY, float unit) =>
        Painter.Rect(new Rect(x, hitY - unit, width, 2 * unit), JudgeLine);

    /// <summary>
    /// 一条轨道的接收器（中心在 hitY）：pressed 是按下（同面板按下对应键：底色变亮、描边变白），
    /// flash 是 0–1 的闪光（刚按到这条轨道时，颜色 flashColor），label 是键名。横条样式的键名写在接收器下面，圆形、箭头写在里面。
    /// 接收器亮起只表示按下或命中；选中音符用的轨道另画 <see cref="EditorLaneMarker"/>，不染接收器
    /// （2026-12-14 用户：选中音符后这条轨道的接收器一直亮着，像卡键）。
    /// </summary>
    internal static void EditorReceptor(Settings s, float laneX, float laneWidth, float hitY, int lane, int keys, bool pressed, float flash, Color flashColor, string label)
    {
        var unit = EditorUnit(laneWidth);
        var c = new Vector2(laneX + (laneWidth / 2), hitY);
        var text = new Color(0.85f, 0.85f, 0.9f);
        if (s.ArrowNotes)
        {
            var size = ReceptorSize * unit;
            var rim = ReceptorRim * unit;
            var degrees = ArrowShape.Direction(keys, lane);
            NoteSprites.Receptor(c, size, NoteSprites.ArrowPart.Fill, pressed ? ReceptorFillLit : ReceptorFill, rim, degrees);
            NoteSprites.Receptor(c, size, NoteSprites.ArrowPart.Ring, pressed ? Color.white : ReceptorEdge, rim, degrees, 1 + (0.3f * flash));
            var r = size * 0.32f;
            Painter.FitText(new Rect(c.x - r, c.y - r, r * 2, r * 2), label, Mathf.RoundToInt(15 * unit), text, true);
        }
        else if (s.BallNotes)
        {
            var r = JudgeRadius * unit;
            BallSkin.Judge(c, r, BallRim * unit, pressed, flash, flashColor);
            Painter.FitText(new Rect(c.x - (r * 0.8f), c.y - (r * 0.8f), r * 1.6f, r * 1.6f), label, Mathf.RoundToInt(20 * unit), text, true);
        }
        else
        {
            var inset = OverlayLayout.BarReceptorInset * unit;
            var h = OverlayLayout.BarReceptorHeight * unit;
            var radius = 5 * unit;
            var rim = 2 * unit;
            var box = new Rect(laneX + inset, hitY - (h / 2), laneWidth - (inset * 2), h);
            Painter.Rect(box, pressed ? ReceptorFillLit : ReceptorFill, radius);
            Painter.Border(box, pressed ? Color.white : ReceptorEdge, rim, radius);
            if (flash > 0)
            {
                var grow = 5 * unit * flash;
                Painter.Border(new Rect(box.x - grow, box.y - grow, box.width + (2 * grow), box.height + (2 * grow)), flashColor.WithAlpha(flash), rim, radius + grow);
            }

            var size = Mathf.RoundToInt(OverlayLayout.BarLabelSize * unit);
            Painter.FitText(new Rect(box.x, box.yMax + (OverlayLayout.BarLabelGap * unit), box.width, size * 1.4f), label, size, text, true);
        }
    }

    /// <summary>
    /// 选中音符按的轨道：接收器（连同键名）下方一道短的圆角色条，颜色同音符。面板上没有这个记号，
    /// 不会被看成按下或命中（接收器本身不变）。
    /// </summary>
    internal static void EditorLaneMarker(Settings s, float laneX, float laneWidth, float hitY, Color color)
    {
        var unit = EditorUnit(laneWidth);
        var w = laneWidth * 0.36f;
        var h = Mathf.Max(2, 3 * unit);
        var y = hitY + EditorReceptorBelow(s, laneWidth) + (4 * unit);
        Painter.Rect(new Rect(laneX + ((laneWidth - w) / 2), y, w, h), color, h / 2);
    }

    /// <summary>接收器连同键名在判定线下面占多高（编辑器给它留地方）。</summary>
    internal static float EditorReceptorBelow(Settings s, float laneWidth)
    {
        var unit = EditorUnit(laneWidth);
        return s.ArrowNotes ? ReceptorSize * unit / 2
            : s.BallNotes ? JudgeRadius * unit
            : (OverlayLayout.BarReceptorHeight * unit / 2) + (OverlayLayout.BarLabelGap * unit) + (OverlayLayout.BarLabelSize * unit * 1.4f);
    }
}
