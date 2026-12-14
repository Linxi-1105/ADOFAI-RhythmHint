using System;
using System.Collections.Generic;
using System.Globalization;
using RhythmHint.Core;
using UnityEngine;
using static RhythmHint.WindowSkin;

namespace RhythmHint;

/// <summary>
/// 设置窗口首页：搜索框（能搜设置的名字、常见说法和遇到的问题）、「遇到问题？」一排、六块大小不一的拼板。
/// 拼板上直接放这一类最常用的几个开关，点拼板其余地方进这一类的详情页。搜索结果里开关能直接改，其余点「前往」跳到那一行并闪一下。
/// </summary>
internal sealed partial class SettingsWindow
{
    private const string SearchName = "rh-search";

    private string _query = string.Empty;
    private bool _searchFocused;
    private bool _focusSearch; // Ctrl+F：下一次画搜索框时把焦点放进去

    /// <summary>一项可搜索的设置：id 和详情页里那一行的 id 一样（跳过去闪它）；开关类的带读写，结果里直接改。</summary>
    private readonly record struct Entry(string Id, Category Cat, string Title, string Keys,
        Func<Settings, bool>? Get = null, Action<Settings, bool>? Set = null, Func<Settings, string>? Value = null);

    /// <summary>一个常见问题：去哪一类、顶上写什么建议、闪哪几行。</summary>
    private readonly record struct Problem(string Title, string Keys, Category Cat, string Tip, string[] Flash);

    private void Home(Settings s, Overlay overlay, Rect body)
    {
        _ui.Hue = Accent;
        var appear = Motion.Ease("page:in", 1, 0.26f);
        var saved = Alpha;
        Alpha *= appear;
        _ui.Scope = "home:";
        _ui.BeginScroll("home", body, 28, 22 + ((1 - appear) * 8), _pageChanged);
        _pageChanged = false;
        SettingsNoticeCard();
        if (GameInputBlock.Ready)
        {
            SearchBar();
        }
        else
        {
            _searchFocused = false;
            _query = string.Empty;
        }

        if (_query.Trim().Length > 0)
        {
            SearchResults(s);
        }
        else
        {
            ProblemRow();
            Bento(s, overlay, body.height);
        }

        _ui.EndScroll(22);
        _ui.Scope = string.Empty;
        Alpha = saved;
    }

    /// <summary>Ctrl+F 跳到首页的搜索框；搜索框里按 Esc 先清空，再按一次离开搜索框。</summary>
    private void SearchKeys()
    {
        var e = Event.current;
        if (e.type != EventType.KeyDown || !Visible || _wizard >= 0)
        {
            return;
        }

        if (e.keyCode == KeyCode.F && (e.control || e.command) && GameInputBlock.Ready)
        {
            GoHome();
            _focusSearch = true;
            e.Use();
        }
        else if (e.keyCode == KeyCode.Escape && _searchFocused)
        {
            if (_query.Length > 0)
            {
                _query = string.Empty;
            }
            else
            {
                GUIUtility.keyboardControl = 0;
            }

            e.Use();
        }
    }

    private void SearchBar()
    {
        var r = _ui.Take(54);
        var hover = _ui.Hover("search", r);
        var focus = Motion.Ease("search:focus", _searchFocused ? 1 : 0, 0.15f);
        if (focus > 0.01f)
        {
            Stroke(new Rect(r.x - 3, r.y - 3, r.width + 6, r.height + 6), With(Accent, 0.16f * focus), 3, 17);
        }

        Fill(r, Mix(Surface2, Surface3, hover * 0.5f), 14);
        Stroke(r, Mix(Mix(Border, Border2, hover), With(Accent, 0.8f), focus), 1 + (0.5f * focus), 14);
        Icon(new Vector2(r.x + 27, r.center.y), 19, "search", Mix(Text3, Accent2, focus));
        // 右边原来有「Ctrl F」的按键提示，2026-12-13 用户让去掉；Ctrl+F 照常能跳到搜索框
        // 清空按钮一直占着控件编号（没字时不画、点了也不做什么）：原来打出第一个字后按钮才出现，排在输入框前面，
        // 输入框的编号跟着变、键盘焦点跳走，后面打的字丢了（2026-12-09 用户实测缺字）
        var clear = new Rect(r.xMax - 14 - 28, r.center.y - 14, 28, 28);
        var field = new Rect(r.x + 50, r.y + 8, clear.x - 6 - (r.x + 50), r.height - 16);
        if (_ui.Click(clear) && _query.Length > 0)
        {
            _query = string.Empty;
        }

        if (_query.Length > 0)
        {
            Icon(clear.center, 15, "close", Mix(Text3, Text, _ui.Hover("clear", clear)));
        }
        else if (Input.compositionString.Length == 0)
        {
            // 输入法正在拼字时（拼音还没上屏）不画提示文字，免得两行字叠在一起
            Label(field, Ellipsize(Lang.T("搜索设置或遇到的问题，例如：速度、透明、对不上、键位"), 15, field.width), 15, Text3);
        }

        if (_focusSearch && _ui.Interactive)
        {
            GUI.FocusControl(SearchName);
            if (Event.current.type == EventType.Repaint)
            {
                _focusSearch = false;
            }
        }

        _query = _ui.TextField(SearchName, field, _query, 15, out _searchFocused);
        if (_query.Length > 60)
        {
            _query = _query.Substring(0, 60);
        }

        if (_ui.Click(r) && !_searchFocused)
        {
            _focusSearch = true;
        }

        _ui.Gap(18);
    }

