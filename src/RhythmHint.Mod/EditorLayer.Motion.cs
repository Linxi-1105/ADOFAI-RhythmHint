using System;
using System.Collections.Generic;
using RhythmHint.Core;
using UnityEngine;
using static RhythmHint.WindowSkin;

namespace RhythmHint;

/// <summary>
/// 编辑器的动效（2026-12-14 用户看录屏后：「动效不太合适……不要单纯用向上弹出的动画，多用一些合适的高级的动画」）。
/// 做法：
/// - 开关：一道主色的光带领着深色幕布从右往左扫过（和回放的加载过渡同一种手法），幕布扫过的地方才露出编辑器；关上时幕布带着光带往左收回。
/// - 每一页分批搭起来：先是骨架和背景，再是内容，最后是颜色和光；列表一行行从侧面滑进来，标题从左往右擦出来，数字往上数，
///   封面由大到正常、由淡到实。到位都是先快后慢（四次方缓出），不回弹。
/// - 换页时留一个不动的锚点：曲库的封面飞到编辑页顶栏的小封面，返回时飞回去。
/// - 音符换键时键从原来的轨道滑到新轨道，选中时外面扩一圈光。
/// 界面动效设为「精简」（Motion.Reduced）时去掉位移、缩放和飞行，只留很短的淡入淡出。
/// </summary>
internal sealed partial class EditorLayer
{
    /// <summary>幕布扫过用多久（秒）。</summary>
    private const float CurtainIn = 0.46f;

    private const float CurtainOut = 0.3f;

    private float _openedAt = -10;   // 开始打开的时间（幕布扫进来）
    private float _closedAt = -10;   // 开始关上的时间（幕布收回去）
    private float _pageAt = -10;     // 这一页开始搭的时间

    // 换页时飞的封面：贴图（没有时用颜色画）、颜色、起点、开始时间、是飞进编辑页还是飞回曲库
    private Texture2D? _flightTexture;
    private Color _flightHue;
    private Rect _flightFrom;
    private float _flightAt = -10;
    private bool _flightToEdit;

    // 音符换键的滑动：音符 Id → 原来的键和开始时间
    private readonly Dictionary<int, (IReadOnlyList<LanePress> From, float At)> _laneMoves = new();
    private int _rippleNote = -1;
    private float _rippleAt = -10;

    private static float Now => Time.unscaledTime;

    /// <summary>四次方缓出：一开始快，越来越慢地停住（不回弹）。</summary>
    private static float OutQuart(float t) => 1 - Mathf.Pow(1 - Mathf.Clamp01(t), 4);

    private static float OutExpo(float t) => t >= 1 ? 1 : 1 - Mathf.Pow(2, -10 * Mathf.Clamp01(t));

    private static float InOutCubic(float t)
    {
        t = Mathf.Clamp01(t);
        return t < 0.5f ? 4 * t * t * t : 1 - (Mathf.Pow((-2 * t) + 2, 3) / 2);
    }

    private static float InCubic(float t) => Mathf.Pow(Mathf.Clamp01(t), 3);

    /// <summary>
    /// 从 since 起过了 delay 秒开始、duration 秒走完的进度（0–1，没缓动）。精简动效时不等、0.12 秒走完。
    /// </summary>
    private static float Phase(float since, float delay, float duration)
    {
        var elapsed = Now - since;
        return Motion.Reduced ? Mathf.Clamp01(elapsed / 0.12f) : Mathf.Clamp01((elapsed - delay) / duration);
    }

    /// <summary>这一页第 order 批内容的进度（缓出后）：批与批之间差 stagger 秒。</summary>
    private static float Build(float since, float delay, float duration = 0.5f) => OutQuart(Phase(since, delay, duration));

