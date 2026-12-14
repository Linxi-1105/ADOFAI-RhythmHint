using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using RhythmHint.Core;
using UnityEngine;
using static RhythmHint.WindowSkin;

namespace RhythmHint;

/// <summary>
/// 设置窗口的总览标签页（2026-12-14 外观升级，用户看过示意页第二版后定：总览 + 顶栏标签页；第一版做成曲库那样的选取界面，用户说设置不是选取界面）：
/// 上面是当前关卡和三个最常调的数值（下落速度直接加减；画面偏移、换手间隔用原来的示意动画和滑条），中间一行「遇到问题？」，
/// 下面七个分区，每区放这一类最常用的两三项，点分区标题进这一类的标签页（标题飞成分类页的大标题）。
/// </summary>
internal sealed partial class SettingsWindow
{
    private const float ZoneGap = 16;
    private const float FlyTime = 0.46f;

    // 标题飞行（共享元素）：点总览分区的标题时，标题从分区飞到分类页的大标题位置。坐标存屏幕坐标，画的时候换回窗口坐标
    private string? _flyText;
    private Vector2 _flyFrom;
    private Vector2 _flyTo;
    private bool _flyToKnown;
    private float _flyStart = -1;

    // 三个数值变了时数字上下滚动：上一次显示的字、变的时刻、方向
    private readonly Dictionary<string, (string Text, float At, int Dir)> _rolls = new();

    /// <summary>标题正在飞：分类页的大标题先不画，等它落到位。</summary>
    private bool Flying => _flyStart >= 0 && Time.unscaledTime - _flyStart < FlyTime;

    /// <summary>换页时内容所在的区域：往右边的标签页走时从右边滑进来，往左从左边（精简动效时不滑）。</summary>
    private Rect PageArea(Rect body, float appear) =>
        new(body.x + Motion.Move(36 * _slideDir * (1 - appear)), body.y, body.width, body.height);

    /// <summary>不分左右换页（从别处进来、开始搜索）时从下面浮上来多少。</summary>
    private float PageRise(float appear) => _slideDir == 0 ? Motion.Move(14 * (1 - appear)) : 0;

    private void Overview(Settings s, Overlay overlay)
    {
        OverviewHero(s, overlay);
        _ui.Gap(18);
        ProblemRow();
        SectionLabel(Lang.T("全部设置"));
        Zones(s, overlay);
    }

    // ---------- 当前关卡和三个数值 ----------

    /// <summary>
    /// 上面一行：当前关卡和下落速度；下面一行：画面偏移、换手间隔两张卡片，各带原来的示意动画和滑条
    /// （2026-12-14 用户：画面偏移和换手间隔保留原来的滑条，换手间隔连同节奏分界色带的动画一起保留）。
    /// </summary>
    private void OverviewHero(Settings s, Overlay overlay)
    {
        const float dialW = 236;
        var top = _ui.Take(150);
        LevelIdentity(s, overlay, new Rect(top.x, top.y - 8, top.width - dialW - 28, top.height + 8));
        var speed = Dial("speed", new Rect(top.xMax - dialW, top.y, dialW, top.height), Lang.T("下落速度"), Accent,
            s.LaneSpeed, 0.3f, 3f, 0.05f, v => v.ToString("0.00", CultureInfo.InvariantCulture), "×");
        if (!Mathf.Approximately(speed, s.LaneSpeed))
        {
            s.LaneSpeed = (float)Math.Round(speed, 2); // 只在点了加减时写回：没动就不碰（手改的、不在刻度上的值保持原样，同 Ui.Slider）
        }

        _ui.Gap(16);
        var row = _ui.Take(184);
        var half = (row.width - ZoneGap) / 2;
        OffsetCard(s, new Rect(row.x, row.y, half, row.height));
        GapCard(s, new Rect(row.x + half + ZoneGap, row.y, half, row.height));
    }