    // ---------- 遇到问题 ----------

    private static Problem[] Problems() => new[]
    {
        new Problem(Lang.T("音符太快看不清"), Lang.T("快 看不清 太快 速度 流速"), Category.Look,
            Lang.T("可调低下落速度；面板偏小时，同时调大面板缩放。"), new[] { "speed", "scale" }),
        new Problem(Lang.T("底力不足，连打跟不上"), Lang.T("底力 地力 体力 耐力 手速 连打 跟不上 单点 换手 交替 纵连 爆发"), Category.Rules,
            Lang.T("底力不足时调高换手间隔，更多音符将改为左右手交替。"), new[] { "reset" }),
        new Problem(Lang.T("面板挡住画面"), Lang.T("挡住 遮挡 透明 位置 画面"), Category.Look,
            Lang.T("可把面板移到另一侧、开启自适应游戏画幅，或降低面板底色不透明度。"), new[] { "pos", "shrink", "panelop" }),
        new Problem(Lang.T("画面与音乐对不上"), Lang.T("对不上 延迟 偏移 不同步 早 晚"), Category.Calib,
            Lang.T("对照演示的节拍调整画面偏移：音符偏晚时调高，偏早时调低。"), new[] { "offset" }),
        new Problem(Lang.T("键位不顺手"), Lang.T("键位 按键 换键 键盘"), Category.Keys,
            Lang.T("可选择使用的键数，并点击按键框录入自己的按键。"), new[] { "keycaps", "keyn" }),
        new Problem(Lang.T("查看刚才的失误"), Lang.T("出错 失误 死亡 回放 重看"), Category.Replay,
            Lang.T("死亡或通关后按观看回放的快捷键，可在游戏中重看刚才这一局；回放库按关卡列出已保存的每一局，可从死亡前几秒开始观看。"), new[] { "replaylib", "watchlast" }),
        new Problem(Lang.T("提示没有出现"), Lang.T("不显示 没有出现 消失 失效 报错"), Category.General,
            Lang.T("运行状态中列出 Mod 当前的状态与原因。"), new[] { "status" }),
    };

    /// <summary>
    /// 「遇到问题？」和一排问题胶囊，只占一行（2026-12-13 用户：不要换行）：放不下时依次收紧间距、缩小字号，
    /// 最小的一档还放不下就按比例压窄胶囊、文字末尾省略。
    /// </summary>
    private void ProblemRow()
    {
        var label = Lang.T("遇到问题？");
        var lw = Measure(label, 14, Face.Body, true).x;
        var problems = Problems();
        // 灯泡图标占 22，标题后面留 20 再放胶囊（原来没算图标，第一个胶囊压到标题上，2026-12-09 用户截图）
        var left = _ui.X + 22 + lw + 20;
        var room = _ui.X + _ui.Width - left;
        (int Size, float Pad, float Gap) fit = (12, 26, 5);
        var widths = new float[problems.Length];
        foreach (var option in new (int Size, float Pad, float Gap)[] { (13, 34, 8), (13, 30, 6), (12, 30, 6), (12, 26, 5) })
        {
            fit = option;
            if (Total(option) <= room)
            {
                break;
            }
        }

        var total = Total(fit);
        var shrink = total > room ? (room - (fit.Gap * (problems.Length - 1))) / (total - (fit.Gap * (problems.Length - 1))) : 1;
        var x = left;
        var rects = new Rect[problems.Length];
        for (var i = 0; i < problems.Length; i++)
        {
            rects[i] = new Rect(x, _ui.Y, widths[i] * shrink, 34);
            x += rects[i].width + fit.Gap;
        }

        var lead = fit.Pad - 10; // 文字左边：圆点和它两边的空
        var row = _ui.Take(34);
        Icon(new Vector2(row.x + 8, row.y + 17), 16, "bulb", Warn);
        Label(new Rect(row.x + 22, row.y, lw, 34), label, 14, Text2, bold: true);
        for (var i = 0; i < problems.Length; i++)
        {
            var p = problems[i];
            var r = rects[i];
            var color = Info(p.Cat).Color;
            if (_ui.Click(r))
            {
                Open(p.Cat, p.Tip, p.Flash);
            }

            var hover = _ui.Hover("problem" + i, r);
            var lifted = new Rect(r.x, r.y - (1.5f * hover), r.width, r.height);
            Fill(lifted, Mix(Surface2, Surface3, hover), 17);
            Stroke(lifted, Mix(Border, With(color, 0.6f), hover), 1, 17);
            Circle(new Vector2(lifted.x + lead - 10, lifted.center.y), 4, color);
            var textW = lifted.width - lead - 6;
            Label(new Rect(lifted.x + lead, lifted.y, textW, lifted.height), Ellipsize(p.Title, fit.Size, textW), fit.Size, Mix(Text2, Text, hover));
        }

        _ui.Gap(20);

        float Total((int Size, float Pad, float Gap) option)
        {
            var sum = option.Gap * (problems.Length - 1);
            for (var i = 0; i < problems.Length; i++)
            {
                widths[i] = Measure(problems[i].Title, option.Size).x + option.Pad;
                sum += widths[i];
            }

            return sum;
        }
    }

    // ---------- 拼板 ----------