    /// <summary>
    /// 把一块内容挪开 (dx, dy)、乘上透明度后画（分批搭建时用）：用一个大的 GUI 组平移坐标，鼠标跟着一起算。
    /// </summary>
    private void Shifted(float dx, float dy, float alpha, Action draw)
    {
        if (alpha <= 0.002f)
        {
            return;
        }

        dx = Motion.Move(dx);
        dy = Motion.Move(dy);
        var saved = Alpha;
        Alpha = saved * alpha;
        var clip = _ui.Clip;
        if (Mathf.Abs(dx) < 0.01f && Mathf.Abs(dy) < 0.01f)
        {
            draw();
        }
        else
        {
            GUI.BeginGroup(new Rect(dx, dy, _width - dx + 4000, _height - dy + 4000));
            _ui.Clip = new Rect(clip.x - dx, clip.y - dy, clip.width, clip.height);
            try
            {
                draw();
            }
            finally
            {
                _ui.Clip = clip;
                GUI.EndGroup();
            }
        }

        Alpha = saved;
    }

    /// <summary>从左往右擦出来的一行字（标题）：progress 是露出来的比例，擦的前沿带一道淡光。</summary>
    private static void Wipe(Rect r, string text, int size, Color color, Face face, float progress, bool bold = false)
    {
        if (progress <= 0)
        {
            return;
        }

        if (progress >= 1 || Motion.Reduced)
        {
            Label(r, text, size, color, face, bold);
            return;
        }

        var shown = r.width * progress;
        GUI.BeginGroup(new Rect(r.x, r.y - 8, shown, r.height + 16));
        Label(new Rect(0, 8, r.width, r.height), text, size, color, face, bold);
        GUI.EndGroup();
        Glow(new Rect(r.x + shown - 26, r.y - 10, 52, r.height + 20), With(Color.white, 0.18f * (1 - progress)));
    }

    /// <summary>
    /// 幕布：编辑器露出来的范围（窗口坐标）。打开时左边沿从右往左扫到 0；关上时右边沿从右往左收回到 0。
    /// 返回 null 表示整屏都露出来（不用裁）。
    /// </summary>
    private Rect? CurtainClip()
    {
        if (Motion.Reduced)
        {
            return null;
        }

        if (_visible)
        {
            var c = OutQuart(Mathf.Clamp01((Now - _openedAt) / CurtainIn));
            return c >= 1 ? null : new Rect(_width * (1 - c), 0, _width * c, _height);
        }

        var k = InCubic(Mathf.Clamp01((Now - _closedAt) / CurtainOut));
        return new Rect(0, 0, _width * (1 - k), _height);
    }

    /// <summary>编辑器还要不要画：开着，或者幕布还在收回（精简动效时淡出）。</summary>
    private bool Showing => _visible || Now - _closedAt < (Motion.Reduced ? 0.12f : CurtainOut);

    /// <summary>整个编辑器的透明度：精简动效时代替幕布做淡入淡出，平时为 1。</summary>
    private float Presence => !Motion.Reduced ? 1
        : _visible ? Mathf.Clamp01((Now - _openedAt) / 0.12f)
        : 1 - Mathf.Clamp01((Now - _closedAt) / 0.12f);

    /// <summary>幕布的前沿：一道亮线、往幕布里拖出一片主色的渐变、外面一圈柔光。</summary>
    private void CurtainEdge(Rect? clip)
    {
        if (clip is not { } r || r.width <= 0)
        {
            return;
        }

        var opening = _visible;
        var x = opening ? r.x : r.xMax;
        var hue = Accent;
        Glow(new Rect(x - 90, -60, 180, _height + 120), With(hue, 0.4f));
        if (opening)
        {
            Gradient(new Rect(x, 0, 260, _height), With(hue, 0.3f), With(hue, 0f), 0);
        }
        else
        {
            var saved = GUI.matrix;
            GUIUtility.ScaleAroundPivot(new Vector2(-1, 1), new Vector2(x, _height / 2));
            Gradient(new Rect(x, 0, 260, _height), With(hue, 0.3f), With(hue, 0f), 0);
            GUI.matrix = saved;
        }

        Fill(new Rect(x - 2, 0, 4, _height), Color.Lerp(hue, Color.white, 0.45f));
    }