    /// <summary>常调数值的卡片底：很淡的白底、右上一团这一项颜色的柔光，悬停时浮起；左上名字，右上当前值。返回内容区。</summary>
    private Rect TuneCard(string id, Rect r, string label, string value, Color color, OverlayPart part)
    {
        var hover = _ui.Hover("tune:" + id, r);
        var card = new Rect(r.x, r.y - Motion.Move(2 * hover), r.width, r.height);
        Fill(card, With(Color.white, 0.04f + (0.015f * hover)), 22);
        Glow(new Rect(card.xMax - (card.width * 0.55f), card.y - 60, card.width * 0.7f, 170), With(color, 0.2f + (0.08f * hover)));
        Stroke(card, Mix(With(Color.white, 0.06f), With(color, 0.35f), hover), 1, 22);
        _ui.Point = part;
        _ui.Mark(null, card);
        _ui.Point = OverlayPart.None;
        Label(new Rect(card.x + 22, card.y + 14, card.width - 160, 26), label, 14, Text2);
        Label(new Rect(card.xMax - 160, card.y + 12, 138, 30), value, 18, Text, Face.Mono, true, TextAnchor.MiddleRight);
        return new Rect(card.x + 22, card.y + 48, card.width - 44, card.height - 60);
    }

    /// <summary>画面偏移：原来校准页的偏移示意（提前、推后显示）和滑条（带加减）。</summary>
    private void OffsetCard(Settings s, Rect r)
    {
        var area = TuneCard("offset", r, Lang.T("画面偏移"), Signed(s.VisualOffsetMs), Teal, OverlayPart.Lanes);
        _ui.Hue = Teal;
        SettingsArt.Offset(new Rect(area.x, area.y + 6, area.width, 46), s.VisualOffsetMs, Lang.T("提前显示"), Lang.T("推后显示"));
        s.VisualOffsetMs = Mathf.Clamp(Mathf.RoundToInt(_ui.Slider("tileOffset", new Rect(area.x, area.yMax - 40, area.width, 36), s.VisualOffsetMs, -200, 200, 1,
            v => Signed(Mathf.RoundToInt(v)))), -200, 200);
        _ui.Hue = Accent;
    }

    /// <summary>换手间隔：原来排键拼板的节奏分界色带（带动画）和滑条（带加减）。</summary>
    private void GapCard(Settings s, Rect r)
    {
        var area = TuneCard("reset", r, Lang.T("换手间隔"), Ms(s.ResetWindowMs), Purple, OverlayPart.Lanes);
        _ui.Hue = Purple;
        SettingsArt.Ruler(new Rect(area.x, area.y - 4, area.width, 74), s.ResetWindowMs, string.Empty, string.Empty, string.Empty, string.Empty);
        s.ResetWindowMs = Mathf.RoundToInt(_ui.Slider("tileReset", new Rect(area.x, area.yMax - 40, area.width, 36), s.ResetWindowMs, 100, 300, 5, v => Ms(v)));
        _ui.Hue = Accent;
    }