    /// <summary>
    /// 七块拼板，四列三行：显示、按键各占上面一行的一半；排键、专属手序各占左边两列的下面两行；
    /// 回放占右边两列的第二行，校准、通用各占右边最下面一格。
    /// 行高按窗口剩下的高度分，最矮 168。
    /// </summary>
    private void Bento(Settings s, Overlay overlay, float viewHeight)
    {
        const float gap = 14;
        var colW = (_ui.Width - (gap * 3)) / 4;
        var rowH = Mathf.Max(150, (viewHeight - _ui.Y - 22 - (gap * 2)) / 3);
        var top = _ui.Y;
        Rect Area(int col, int row, int cols, int rows) =>
            new(_ui.X + (col * (colW + gap)), top + (row * (rowH + gap)), (cols * colW) + ((cols - 1) * gap), (rows * rowH) + ((rows - 1) * gap));

        Tile(Area(0, 0, 2, 1), Category.Look, r => LookTile(s, r));
        Tile(Area(2, 0, 2, 1), Category.Keys, r => KeysTile(s, overlay, r));
        Tile(Area(0, 1, 1, 2), Category.Rules, r => RulesTile(s, r));
        Tile(Area(1, 1, 1, 2), Category.Custom, r => CustomTile(s, overlay, r));
        Tile(Area(2, 1, 2, 1), Category.Replay, r => ReplayTile(s, r));
        Tile(Area(2, 2, 1, 1), Category.Calib, r => CalibTile(s, r));
        Tile(Area(3, 2, 1, 1), Category.General, r => GeneralTile(s, r));
        _ui.Take((rowH * 3) + (gap * 2));
        _ui.Hue = Accent;
    }

    /// <summary>
    /// 一块拼板：这一类的颜色淡淡地铺在右上角，悬停时浮起、边框染色；左上图标块和名字，右上箭头。
    /// 里面的控件先画先响应，点拼板其余地方才进详情页。
    /// </summary>
    private void Tile(Rect r, Category c, Action<Rect> content)
    {
        var (icon, title, sub, color) = Info(c);
        _ui.Hue = color;
        var hover = _ui.Hover("tile" + c, r);
        var t = new Rect(r.x, r.y - (3 * hover), r.width, r.height);
        if (hover > 0.01f)
        {
            Shadow(t, 10, 0.45f * hover, 8);
        }

        Fill(t, Surface, 16);
        Glow(new Rect(t.xMax - Mathf.Min(360, t.width * 0.9f), t.y - 70, Mathf.Min(420, t.width * 1.05f), 190), With(color, 0.1f + (0.07f * hover)));
        Stroke(t, Mix(Border, With(color, 0.55f), hover), 1, 16);
        var tile = new Rect(t.x + 16, t.y + 12, 32, 32);
        Fill(tile, With(color, 0.17f), 10);
        Icon(tile.center, 18, icon, Color.Lerp(color, Color.white, 0.15f));
        Label(new Rect(tile.xMax + 12, t.y + 9, t.width - 110, 20), title, 15, Text, bold: true);
        if (c == Category.Replay)
        {
            Ui.Tag(new Vector2(tile.xMax + 12 + Measure(title, 15, Face.Body, true).x + 8, t.y + 9), Lang.T("试验性"), Warn);
        }

        Label(new Rect(tile.xMax + 12, t.y + 28, t.width - 110, 18), Ellipsize(sub, 12, t.width - 110), 12, Text3);
        Icon(new Vector2(t.xMax - 22 + (3 * hover), t.y + 28), 16, "right", Mix(Text3, color, hover));
        content(new Rect(t.x + 16, t.y + 54, t.width - 32, t.height - 54 - 12));
        if (_ui.Click(t))
        {
            Open(c, null);
        }
    }

    /// <summary>拼板里的开关胶囊：图标、名字、右边亮着 / 灭着的圆点。返回有没有被点。</summary>
    private bool TileToggle(string id, Rect r, string icon, string label, bool on)
    {
        var clicked = _ui.Click(r);
        var hover = _ui.Hover(id, r);
        var t = Motion.Ease("tt:" + id, on ? 1 : 0, 0.18f);
        Fill(r, Mix(Surface2, Surface3, hover), 9);
        Stroke(r, Mix(Border, With(_ui.Hue, 0.5f), t), 1, 9);
        Icon(new Vector2(r.x + 18, r.center.y), 15, icon, Mix(Text3, _ui.Hue, t));
        Label(new Rect(r.x + 32, r.y, r.width - 54, r.height), Ellipsize(label, 13, r.width - 54), 13, Mix(Text2, Text, t));
        var dot = new Vector2(r.xMax - 15, r.center.y);
        Circle(dot, 7, With(_ui.Hue, 0.22f * t));
        Circle(dot, 3.5f, Mix(Border2, _ui.Hue, t));
        return clicked;
    }

    /// <summary>拼板里一行：左边小字名字，右边控件区。返回控件区。</summary>
    private static Rect TileRow(Rect r, float y, float h, string label, float controlW)
    {
        Label(new Rect(r.x, y, r.width - controlW - 8, h), Ellipsize(label, 13, r.width - controlW - 8), 13, Text2);
        return new Rect(r.xMax - controlW, y, controlW, h);
    }