    /// <summary>换到编辑页：封面从 from（曲库大封面、载入时的封面）飞到顶栏的小封面。from 为空时不飞。</summary>
    private void FlyToEdit(Rect? from, LibraryLevel? level, Color hue)
    {
        _pageAt = Mathf.Max(_pageAt, Now); // 刚打开时等幕布扫过一段再搭
        if (from is not { } r || Motion.Reduced)
        {
            _flightAt = -10;
            return;
        }

        _flightFrom = r;
        _flightTexture = level?.Cover;
        _flightHue = hue;
        _flightAt = Now;
        _flightToEdit = true;
    }

    /// <summary>编辑页顶栏小封面的位置（飞行的终点、返回曲库时的起点）。</summary>
    private static Rect EditThumb => new(Margin + 56, HeaderTop + 4, 44, 44);

    /// <summary>封面还在飞：飞到哪了（0–1，缓入缓出）；不在飞为 -1。</summary>
    private float Flight => _flightAt < 0 ? -1 : Now - _flightAt > 0.55f ? -1 : InOutCubic((Now - _flightAt) / 0.55f);

    /// <summary>画飞行中的封面（最上层）：位置、大小、圆角一起从起点变到终点，途中带一点阴影。</summary>
    private void DrawFlight(Rect heroTarget)
    {
        var p = Flight;
        if (p < 0)
        {
            return;
        }

        var from = _flightToEdit ? _flightFrom : EditThumb;
        var to = _flightToEdit ? EditThumb : heroTarget;
        var r = new Rect(Mathf.Lerp(from.x, to.x, p), Mathf.Lerp(from.y, to.y, p), Mathf.Lerp(from.width, to.width, p), Mathf.Lerp(from.height, to.height, p));
        var radius = Mathf.Lerp(_flightToEdit ? 24 : 10, _flightToEdit ? 10 : 24, p);
        CoverArt(r, _flightTexture, _flightHue, null, radius);
    }

    /// <summary>
    /// 封面（示意页 v2 的 .cover）：圆角卡片，试听图铺满；没有试听图时照示意页的生成封面画——深底上左上一团这一关的颜色、右下一团偏紫的颜色，
    /// 中间一条发白光的轨道（前 160 块砖），起点一红一蓝两颗星球。上面一层左上亮、往下淡的光泽，四周压暗一点，一圈细亮边（内发光）。
    /// 不画投影（2026-12-14 用户：不要加阴影）。曲库大封面、飞行、编辑页顶栏的小封面共用。
    /// </summary>
    private static void CoverArt(Rect r, Texture2D? texture, Color hue, IReadOnlyList<(float X, float Y)>? points, float radius)
    {
        if (texture != null)
        {
            Fill(r, Base, radius);
            GUI.DrawTexture(r, texture, ScaleMode.StretchToFill, true, 0, Fade(Color.white), 0, radius);
        }
        else
        {
            // 两种颜色的渐变都用带圆角的贴图画（柔光贴图画不了圆角，裁在方框里四角会漏色）
            Color.RGBToHSV(hue, out var h, out var s, out var v);
            var second = Color.HSVToRGB((h + 0.82f) % 1, Mathf.Clamp01(s * 0.9f), Mathf.Clamp01(v * 0.75f));
            Fill(r, new Color(0.043f, 0.039f, 0.071f), radius); // 示意页的 #0b0a12
            Gradient(r, With(hue, 0.85f), With(second, 0.55f), radius);
            FadeUp(new Rect(r.x, r.y + (r.height * 0.35f), r.width, r.height * 0.65f), With(second, 0.6f), radius);
            if (points != null && points.Count > 1 && Repaint && r.width >= 80)
            {
                Track(r, points);
            }
        }

        // 光泽：左上亮、往下淡（示意页 .gloss，160° 的白色渐变）
        if (Repaint && r.width >= 24)
        {
            var matrix = GUI.matrix;
            var top = new Rect(r.x, r.y, r.width, r.height * 0.55f);
            GUIUtility.ScaleAroundPivot(new Vector2(1, -1), top.center);
            FadeUp(top, With(Color.white, 0.14f), radius);
            GUI.matrix = matrix;
            FadeUp(new Rect(r.x, r.y + (r.height * 0.5f), r.width, r.height * 0.5f), With(Color.black, 0.3f), radius);
        }

        Stroke(r, With(Color.white, 0.1f), 1, radius);
    }