    /// <summary>当前关卡：关卡里写曲名和曲师（左上一颗绿点一呼一吸），关卡外写演示；下面几颗当前状态（键数、强弱拍、估算难度）。</summary>
    private void LevelIdentity(Settings s, Overlay overlay, Rect r)
    {
        var snapshot = overlay.Current.Snapshot;
        var inLevel = snapshot != null;
        var eyebrow = inLevel ? Lang.T("当前关卡") : Lang.T("关卡外");
        var dot = new Vector2(r.x + 4, r.y + 20);
        Circle(dot, 4, inLevel ? Ok : Text3);
        if (inLevel && !Motion.Reduced)
        {
            var p = Mathf.Repeat(Time.unscaledTime * 0.7f, 1f);
            Circle(dot, 4 + (7 * p), With(Ok, 0.3f * (1 - p)));
        }

        Label(new Rect(r.x + 16, r.y + 8, r.width - 16, 24), eyebrow, 13, Text2);
        var title = snapshot != null ? Plain(snapshot.Info.Song) : s.ShowPreview ? Lang.T("正在播放演示") : Lang.T("未进入关卡");
        Label(new Rect(r.x - 2, r.y + 36, r.width, 64), Ellipsize(title.Length > 0 ? title : Lang.T("当前关卡"), 52, r.width, Face.Display, true), 52, Text, Face.Display, true);
        var sub = snapshot != null ? Plain(snapshot.Info.Artist) : Lang.T("进入关卡后，这里显示本关的曲名与状态。");
        Label(new Rect(r.x, r.y + 102, r.width, 24), Ellipsize(sub, 15, r.width), 15, Text2);

        var tags = new List<(string Text, Color Color)> { (overlay.Frame.Keys + "K", Blue) };
        if (s.AutoKeyCount)
        {
            tags.Add((Lang.T("自动选择键数"), Blue));
        }

        var accent = AccentTag(s);
        if (accent.Length > 0)
        {
            tags.Add((accent, Purple));
        }

        if (inLevel && overlay.Frame.DifficultyTier > 0)
        {
            tags.Add((Lang.T("估算难度 {0}", DifficultyTiers.Name(overlay.Frame.DifficultyTier)), Gold));
        }

        var x = r.x;
        foreach (var (text, color) in tags)
        {
            var w = Measure(text, 13).x + 34;
            if (x + w > r.xMax)
            {
                break;
            }

            var chip = new Rect(x, r.y + 138, w, 32);
            Fill(chip, With(Color.white, 0.05f), 11);
            Circle(new Vector2(chip.x + 15, chip.center.y), 3.5f, color);
            Label(new Rect(chip.x + 25, chip.y, w - 27, chip.height), text, 13, Text2);
            x += w + 8;
        }
    }

    /// <summary>
    /// 一个常调的数值：上面小字名字、右上加减两颗圆按钮，中间大号数字（变了时上下滚动），底下一道范围条（这一项的颜色，带光）。
    /// 悬停时在后方描出下落面板。返回新值。
    /// </summary>
    private float Dial(string id, Rect r, string label, Color color, float value, float min, float max, float step, Func<float, string> format, string unit)
    {
        var hover = _ui.Hover("dial:" + id, r);
        var card = new Rect(r.x, r.y - Motion.Move(3 * hover), r.width, r.height);
        if (hover > 0.01f)
        {
            Shadow(card, 10, 0.4f * hover, 8);
        }

        Fill(card, With(Color.white, 0.04f + (0.02f * hover)), 22);
        Glow(new Rect(card.xMax - (card.width * 0.75f), card.y - 50, card.width, 150), With(color, 0.22f + (0.1f * hover)));
        Stroke(card, With(Color.white, 0.06f), 1, 22);
        _ui.Point = OverlayPart.Lanes;
        _ui.Mark(null, card);
        _ui.Point = OverlayPart.None;

        Label(new Rect(card.x + 20, card.y + 16, card.width - 110, 22), label, 13, Text3);
        var minus = new Rect(card.xMax - 88, card.y + 12, 34, 34);
        var plus = new Rect(card.xMax - 48, card.y + 12, 34, 34);
        var changed = 0;
        if (RoundButton("dial-:" + id, minus, "minus", color))
        {
            changed = -1;
        }

        if (RoundButton("dial+:" + id, plus, "plus", color))
        {
            changed = 1;
        }

        if (changed != 0)
        {
            var next = Mathf.Clamp(value + (changed * step), min, max);
            if (!Mathf.Approximately(next, value))
            {
                _rolls[id] = (format(value), Time.unscaledTime, changed);
                value = next;
            }
        }

        // 大号数字：变了时旧的往上（减时往下）滑走、新的从另一边滑进来，0.28 秒
        var text = format(value);
        var size = 40;
        var tw = Measure(text, size, Face.Display, true).x;
        var numRect = new Rect(card.x + 18, card.y + 58, tw + 8, 56);
        var saved = Alpha;
        if (!Motion.Reduced && _rolls.TryGetValue(id, out var roll) && Time.unscaledTime - roll.At < 0.28f)
        {
            var p = 1 - Mathf.Pow(1 - ((Time.unscaledTime - roll.At) / 0.28f), 3);
            Alpha = saved * (1 - p);
            Label(new Rect(numRect.x, numRect.y - (roll.Dir * 22 * p), numRect.width + 40, numRect.height), roll.Text, size, Text, Face.Display, true);
            Alpha = saved * p;
            Label(new Rect(numRect.x, numRect.y + (roll.Dir * 22 * (1 - p)), numRect.width, numRect.height), text, size, Text, Face.Display, true);
            Alpha = saved;
        }
        else
        {
            Label(numRect, text, size, Text, Face.Display, true);
        }

        Label(new Rect(numRect.xMax, numRect.y + 14, 40, 40), unit, 14, Text3, Face.Mono);

        var bar = new Rect(card.x + 20, card.yMax - 26, card.width - 40, 4);
        Fill(bar, With(Color.white, 0.08f), 2);
        var t = Motion.Ease("dialbar:" + id, Mathf.InverseLerp(min, max, value), 0.3f);
        var fill = new Rect(bar.x, bar.y, Mathf.Max(4, bar.width * t), 4);
        Glow(new Rect(fill.x - 6, fill.y - 8, fill.width + 12, 20), With(color, 0.4f));
        Fill(fill, color, 2);
        return value;
    }