    private void LookTile(Settings s, Rect r)
    {
        var w = (r.width - 16) / 3;
        if (TileToggle("lanes", new Rect(r.x, r.y, w, 30), "lanes", Lang.T("下落面板"), s.ShowLanes))
        {
            s.ShowLanes = !s.ShowLanes;
        }

        if (TileToggle("taiko", new Rect(r.x + w + 8, r.y, w, 30), "drum", Lang.T("太鼓条"), s.ShowTaiko))
        {
            s.ShowTaiko = !s.ShowTaiko;
        }

        if (TileToggle("bpm", new Rect(r.x + ((w + 8) * 2), r.y, w, 30), "gauge", Lang.T("BPM 框"), s.ShowBpm))
        {
            s.ShowBpm = !s.ShowBpm;
        }

        var half = (r.width - 16) / 2;
        var pos = new[] { Lang.T("左边"), Lang.T("中间"), Lang.T("右边") };
        var shapes = new[] { Lang.T("横条"), Lang.T("圆形"), Lang.T("箭头") };
        var y = r.y + 38;
        var side = _ui.Segmented("pos", TileRow(new Rect(r.x, 0, half, 0), y, 30, Lang.T("位置"), Mathf.Min(half - 40, Ui.SegmentedWidth(pos))), pos,
            s.LanesInCenter ? 1 : s.LanesOnRight ? 2 : 0);
        s.LanesInCenter = side == 1;
        s.LanesOnRight = side == 2;
        var shape = _ui.Segmented("shape", TileRow(new Rect(r.x + half + 16, 0, half, 0), y, 30, Lang.T("样式"), Mathf.Min(half - 40, Ui.SegmentedWidth(shapes))), shapes,
            s.ArrowNotes ? 2 : s.BallNotes ? 1 : 0);
        if (shape != (s.ArrowNotes ? 2 : s.BallNotes ? 1 : 0))
        {
            s.RoundNotes = shape == 1;
            s.NoteShape = shape == 2 ? 1 : 0;
        }

        var speed = TileRow(r, y + 38, 30, Lang.T("下落速度"), Mathf.Min(340, r.width * 0.7f));
        // 音符方向 ↓ ↑（上落式，2026-12-14）：放在速度滑块左边
        var arrows = new[] { "\u2193", "\u2191" };
        var dirW = Ui.SegmentedWidth(arrows);
        s.NotesUpward = _ui.Segmented("tileDir", new Rect(speed.x, speed.y, dirW, speed.height), arrows, s.NotesUpward ? 1 : 0) == 1;
        Label(new Rect(speed.xMax - 54, speed.y, 54, speed.height), Times(s.LaneSpeed), 13, Text2, Face.Mono, anchor: TextAnchor.MiddleRight);
        s.LaneSpeed = _ui.Slider("tileSpeed", new Rect(speed.x + dirW + 10, speed.y, speed.width - 72 - dirW, speed.height), s.LaneSpeed, 0.3f, 3f, 0.05f, Times, compact: true);
    }

    private void KeysTile(Settings s, Overlay overlay, Rect r)
    {
        var count = overlay.Frame.Keys;
        var keys = KeyBindings.Split(s.KeyLabelsFor(count), count);
        var capW = Mathf.Min(46, (r.width - ((keys.Length - 1) * 6) - 14) / keys.Length);
        var x = r.x;
        for (var i = 0; i < keys.Length; i++)
        {
            SettingsArt.Cap(new Rect(x, r.y, capW, 40), KeyBindings.Display(keys[i]), false, KeyBindings.Display(keys[i]).Length > 2 ? 11 : 15);
            x += capW + 6 + (i == (keys.Length / 2) - 1 ? 14 : 0);
        }

        var modes = new[] { Lang.T("自动"), "4K", "6K", "8K" };
        var selected = s.AutoKeyCount ? 0 : Array.IndexOf(KeyLayout.Modes, s.KeyCount) + 1;
        var seg = TileRow(r, r.y + 52, 32, Lang.T("使用键数"), Ui.SegmentedWidth(modes));
        var picked = _ui.Segmented("keyn", seg, modes, selected);
        if (picked != selected)
        {
            SetKeyCount(s, picked);
        }
    }

    private void RulesTile(Settings s, Rect r)
    {
        var (_, _, right, left) = Hands(s);
        SettingsArt.Ruler(new Rect(r.x, r.y, r.width, 74), s.ResetWindowMs, string.Empty, string.Empty, string.Empty, string.Empty);
        // 原来色带下面写排法的名字（标准 · 时间分组）；2026-12-13 用户：严格来说已经没有排法了，改成强弱拍的开关放在最下面
        var y = r.y + 88;
        Label(new Rect(r.x, y, r.width, 20), Lang.T("换手间隔"), 13, Text2);
        Label(new Rect(r.x, y, r.width, 20), Ms(s.ResetWindowMs), 13, Text2, Face.Mono, anchor: TextAnchor.MiddleRight);
        s.ResetWindowMs = Mathf.RoundToInt(_ui.Slider("tileReset", new Rect(r.x - 8, y + 22, r.width + 16, 30), s.ResetWindowMs, 100, 300, 5, v => Ms(v), compact: true));
        y += 66;
        var hands = new[] { right, left };
        var seg = TileRow(r, y, 32, Lang.T("惯用手"), Mathf.Min(r.width - 60, Ui.SegmentedWidth(hands)));
        s.LeftHanded = _ui.Segmented("hand", seg, hands, s.LeftHanded ? 1 : 0) == 1;
        if (AccentApplies(s) && y + 44 + 32 <= r.yMax)
        {
            y += 44;
            var accents = new[] { Lang.T("关闭"), Lang.T("中"), Lang.T("高力度") };
            var row = TileRow(r, y, 32, Lang.T("强弱拍"), Mathf.Min(r.width - 60, Ui.SegmentedWidth(accents)));
            s.Accent = (AccentStrength)_ui.Segmented("tileAccent", row, accents, (int)s.Accent);
        }
    }