    /// <summary>生成封面上的轨道：一串紧挨着的白点连成发光的线，起点一颗红星球、下一块一颗蓝星球（示意页 drawArt）。</summary>
    private static void Track(Rect r, IReadOnlyList<(float X, float Y)> points)
    {
        float minX = float.MaxValue, minY = float.MaxValue, maxX = float.MinValue, maxY = float.MinValue;
        foreach (var (px, py) in points)
        {
            minX = Mathf.Min(minX, px);
            maxX = Mathf.Max(maxX, px);
            minY = Mathf.Min(minY, py);
            maxY = Mathf.Max(maxY, py);
        }

        var scale = Mathf.Min((r.width * 0.74f) / Mathf.Max(1, maxX - minX), (r.height * 0.7f) / Mathf.Max(1, maxY - minY));
        scale = Mathf.Min(scale, r.width / 7);
        var ox = r.center.x - (((minX + maxX) / 2) * scale);
        var oy = r.center.y + (((minY + maxY) / 2) * scale);
        Vector2 At(int i) => new(ox + (points[i].X * scale), oy - (points[i].Y * scale));
        var thick = Mathf.Clamp(scale * 0.3f, 2.5f, 12);
        var step = Mathf.Max(1.5f, thick * 0.7f);
        var line = With(new Color(1f, 0.98f, 0.94f), 0.95f);
        for (var i = 1; i < points.Count; i++)
        {
            var a = At(i - 1);
            var b = At(i);
            var n = Mathf.Max(1, Mathf.CeilToInt(Vector2.Distance(a, b) / step));
            for (var k = 0; k < n; k++)
            {
                Circle(Vector2.Lerp(a, b, k / (float)n), thick, line);
            }
        }

        Glow(new Rect(r.x + (r.width * 0.1f), r.y + (r.height * 0.1f), r.width * 0.8f, r.height * 0.8f), With(Color.white, 0.08f));
        var start = At(0);
        var next = At(1);
        var planet = thick * 1.7f;
        Glow(new Rect(start.x - (planet * 3), start.y - (planet * 3), planet * 6, planet * 6), With(new Color(1, 0.3f, 0.3f), 0.6f));
        Circle(start, planet, new Color(1, 0.3f, 0.3f));
        Circle(next, planet, new Color(0.3f, 0.55f, 1));
        Stroke(new Rect(start.x - (planet * 2.6f), start.y - (planet * 2.6f), planet * 5.2f, planet * 5.2f), With(Color.white, 0.18f), 1.5f, planet * 2.6f);
    }

    /// <summary>
    /// 曲库的背景（示意页 v2 的 .bgart）：这一关模糊的试听图铺满整个窗口（往外多铺一圈，边上不露底），压暗到六成亮；
    /// 没有试听图时用这一关的颜色铺两团很大的柔光（左上这一关的颜色、右下偏紫）。左右连成一片，明暗交给 <see cref="BackdropShade"/>。
    /// 换关卡时上一张淡出、这一张淡入（alpha）。
    /// </summary>
    private void Backdrop(Rect whole, LibraryLevel? level, Color hue, float alpha)
    {
        if (alpha <= 0.002f)
        {
            return;
        }

        var saved = Alpha;
        Alpha = saved * alpha;
        var area = new Rect(whole.x - 80, whole.y - 80, whole.width + 160, whole.height + 160);
        if (level?.Blur is { } blur)
        {
            GUI.DrawTexture(area, blur, ScaleMode.ScaleAndCrop, true, 0, Fade(new Color(0.62f, 0.62f, 0.62f)), 0, 0);
        }
        else
        {
            Color.RGBToHSV(hue, out var h, out var s, out var v);
            var second = Color.HSVToRGB((h + 0.82f) % 1, Mathf.Clamp01(s * 0.9f), Mathf.Clamp01(v * 0.8f));
            Glow(new Rect(area.x - (area.width * 0.3f), area.y - (area.height * 0.35f), area.width * 1.1f, area.height * 1.2f), With(hue, 0.55f));
            Glow(new Rect(area.x + (area.width * 0.35f), area.y + (area.height * 0.2f), area.width * 1f, area.height * 1.2f), With(second, 0.45f));
        }

        Alpha = saved;
    }