    /// <summary>圆形的加减按钮：半透明底，悬停时染上这一项的颜色，按下缩小一点。</summary>
    private bool RoundButton(string id, Rect r, string icon, Color color)
    {
        var clicked = _ui.Click(r, out var pressed);
        var hover = _ui.Hover(id, r);
        var shrink = pressed ? 2 : 0;
        var c = new Rect(r.x + shrink, r.y + shrink, r.width - (shrink * 2), r.height - (shrink * 2));
        Fill(c, Mix(With(Color.white, 0.07f), With(color, 0.35f), hover), c.width / 2);
        Icon(c.center, 16, icon, Mix(Text2, Text, hover));
        return clicked;
    }

    /// <summary>一段内容上面的小标签，右边一道细线（照手序编辑器示意页 v2 的分组标签）。</summary>
    private void SectionLabel(string text)
    {
        _ui.Gap(18);
        var r = _ui.Take(22);
        var w = Measure(text, 13).x;
        Label(new Rect(r.x, r.y, w + 4, r.height), text, 13, Text3);
        Fill(new Rect(r.x + w + 14, r.center.y, r.width - w - 14, 1), With(Color.white, 0.07f));
        _ui.Gap(12);
    }

    // ---------- 七个分区 ----------

    /// <summary>七个分区，四列两行：显示占上面一行的两格，按键、排键各一格；下面一行专属手序、回放、校准、通用。</summary>
    private void Zones(Settings s, Overlay overlay)
    {
        var colW = (_ui.Width - (ZoneGap * 3)) / 4;
        const float rowH = 214;
        var top = _ui.Y;
        Rect Area(int col, int row, int cols) =>
            new(_ui.X + (col * (colW + ZoneGap)), top + (row * (rowH + ZoneGap)), (cols * colW) + ((cols - 1) * ZoneGap), rowH);

        Zone(Area(0, 0, 2), Category.Look, r => LookZone(s, r));
        Zone(Area(2, 0, 1), Category.Keys, r => KeysZone(s, overlay, r));
        Zone(Area(3, 0, 1), Category.Rules, r => RulesZone(s, r));
        Zone(Area(0, 1, 1), Category.Custom, r => CustomZone(s, overlay, r));
        Zone(Area(1, 1, 1), Category.Replay, r => ReplayTile(s, r));
        Zone(Area(2, 1, 1), Category.Calib, r => CalibZone(s, r));
        Zone(Area(3, 1, 1), Category.General, r => GeneralZone(s, r));
        _ui.Take((rowH * 2) + ZoneGap);
        _ui.Hue = Accent;
    }