    private void CustomTile(Settings s, Overlay overlay, Rect r)
    {
        var artH = Mathf.Min(112, r.height - 170);
        if (artH > 40)
        {
            SettingsArt.EditorArt(new Rect(r.x, r.y, r.width, artH), SettingsArt.KeyLabels(s));
        }

        var y = r.y + Mathf.Max(0, artH) + 12;
        var status = overlay.FingeringStatus;
        var sh = Mathf.Min(WrappedHeight(status, 13, r.width), 54);
        // 点「编辑本关手序」的结果（不在关卡里、打开失败、已打开）显示在说明文字的位置，说明文字先淡出
        // （2026-12-13 用户：首页这里点了没有任何提示）
        var shown = _ui.FeedbackAt(overlay.Feedback, Overlay.EditorArea, new Rect(r.x, y, r.width, r.yMax - 36 - 44 - 8 - y));
        Label(new Rect(r.x, y, r.width, sh), status, 13, With(Text3, 1 - shown), wrap: true, anchor: TextAnchor.UpperLeft);
        y = r.yMax - 36 - 44;
        var sw = new Rect(r.xMax - 44, y + 6, 44, 24);
        Label(new Rect(r.x, y, r.width - 52, 36), Ellipsize(Lang.T("使用专属手序"), 13, r.width - 52), 13, Text2);
        s.UseCustomFingering = _ui.SwitchControl("useCustom", sw, new Rect(r.x, y, r.width, 36), s.UseCustomFingering);
        if (_ui.Button("tileEditor", new Rect(r.x, r.yMax - 36, r.width, 36), Lang.T("编辑本关手序"), "edit", ButtonKind.Primary))
        {
            overlay.OpenEditor();
        }
    }

    private void CalibTile(Settings s, Rect r)
    {
        var value = Signed(s.VisualOffsetMs).Replace(" ms", string.Empty);
        var vw = Measure(value, 52, Face.Display, true).x;
        Label(new Rect(r.x, r.y - 10, vw + 4, 64), value, 52, Text, Face.Display, true);
        Label(new Rect(r.x + vw + 6, r.y + 14, 40, 28), "ms", 15, Text3);
        var steps = new[] { ("−10", -10), ("−1", -1), ("+1", 1), ("+10", 10) };
        var bw = Mathf.Min(52, (r.width - 18) / 4);
        var x = r.x;
        foreach (var (label, delta) in steps)
        {
            if (_ui.Button("tileOff" + delta, new Rect(x, r.yMax - 34, bw, 34), label))
            {
                s.VisualOffsetMs = Mathf.Clamp(s.VisualOffsetMs + delta, -200, 200);
            }

            x += bw + 6;
        }
    }

    private void GeneralTile(Settings s, Rect r)
    {
        var lang = new Rect(r.x, r.y, r.width, 32);
        var hover = _ui.Hover("tileLang", lang);
        Fill(lang, Mix(Surface2, Surface3, hover), 9);
        Stroke(lang, Border, 1, 9);
        Icon(new Vector2(lang.x + 18, lang.center.y), 15, "globe", _ui.Hue);
        Label(new Rect(lang.x + 32, lang.y, lang.width - 40, lang.height), Ellipsize(LanguageName(s), 13, lang.width - 40), 13, Text);
        if (_ui.Click(lang))
        {
            Open(Category.General, null, "lang");
        }

        if (TileToggle("autoUpdate", new Rect(r.x, r.y + 40, r.width, 32), "refresh", Lang.T("自动更新"), s.AutoUpdate))
        {
            s.AutoUpdate = !s.AutoUpdate;
        }

        Label(new Rect(r.x, r.yMax - 18, r.width, 18), Lang.T("版本 {0}", Main.Mod.Info.Version), 12, Text3, Face.Mono);
    }

    // ---------- 搜索 ----------

    private static string ReplayStartName(Settings s) => s.ReplayStartSeconds switch
    {
        <= 0 => Lang.T("从头"),
        5 => Lang.T("死亡前 5 秒"),
        10 => Lang.T("死亡前 10 秒"),
        var n => Lang.T("死亡前 {0} 秒", n),
    };