    /// <summary>
    /// 背景上的压暗（示意页 .bgshade）：从左到右 96%、86%（三成处）、35%（六成处）、55%（最右）的底色，底部三成再往下压到 85%。
    /// 每段的两端都正好是这些值（见 <see cref="Ramp"/>），段与段接得上，中间没有硬线（2026-12-14 用户：中间一条很硬的分界线）。
    /// </summary>
    private static void BackdropShade(Rect whole)
    {
        var w = whole.width;
        Ramp(new Rect(whole.x, whole.y, w * 0.32f, whole.height), 0.96f, 0.86f);
        Ramp(new Rect(whole.x + (w * 0.32f), whole.y, w * 0.3f, whole.height), 0.86f, 0.35f);
        Ramp(new Rect(whole.x + (w * 0.62f), whole.y, w * 0.38f, whole.height), 0.35f, 0.55f);
        FadeUp(new Rect(whole.x, whole.y + (whole.height * 0.7f), w, whole.height * 0.3f), With(Base, 0.85f));
    }

    /// <summary>
    /// 一段横向的底色渐变，左端不透明度 from、右端 to（两端都准）。WindowSkin.Gradient 是「先铺 right、再叠一层往右淡出的 left」：
    /// 叠上去后左端是 c + to·(1−c)，取 c = (from − to) / (1 − to) 正好等于 from。往右变暗的段左右翻过来画。
    /// </summary>
    private static void Ramp(Rect r, float from, float to)
    {
        var flip = to > from;
        var (high, low) = flip ? (to, from) : (from, to);
        var c = (high - low) / Mathf.Max(0.0001f, 1 - low);
        var matrix = GUI.matrix;
        if (flip)
        {
            GUIUtility.ScaleAroundPivot(new Vector2(-1, 1), r.center);
        }

        Gradient(r, With(Base, c), With(Base, low), 0);
        GUI.matrix = matrix;
    }

    /// <summary>记下这次编辑前每个音符的键（换键后从原来的轨道滑过去）。</summary>
    private void RememberLanes(EditDocument doc, EditChange change)
    {
        foreach (var id in change.Keys)
        {
            _laneMoves[id] = (doc.Notes[id].Lanes, Now);
        }
    }

    /// <summary>音符第 index 个键现在画在哪条轨道上（可能在两条轨道之间，正在滑）。</summary>
    private float LaneOf(EditNote note, int index, float lane)
    {
        if (Motion.Reduced || !_laneMoves.TryGetValue(note.Id, out var move))
        {
            return lane;
        }

        var p = OutQuart((Now - move.At) / 0.22f);
        if (p >= 1 || index >= move.From.Count)
        {
            if (p >= 1)
            {
                _laneMoves.Remove(note.Id);
            }

            return lane;
        }

        return Mathf.Lerp(move.From[index].Lane, lane, p);
    }

    /// <summary>选中了一个新的音符：外面扩一圈光（0.35 秒）。</summary>
    private void Ripple(int note)
    {
        if (note != _rippleNote)
        {
            _rippleNote = note;
            _rippleAt = Now;
        }
    }

    /// <summary>选中光圈现在的大小和亮度：(往外扩多少像素, 透明度)；没有为 null。</summary>
    private (float Grow, float Alpha)? RippleFor(int note)
    {
        if (note != _rippleNote || Motion.Reduced)
        {
            return null;
        }

        var t = (Now - _rippleAt) / 0.35f;
        return t >= 1 ? null : (OutQuart(t) * 14, 0.7f * (1 - t));
    }
}