    /// <summary>
    /// 一个分区：很淡的白底，左上角一团这一类颜色的柔光；标题行是图标块、名字和「全部 N 项」，点标题或空白处进这一类（标题飞过去）。
    /// 悬停时浮起、描边染上这一类的颜色。里面的控件先画先响应。
    /// </summary>
    private void Zone(Rect r, Category c, Action<Rect> content)
    {
        var (icon, title, _, color) = Info(c);
        _ui.Hue = color;
        var hover = _ui.Hover("zone" + c, r);
        var z = new Rect(r.x, r.y - Motion.Move(3 * hover), r.width, r.height);
        if (hover > 0.01f)
        {
            Shadow(z, 12, 0.45f * hover, 10);
        }

        Fill(z, With(Color.white, 0.035f + (0.02f * hover)), 22);
        Glow(new Rect(z.x - 90, z.y - 110, Mathf.Min(360, z.width * 1.1f), 240), With(color, 0.2f + (0.08f * hover)));
        Stroke(z, Mix(With(Color.white, 0.055f), With(color, 0.4f), hover), 1, 22);

        var tile = new Rect(z.x + 18, z.y + 16, 36, 36);
        Fill(tile, With(color, 0.2f), 11);
        Icon(tile.center, 19, icon, Color.Lerp(color, Color.white, 0.2f));
        var titleRect = new Rect(tile.xMax + 12, tile.center.y - 12.6f, z.width - 200, 25.2f);
        if (!(Flying && _flyText == title))
        {
            Label(titleRect, title, 18, Text, Face.Display, true);
        }

        var tw = Measure(title, 18, Face.Display, true).x;
        if (c == Category.Replay)
        {
            Ui.Tag(new Vector2(titleRect.x + tw + 10, tile.center.y - 10), Lang.T("试验性"), Warn);
        }

        var all = Lang.T("全部 {0} 项", CatalogCount(c));
        var aw = Measure(all, 13).x;
        var allRect = new Rect(z.xMax - 20 - aw - 16, tile.y, aw + 18, tile.height);
        Label(new Rect(allRect.x + Motion.Move(2 * hover), allRect.y, aw + 4, allRect.height), all, 13, Mix(Text3, color, hover));
        Icon(new Vector2(allRect.xMax - 4 + Motion.Move(2 * hover), allRect.center.y), 14, "right", Mix(Text3, color, hover));

        content(new Rect(z.x + 20, z.y + 66, z.width - 40, z.height - 66 - 18));
        if (_ui.Click(z))
        {
            Open(c, null);
            StartFly(titleRect, title);
        }
    }

    /// <summary>这一类在搜索表里有几项（分区标题右边的「全部 N 项」）。</summary>
    private static int CatalogCount(Category c) => Catalog().Count(e => e.Cat == c);

    private void LookZone(Settings s, Rect r)
    {
        var w = (r.width - 20) / 3;
        if (TileToggle("lanes", new Rect(r.x, r.y, w, 36), "lanes", Lang.T("下落面板"), s.ShowLanes))
        {
            s.ShowLanes = !s.ShowLanes;
        }

        if (TileToggle("taiko", new Rect(r.x + w + 10, r.y, w, 36), "drum", Lang.T("太鼓条"), s.ShowTaiko))
        {
            s.ShowTaiko = !s.ShowTaiko;
        }

        if (TileToggle("bpm", new Rect(r.x + ((w + 10) * 2), r.y, w, 36), "gauge", Lang.T("BPM 框"), s.ShowBpm))
        {
            s.ShowBpm = !s.ShowBpm;
        }

        var half = (r.width - 28) / 2;
        var pos = new[] { Lang.T("左边"), Lang.T("中间"), Lang.T("右边") };
        var shapes = new[] { Lang.T("横条"), Lang.T("圆形"), Lang.T("箭头") };
        var y = r.y + 58;
        var side = _ui.Segmented("pos", TileRow(new Rect(r.x, 0, half, 0), y, 36, Lang.T("位置"), Mathf.Min(half - 60, Ui.SegmentedWidth(pos))), pos,
            s.LanesInCenter ? 1 : s.LanesOnRight ? 2 : 0);
        s.LanesInCenter = side == 1;
        s.LanesOnRight = side == 2;
        var shape = _ui.Segmented("shape", TileRow(new Rect(r.x + half + 28, 0, half, 0), y, 36, Lang.T("样式"), Mathf.Min(half - 60, Ui.SegmentedWidth(shapes))), shapes,
            s.ArrowNotes ? 2 : s.BallNotes ? 1 : 0);
        if (shape != (s.ArrowNotes ? 2 : s.BallNotes ? 1 : 0))
        {
            s.RoundNotes = shape == 1;
            s.NoteShape = shape == 2 ? 1 : 0;
        }

        var arrows = new[] { "↓", "↑" };
        var dir = TileRow(new Rect(r.x, 0, half, 0), y + 50, 36, Lang.T("音符方向"), Ui.SegmentedWidth(arrows));
        s.NotesUpward = _ui.Segmented("tileDir", dir, arrows, s.NotesUpward ? 1 : 0) == 1;
    }