    /// <summary>可搜索的设置。名字和详情页里一样，Keys 是常见的别的说法（空格隔开）。</summary>
    private static Entry[] Catalog() => new[]
    {
        new Entry("lanes", Category.Look, Lang.T("显示下落面板"), Lang.T("面板 轨道 下落 隐藏"), s => s.ShowLanes, (s, v) => s.ShowLanes = v),
        new Entry("pos", Category.Look, Lang.T("面板位置"), Lang.T("左边 右边 中间 位置 挡住"), Value: LanesSideName),
        new Entry("dir", Category.Look, Lang.T("音符方向"), Lang.T("上落 下落 方向 反向 判定线在上 从下往上 从上往下 倒过来"),
            Value: s => s.NotesUpward ? Lang.T("从下往上") : Lang.T("从上往下")),
        new Entry("style", Category.Look, Lang.T("音符样式"), Lang.T("横条 圆形 箭头 皮肤 外观"), Value: NoteStyleName),
        new Entry("speed", Category.Look, Lang.T("下落速度"), Lang.T("速度 流速 快 慢 看不清"), Value: s => Times(s.LaneSpeed)),
        new Entry("judgeline", Category.Look, Lang.T("判定线位置"), Lang.T("判定线 判定 位置 高度 上移 太低 按键框 接收器"), Value: s => Percent(s.JudgeLineRaise)),
        new Entry("judg", Category.Look, Lang.T("判定提示"), Lang.T("判定 完美 早 晚 准度"), s => s.ShowJudgments, (s, v) => s.ShowJudgments = v),
        new Entry("perfect", Category.Look, Lang.T("显示完美判定"), Lang.T("判定 完美"), s => s.ShowPerfectJudgments, (s, v) => s.ShowPerfectJudgments = v),
        new Entry("taiko", Category.Look, Lang.T("显示太鼓条"), Lang.T("太鼓 横条 滚动 隐藏"), s => s.ShowTaiko, (s, v) => s.ShowTaiko = v),
        new Entry("tpos", Category.Look, Lang.T("太鼓条位置"), Lang.T("上面 下面 位置"), Value: s => s.TaikoAtBottom ? Lang.T("下面") : Lang.T("上面")),
        new Entry("tspeed", Category.Look, Lang.T("太鼓条滚动速度"), Lang.T("速度 太鼓 滚动"), Value: s => Times(s.TaikoSpeed)),
        new Entry("bpm", Category.Look, Lang.T("BPM 与剩余时间"), Lang.T("BPM 时间 剩余"), s => s.ShowBpm, (s, v) => s.ShowBpm = v),
        new Entry("diff", Category.Look, Lang.T("估算难度"), Lang.T("难度 档位 TUF"), s => s.ShowDifficulty, (s, v) => s.ShowDifficulty = v),
        new Entry("realbpm", Category.Look, Lang.T("实际 BPM"), Lang.T("BPM 手速 速度"), s => s.ShowRealBpm, (s, v) => s.ShowRealBpm = v),
        new Entry("chordnum", Category.Look, Lang.T("多押数字"), Lang.T("三押 四押 数字 紫色"), s => s.ShowChordCount, (s, v) => s.ShowChordCount = v),
        new Entry("notevalue", Category.Look, Lang.T("音符时值"), Lang.T("时值 几分音符 分音符 节奏 间隔 三连音 拍子 太鼓 数字"), s => s.ShowNoteValues, (s, v) => s.ShowNoteValues = v),
        new Entry("scale", Category.Look, Lang.T("面板缩放"), Lang.T("大小 尺寸 缩放 太小 太大"), Value: s => Times(s.UiScale)),
        new Entry("shrink", Category.Look, Lang.T("自适应游戏画幅"), Lang.T("画面 挡住 缩小 画幅"), s => s.ShrinkGameView, (s, v) => s.ShrinkGameView = v),
        new Entry("panelop", Category.Look, Lang.T("面板底色不透明度"), Lang.T("透明 底色 背景 挡住"), Value: s => Percent(s.PanelOpacity)),
        new Entry("noteop", Category.Look, Lang.T("音符不透明度"), Lang.T("透明 音符"), Value: s => Percent(s.NoteOpacity)),
        new Entry("keyn", Category.Keys, Lang.T("使用键数"), Lang.T("键数 4K 6K 8K 自动 几键 多K 多键"), Value: s => s.AutoKeyCount ? Lang.T("自动") : s.KeyCount + "K"),
        new Entry("keycaps", Category.Keys, Lang.T("键位"), Lang.T("按键 键位 换键 键盘 DFJK 改键 录键 按键框"), Value: s => KeyBindings.Display(s.KeyLabels)),
        new Entry("hotkey", Category.Keys, Lang.T("打开 / 关闭设置窗口"), Lang.T("快捷键 F8 打开"), Value: s => KeyBindings.Display(s.SettingsHotkey)),
        new Entry("six", Category.Keys, Lang.T("6K 起始档位"), Lang.T("6K 档位 难度"), Value: s => TierName(s.SixKeysFromTier)),
        new Entry("eight", Category.Keys, Lang.T("8K 起始档位"), Lang.T("8K 档位 难度"), Value: s => TierName(s.EightKeysFromTier)),
        new Entry("rstyle", Category.Rules, Lang.T("强弱拍"), Lang.T("排法 标准 时间分组 强弱拍 中 高力度 4K 重音 强拍 弱拍 节奏 分手"), Value: AccentName),
        new Entry("ruler", Category.Rules, Lang.T("时间分组"), Lang.T("节奏分界 分界 色带 三档 慢速 较快 极快 轮指 交替 单点 阈值"), Value: s => Ms(s.ResetWindowMs)),
        new Entry("reset", Category.Rules, Lang.T("换手间隔"), Lang.T("底力 地力 体力 耐力 手速 连打 跟不上 换手 交替 单点 分界 阈值 毫秒 BPM 纵连"), Value: s => Ms(s.ResetWindowMs)),
        new Entry("zoneset", Category.Rules, Lang.T("手区"), Lang.T("一号 二号 主力 辅助 互换 键盘图 4K 6K 8K 多K 改键 食指 中指")),
        new Entry("hand", Category.Rules, Lang.T("惯用手"), Lang.T("左手 右手 左撇子 主手 利手 起手 镜像"), Value: s => s.LeftHanded ? Lang.T("左手") : Lang.T("右手")),
        new Entry("first", Category.Rules, Lang.T("一号键"), Lang.T("一号 二号 食指 中指 主力 辅助 手指 单点 互换 换指"), Value: FirstKeyName),
        new Entry("chordhand", Category.Rules, Lang.T("多押用手"), Lang.T("双押 多押 三押 用手 同手 另一只手 叠键 和弦"), Value: s => s.ChordsOnOtherHand ? Lang.T("另一只手") : Lang.T("同惯用手")),
        new Entry("roll", Category.Rules, Lang.T("极快时同手轮指"), Lang.T("轮指 快 手指 极快 同手 滚键 交互 爆发 外轮 内轮 roll trill"), s => s.UseRoll, (s, v) => s.UseRoll = v),
        new Entry("leftZone", Category.Rules, Lang.T("左手区"), Lang.T("手区 一号 二号 主力 辅助 键位 互换 轮指 内轮 外轮 顺轮 逆轮 连打 外侧 无名指 小指 6K 8K 多K")),
        new Entry("rightZone", Category.Rules, Lang.T("右手区"), Lang.T("手区 一号 二号 主力 辅助 键位 互换 轮指 内轮 外轮 顺轮 逆轮 连打 外侧 无名指 小指 6K 8K 多K")),
        new Entry("jack", Category.Rules, Lang.T("同键最短间隔"), Lang.T("连按 同键 纵连 叠键 jack 最短间隔"), Value: s => Ms(s.JackWindowMs)),
        new Entry("angle", Category.Rules, Lang.T("合成多押的转角"), Lang.T("转角 多押 伪双押 伪多押 双押 三押 合成 角度 小角度"), Value: s => s.ChordAngleDeg.ToString(CultureInfo.InvariantCulture) + "°"),
        new Entry("rebuild", Category.Rules, Lang.T("重新排键"), Lang.T("刷新 重排 重算 没变化 不更新")),
        new Entry("usecustom", Category.Custom, Lang.T("使用专属手序"), Lang.T("手序 专属 文件"), s => s.UseCustomFingering, (s, v) => s.UseCustomFingering = v),
        new Entry("edit", Category.Custom, Lang.T("编辑本关手序"), Lang.T("编辑器 手序 改键 文件夹 快捷方式")),
        new Entry("replaylib", Category.Replay, Lang.T("回放库"), Lang.T("回放 重看 失误 死亡 记录 搜索 关卡 难度 TUF 评级")),
        new Entry("autosave", Category.Replay, Lang.T("自动保存回放"), Lang.T("回放 保存 录制"), s => s.AutoSaveReplays, (s, v) => s.AutoSaveReplays = v),
        new Entry("replayhotkey", Category.Replay, Lang.T("观看回放的快捷键"), Lang.T("回放 快捷键 F7"), Value: s => KeyBindings.Display(s.ReplayHotkey.Trim())),
        new Entry("replaystart", Category.Replay, Lang.T("打开回放时从哪里开始"), Lang.T("回放 开始 起点 死亡前 从头 暂停 快捷键 播放键"), Value: ReplayStartName),
        new Entry("replaybutton", Category.Replay, Lang.T("在结算画面显示观看按钮"), Lang.T("回放 观看 按钮 结算 死亡 通关 挡住 隐藏"), s => s.ShowReplayButton, (s, v) => s.ShowReplayButton = v),
        new Entry("replayfolder", Category.Replay, Lang.T("回放文件夹"), Lang.T("回放 文件夹 文件")),
        new Entry("replaykeep", Category.Replay, Lang.T("每关保留最近的回放"), Lang.T("回放 清理 删除 保留 数量")),
        new Entry("replaydelete", Category.Replay, Lang.T("删除回放"), Lang.T("回放 删除 回收站 文件 不要")),
        new Entry("offset", Category.Calib, Lang.T("画面偏移"), Lang.T("偏移 对不上 延迟 不同步 早 晚"), Value: s => Signed(s.VisualOffsetMs)),
        new Entry("preview", Category.Calib, Lang.T("关卡外播放演示"), Lang.T("演示 预览"), s => s.ShowPreview, (s, v) => s.ShowPreview = v),
        new Entry("sound", Category.Calib, Lang.T("无音乐时播放提示音"), Lang.T("声音 提示音"), s => s.PreviewSound, (s, v) => s.PreviewSound = v),
        new Entry("volume", Category.Calib, Lang.T("提示音音量"), Lang.T("音量 声音"), Value: s => Percent(s.PreviewVolume)),
        new Entry("lang", Category.General, Lang.T("界面语言"), Lang.T("语言 中文 英文"), Value: LanguageName),
        new Entry("autoupdate", Category.General, Lang.T("自动更新"), Lang.T("更新 新版本 下载"), s => s.AutoUpdate, (s, v) => s.AutoUpdate = v),
        new Entry("pacing", Category.General, Lang.T("对齐屏幕刷新"), Lang.T("流畅 卡顿 帧率 刷新率"), s => s.NativeFramePacing, (s, v) => s.NativeFramePacing = v),
        new Entry("wizard", Category.General, Lang.T("设置向导"), Lang.T("向导 引导 新手")),
        new Entry("status", Category.General, Lang.T("运行状态"), Lang.T("不显示 报错 状态 日志")),
        new Entry("qq", Category.General, Lang.T("交流 QQ 群"), Lang.T("QQ 群 交流 反馈"), Value: _ => QqGroup),
    };