    private void KeysZone(Settings s, Overlay overlay, Rect r)
    {
        var modes = new[] { Lang.T("自动"), "4K", "6K", "8K" };
        var selected = s.AutoKeyCount ? 0 : Array.IndexOf(KeyLayout.Modes, s.KeyCount) + 1;
        var picked = _ui.Segmented("keyn", new Rect(r.x, r.y, r.width, 36), modes, selected);
        if (picked != selected)
        {
            SetKeyCount(s, picked);
        }

        var count = overlay.Frame.Keys;
        var keys = KeyBindings.Split(s.KeyLabelsFor(count), count);
        var capW = Mathf.Min(40, (r.width - ((keys.Length - 1) * 6) - 12) / keys.Length);
        var x = r.x;
        for (var i = 0; i < keys.Length; i++)
        {
            SettingsArt.Cap(new Rect(x, r.y + 56, capW, 38), KeyBindings.Display(keys[i]), false, KeyBindings.Display(keys[i]).Length > 2 ? 11 : 14);
            x += capW + 6 + (i == (keys.Length / 2) - 1 ? 12 : 0);
        }
    }

    private void RulesZone(Settings s, Rect r)
    {
        var (_, _, right, left) = Hands(s);
        var hands = new[] { right, left };
        var seg = TileRow(r, r.y, 36, Lang.T("惯用手"), Mathf.Min(r.width - 70, Ui.SegmentedWidth(hands)));
        s.LeftHanded = _ui.Segmented("hand", seg, hands, s.LeftHanded ? 1 : 0) == 1;
        if (AccentApplies(s))
        {
            var accents = new[] { Lang.T("关闭"), Lang.T("中"), Lang.T("高力度") };
            var row = TileRow(r, r.y + 50, 36, Lang.T("强弱拍"), Mathf.Min(r.width - 70, Ui.SegmentedWidth(accents)));
            s.Accent = (AccentStrength)_ui.Segmented("tileAccent", row, accents, (int)s.Accent);
        }
    }

    private void CustomZone(Settings s, Overlay overlay, Rect r)
    {
        // 点「编辑本关手序」的结果（不在关卡里、打开失败、已打开）显示在说明文字的位置，说明文字先淡出（2026-12-13 用户：首页这里点了没有任何提示）
        var status = new Rect(r.x, r.y, r.width, 40);
        var shown = _ui.FeedbackAt(overlay.Feedback, Overlay.EditorArea, status);
        Label(status, overlay.FingeringStatus, 13, With(Text3, 1 - shown), wrap: true, anchor: TextAnchor.UpperLeft);
        var sw = new Rect(r.xMax - 46, r.y + 54, 46, 26);
        Label(new Rect(r.x, r.y + 50, r.width - 56, 34), Ellipsize(Lang.T("使用专属手序"), 14, r.width - 56), 14, Text2);
        s.UseCustomFingering = _ui.SwitchControl("useCustom", sw, new Rect(r.x, r.y + 50, r.width, 34), s.UseCustomFingering);
        var label = Lang.T("编辑本关手序");
        if (_ui.Button("tileEditor", new Rect(r.x, r.yMax - 38, r.width, 38), label, "edit"))
        {
            overlay.OpenEditor();
        }
    }

    private void CalibZone(Settings s, Rect r)
    {
        var value = Signed(s.VisualOffsetMs);
        Label(new Rect(r.x, r.y, r.width - 70, 34), Lang.T("画面偏移"), 14, Text2);
        Label(new Rect(r.x, r.y, r.width, 34), value, 15, Text, Face.Mono, true, TextAnchor.MiddleRight);
        var sw = new Rect(r.xMax - 46, r.y + 54, 46, 26);
        Label(new Rect(r.x, r.y + 50, r.width - 56, 34), Ellipsize(Lang.T("关卡外播放演示"), 14, r.width - 56), 14, Text2);
        s.ShowPreview = _ui.SwitchControl("tilePreview", sw, new Rect(r.x, r.y + 50, r.width, 34), s.ShowPreview);
    }

    private void GeneralZone(Settings s, Rect r)
    {
        var lang = new Rect(r.x, r.y, r.width, 36);
        var hover = _ui.Hover("tileLang", lang);
        Fill(lang, With(Color.white, 0.05f + (0.03f * hover)), 12);
        Icon(new Vector2(lang.x + 18, lang.center.y), 15, "globe", _ui.Hue);
        Label(new Rect(lang.x + 34, lang.y, lang.width - 42, lang.height), Ellipsize(LanguageName(s), 14, lang.width - 42), 14, Text);
        if (_ui.Click(lang))
        {
            Open(Category.General, null, "lang");
        }

        var modes = new[] { Lang.T("完整"), Lang.T("精简") };
        var seg = TileRow(r, r.y + 50, 36, Lang.T("界面动效"), Mathf.Min(r.width - 90, Ui.SegmentedWidth(modes)));
        s.ReduceMotion = _ui.Segmented("tileMotion", seg, modes, s.ReduceMotion ? 1 : 0) == 1;
    }

    // ---------- 标题飞行 ----------

    /// <summary>点分区时记下标题的起点（屏幕坐标）；终点在分类页画大标题时记下（<see cref="FlyTarget"/>）。精简动效时不飞。</summary>
    private void StartFly(Rect titleRect, string title)
    {
        if (Motion.Reduced)
        {
            return;
        }

        _flyText = title;
        _flyFrom = GUIUtility.GUIToScreenPoint(titleRect.position);
        _flyToKnown = false;
        _flyStart = Time.unscaledTime;
        _slideDir = 0; // 标题飞过去时内容不左右滑，免得终点跟着动
    }

    /// <summary>分类页的大标题画在 titleRect：标题正在飞时记下终点，返回 true 表示这一帧先不画大标题。</summary>
    private bool FlyTarget(Rect titleRect, string title)
    {
        if (!Flying || _flyText != title)
        {
            return false;
        }

        _flyTo = GUIUtility.GUIToScreenPoint(titleRect.position);
        _flyToKnown = true;
        return true;
    }

    /// <summary>
    /// 在窗口最上层画飞行中的标题：从分区标题（18 号）放大、移动到分类页大标题（40 号）的位置，0.46 秒，先快后慢。
    /// 字按 40 号排一次，用 GUI.matrix 缩放（字号不随动画一档一档地跳）。
    /// </summary>
    private void DrawFly()
    {
        if (!Flying || !_flyToKnown || _flyText == null || !Repaint)
        {
            return;
        }

        var p = (Time.unscaledTime - _flyStart) / FlyTime;
        var e = 1 - Mathf.Pow(1 - p, 4);
        var from = GUIUtility.ScreenToGUIPoint(_flyFrom);
        var to = GUIUtility.ScreenToGUIPoint(_flyTo);
        var at = Vector2.Lerp(from, to, e);
        var scale = Mathf.Lerp(18f / 40f, 1f, e);
        var saved = GUI.matrix;
        GUI.matrix = saved * Matrix4x4.TRS(new Vector3(at.x, at.y, 0), Quaternion.identity, new Vector3(scale, scale, 1));
        Label(new Rect(0, 0, 900, 56), _flyText, 40, Text, Face.Display, true);
        GUI.matrix = saved;
    }

    private static string Plain(string text) => Regex.Replace(text ?? string.Empty, "<[^>]*>", string.Empty).Trim();
}