    private static bool Matches(string text, string[] words)
    {
        foreach (var word in words)
        {
            if (text.IndexOf(word, StringComparison.OrdinalIgnoreCase) < 0)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>搜索结果：先列相关的问题，再列设置（开关直接改，其余写当前值、点「前往」跳过去）。</summary>
    private void SearchResults(Settings s)
    {
        var words = _query.Trim().Split(new[] { ' ', '　', ',', '，' }, StringSplitOptions.RemoveEmptyEntries);
        var problems = new List<Problem>();
        foreach (var p in Problems())
        {
            if (Matches(p.Title + " " + p.Keys, words))
            {
                problems.Add(p);
            }
        }

        var entries = new List<Entry>();
        foreach (var e in Catalog())
        {
            if (Matches(e.Title + " " + e.Keys + " " + Info(e.Cat).Title, words))
            {
                entries.Add(e);
            }
        }

        var head = _ui.Take(28);
        Label(head, Lang.T("找到 {0} 项", problems.Count + entries.Count), 13, Text3);
        _ui.Gap(4);
        if (problems.Count + entries.Count == 0)
        {
            var r = _ui.Take(120);
            Icon(new Vector2(r.center.x, r.y + 36), 28, "search", Text3);
            Label(new Rect(r.x, r.y + 62, r.width, 24), Lang.T("没有找到相关设置。可换个说法，或清空搜索框从分类进入。"), 14, Text2, anchor: TextAnchor.MiddleCenter);
            return;
        }

        for (var i = 0; i < problems.Count; i++)
        {
            var p = problems[i];
            var r = ResultRow("p" + i, "bulb", Warn, p.Title, Lang.T("遇到问题") + "  ·  " + Info(p.Cat).Title, 0, out var row);
            if (_ui.Click(row))
            {
                Open(p.Cat, p.Tip, p.Flash);
            }
        }

        for (var i = 0; i < entries.Count; i++)
        {
            var e = entries[i];
            var (icon, title, _, color) = Info(e.Cat);
            var toggle = e.Get != null && e.Set != null;
            var go = Lang.T("前往");
            var goW = Ui.ButtonWidth(go, "right");
            var value = e.Value?.Invoke(s);
            var valueW = value == null ? 0 : Mathf.Min(200, Measure(value, 13, Face.Mono).x + 8);
            var controlW = goW + (toggle ? 44 + 16 : valueW > 0 ? valueW + 16 : 0);
            var r = ResultRow("e" + i, icon, color, e.Title, title, controlW, out var row);
            var x = r.x;
            if (toggle)
            {
                _ui.Hue = color;
                var on = e.Get!(s);
                var sw = new Rect(x, r.center.y - 12, 44, 24);
                var now = _ui.SwitchControl("sr" + e.Id, sw, new Rect(sw.x - 6, sw.y - 6, 56, 36), on);
                if (now != on)
                {
                    e.Set!(s, now);
                }

                x += 44 + 16;
                _ui.Hue = Accent;
            }
            else if (value != null)
            {
                Label(new Rect(x, r.y, valueW, r.height), Ellipsize(value, 13, valueW, Face.Mono), 13, Text2, Face.Mono, anchor: TextAnchor.MiddleRight);
                x += valueW + 16;
            }

            if (_ui.Button("go" + e.Id, new Rect(x, r.center.y - 17, goW, 34), go, "right", ButtonKind.Ghost) | _ui.Click(row))
            {
                Open(e.Cat, null, e.Id);
            }
        }
    }

    /// <summary>搜索结果的一行：彩色图标块、名字、灰色的分类，右边留 controlW 给控件。返回控件区，row 是整行（点了进详情页）。</summary>
    private Rect ResultRow(string id, string icon, Color color, string title, string meta, float controlW, out Rect row)
    {
        row = _ui.Take(60);
        var item = new Rect(row.x, row.y + 3, row.width, 54);
        var hover = _ui.Hover("res" + id, item);
        Fill(item, Mix(Surface, Surface2, hover), 12);
        Stroke(item, Mix(Border, With(color, 0.5f), hover), 1, 12);
        var tile = new Rect(item.x + 12, item.y + 10, 34, 34);
        Fill(tile, With(color, 0.16f), 9);
        Icon(tile.center, 17, icon, Color.Lerp(color, Color.white, 0.15f));
        var textW = item.width - 70 - controlW - 16;
        Label(new Rect(item.x + 58, item.y + 7, textW, 22), Ellipsize(title, 15, textW), 15, Text);
        Label(new Rect(item.x + 58, item.y + 29, textW, 18), Ellipsize(meta, 12, textW), 12, Text3);
        row = item;
        return new Rect(item.xMax - 14 - controlW, item.y, controlW, item.height);
    }

    /// <summary>启动时读设置文件出了问题（见 Main.Load）：说清哪些改回了默认值、原文件另存在哪，玩家点「知道了」后不再显示。</summary>
    private void SettingsNoticeCard()
    {
        var notice = Main.SettingsNotice;
        if (notice.Source.Length == 0)
        {
            return;
        }

        var label = Lang.T("知道了");
        _ui.BeginCard("settingsNotice", fill: new Color(0.17f, 0.12f, 0.115f), border: With(Danger, 0.35f));
        var r = _ui.Row("alert", Lang.T("设置文件读取出错"), Lang.T(notice), Ui.ButtonWidth(label, "check"), 36);
        if (_ui.Button("settingsNoticeOk", r, label, "check"))
        {
            Main.SettingsNotice = Message.Empty;
        }

        _ui.EndCard();
    }
}
