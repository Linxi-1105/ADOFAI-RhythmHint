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
/// 上面一排是当前关卡和三张常调数值的小卡片（下落速度直接加减；画面偏移、换手间隔带原来的示意动画和滑条），中间一行「遇到问题？」，
/// 下面七个分区，每区放这一类最常用的两三项，点分区标题进这一类的标签页（标题飞成分类页的大标题），从分类页点「总览」时标题飞回分区。
/// 一页摆全、不上下滚动（2026-12-14 用户）：分区按剩下的高度分，窗口太矮时才滚动。
/// </summary>
internal sealed partial class SettingsWindow
{
    private const float ZoneGap = 16;
    private const float HeroHeight = 164;

    /// <summary>换页进场（页头淡入、各组错开出现）用多久：弹簧预设「换页」的时长（0.35 秒）。</summary>
    private static float PageTime => Motion.Page.Duration;

    // 七个分区的悬停键（按 Category 的顺序，预先拼好）
    private static readonly string[] ZoneKeys = { "zoneLook", "zoneKeys", "zoneRules", "zoneCustom", "zoneReplay", "zoneCalib", "zoneGeneral" };

    // 标题飞行（共享元素）：总览分区标题和分类页大标题之间飞过去、飞回来。坐标都是窗口里的（Ui.ToWindow），不经屏幕坐标
    private string? _flyText;
    private Vector2 _flyTo;
    private bool _flyToKnown;
    private bool _flyBack;        // 从分类页飞回总览：40 号缩到 18 号
    private bool _flying;
    private Vector2 _flyAt;       // 现在画在哪（窗口坐标）和速度：两个方向各一个弹簧
    private Vector2 _flyVelocity;
    private float _flyScale = 1;  // 现在的缩放（40 号为 1）和速度：同一套弹簧参数，和位置一起到
    private float _flyScaleVelocity;
    private float _flyDistance;   // 这一段开始时离终点多远：算落地交叉淡变
    private float _flyClock = -1; // 上一次推进时的界面时钟
    private float _flyBegan;      // 这一段从什么时候开始（界面时钟）：终点一直没画出来时不老停在半空
    private Vector2 _heroTitleAt; // 分类页大标题上一帧画在哪（窗口坐标）：飞回总览时的起点

    // 下落速度变了时数字上下滚动：上一次显示的字、变的时刻、方向
    private readonly Dictionary<string, (string Text, float At, int Dir)> _rolls = new();

    /// <summary>标题正在飞：终点那里先不画标题，快落到时和飞行中的标题交叉淡变。</summary>
    private bool Flying => _flying;

    /// <summary>
    /// 落地交叉淡变：剩下的路程不到这一段的四分之一时，飞行中的淡出、终点的淡入，两边字号排版的细小差别看不出跳。
    /// 按剩下的路程算（不按时间）：中途换了方向也接得上。
    /// </summary>
    private float FlyLanding
    {
        get
        {
            if (!_flyToKnown || _flyDistance < 0.5f)
            {
                return _flyToKnown ? 1 : 0;
            }

            var left = Vector2.Distance(_flyAt, _flyTo) / _flyDistance;
            return Mathf.Clamp01((0.25f - left) / 0.25f);
        }
    }

    /// <summary>换页时内容所在的区域：往右边的标签页走时从右边滑进来，往左从左边（精简动效时不滑）。</summary>
    private Rect PageArea(Rect body, float appear) =>
        new(body.x + Motion.Move(10 * _slideDir * (1 - Motion.SpringEase(appear))), body.y, body.width, body.height);

    /// <param name="viewHeight">总览可见区的高度。</param>
    /// <param name="top">滚动区里内容从哪里排起（上面留白之后）。</param>
    private void Overview(Settings s, Overlay overlay, float viewHeight, float top)
    {
        // 换页时上面一排、遇到问题、每个分区各算一块，错开出现（_ui.PushStagger）
        _ui.PushStagger();
        OverviewHero(s, overlay);
        _ui.PopStagger();
        _ui.Gap(16);
        _ui.PushStagger();
        ProblemRow();
        SectionLabel(Lang.T("全部设置"));
        _ui.PopStagger();
        // 分区用可见区里剩下的高度：减去上边留白（14）、上面已经排的、下边留白（HomeBottom，和左右边距一样）
        Zones(s, overlay, viewHeight - 14 - (_ui.Y - top) - HomeBottom);
    }

    // ---------- 当前关卡和三个数值 ----------

    /// <summary>
    /// 上面一排：左边当前关卡，右边两张小卡片：下落速度（大号数字加减）、换手间隔（原来的节奏分界色带动画和滑条）。
    /// 2026-12-14 用户：换手间隔保留原来的滑条和色带动画；画面偏移的卡片和下面的校准分区重复，去掉（偏移的加减放在校准分区里）。
    /// </summary>
    private void OverviewHero(Settings s, Overlay overlay)
    {
        const float gap = 12;
        var row = _ui.Take(HeroHeight);
        var cardW = Mathf.Clamp((row.width - 360 - gap - 24) / 2, 240, 300);
        var x = row.xMax - (cardW * 2) - gap;
        LevelIdentity(s, overlay, new Rect(row.x, row.y, x - row.x - 24, row.height));
        SpeedCard(s, new Rect(x, row.y, cardW, row.height));
        GapCard(s, new Rect(x + cardW + gap, row.y, cardW, row.height));
    }

    /// <summary>
    /// 常调数值的小卡片底：很淡的白底、右上一团这一项颜色的柔光，悬停时浮起、描边染色；左上小字名字，右上当前值（可没有）。
    /// 悬停时在后方描出下落面板。返回浮起后的卡片。
    /// </summary>
    private Rect TuneCard(string id, Rect r, string label, string? value, Color color)
    {
        var hover = _ui.Hover("tune:" + id, r);
        var card = r; // 悬停不上浮（字按整像素落位，浮 3 像素时一顿一顿），只变亮、描边染色
        Fill(card, With(Color.white, 0.04f + (0.02f * hover)), 20);
        Glow(new Rect(card.xMax - (card.width * 0.72f), card.y - 12, card.width * 0.76f, card.height * 0.8f), With(color, 0.2f + (0.1f * hover)));
        Stroke(card, Mix(With(Color.white, 0.06f), With(color, 0.4f), hover), 1, 20);
        _ui.Point = OverlayPart.Lanes;
        _ui.Mark(null, card);
        _ui.Point = OverlayPart.None;
        Label(new Rect(card.x + 18, card.y + 13, card.width - 120, 24), label, 13, Text3);
        if (value != null)
        {
            Label(new Rect(card.xMax - 118, card.y + 12, 100, 26), value, 16, Text, Face.Mono, true, TextAnchor.MiddleRight);
        }

        return card;
    }

    /// <summary>下落速度：右上加减两颗圆按钮，中间大号数字（变了时上下滚动），底下一道范围条（橙色，带光）。</summary>
    private void SpeedCard(Settings s, Rect r)
    {
        var card = TuneCard("speed", r, Lang.T("下落速度"), null, Accent);
        var value = s.LaneSpeed;
        var step = 0;
        if (RoundButton("dial-:speed", new Rect(card.xMax - 84, card.y + 10, 30, 30), "minus", Accent))
        {
            step = -1;
        }

        if (RoundButton("dial+:speed", new Rect(card.xMax - 48, card.y + 10, 30, 30), "plus", Accent))
        {
            step = 1;
        }

        if (step != 0)
        {
            var next = Mathf.Clamp((float)Math.Round(value + (step * 0.05f), 2), 0.3f, 3f);
            if (!Mathf.Approximately(next, value))
            {
                // 只在点了加减时写回：没动就不碰（手改的、不在刻度上的值保持原样，同 Ui.Slider）
                _rolls["speed"] = (SpeedText(value), Time.unscaledTime, step);
                s.LaneSpeed = next;
                value = next;
            }
        }

        RollNumber("speed", new Vector2(card.x + 16, card.y + 54), SpeedText(value), "×");
        var bar = new Rect(card.x + 18, card.yMax - 28, card.width - 36, 4);
        Fill(bar, With(Color.white, 0.08f), 2);
        var t = Motion.Animate("dialbar:speed", Mathf.InverseLerp(0.3f, 3f, value), Motion.Page);
        var fill = new Rect(bar.x, bar.y, Mathf.Max(4, bar.width * t), 4);
        Glow(new Rect(fill.x - 6, fill.y - 8, fill.width + 12, 20), With(Accent, 0.4f));
        Fill(fill, Accent, 2);
    }

    private static string SpeedText(float v) => v.ToString("0.00", CultureInfo.InvariantCulture);

    /// <summary>大号数字（40 号）：变了时旧的往上（减时往下）滑走、新的从另一边滑进来，0.28 秒；后面跟一个灰色小单位。</summary>
    private void RollNumber(string id, Vector2 at, string text, string unit)
    {
        const int size = 40;
        var num = new Rect(at.x, at.y, Measure(text, size, Face.Display, true).x + 8, 56);
        var saved = Alpha;
        if (!Motion.Reduced && _rolls.TryGetValue(id, out var roll) && Time.unscaledTime - roll.At < 0.28f)
        {
            var p = 1 - Mathf.Pow(1 - ((Time.unscaledTime - roll.At) / 0.28f), 3);
            Alpha = saved * (1 - p);
            Label(new Rect(num.x, num.y - (roll.Dir * 22 * p), num.width + 40, num.height), roll.Text, size, Text, Face.Display, true);
            Alpha = saved * p;
            Label(new Rect(num.x, num.y + (roll.Dir * 22 * (1 - p)), num.width, num.height), text, size, Text, Face.Display, true);
            Alpha = saved;
        }
        else
        {
            Label(num, text, size, Text, Face.Display, true);
        }

        Label(new Rect(num.xMax, num.y + 14, 40, 40), unit, 14, Text3, Face.Mono);
    }

    private const int OffsetNudge = 5; // 校准分区里画面偏移每按一下加减多少毫秒（细调在校准页的滑条）

    /// <summary>换手间隔：右上当前值，中间原来的节奏分界色带（带动画），底下原来的滑条（带加减）。</summary>
    private void GapCard(Settings s, Rect r)
    {
        var card = TuneCard("reset", r, Lang.T("换手间隔"), Ms(s.ResetWindowMs), Purple);
        _ui.Hue = Purple;
        SettingsArt.Ruler(new Rect(card.x + 16, card.y + 40, card.width - 32, 70), s.ResetWindowMs, string.Empty, string.Empty, string.Empty, string.Empty);
        s.ResetWindowMs = Mathf.RoundToInt(_ui.Slider("tileReset", new Rect(card.x + 12, card.yMax - 44, card.width - 24, 36), s.ResetWindowMs, 100, 300, 5,
            v => Ms(v), valueBox: false));
        _ui.Hue = Accent;
    }

    private readonly List<(string Text, Color Color)> _identityTags = new();

    private static string KeyCountText(int keys) => keys switch
    {
        4 => "4K",
        6 => Lang.Experimental("6K"),
        8 => Lang.Experimental("8K"),
        _ => keys.ToString(CultureInfo.InvariantCulture) + "K",
    };

    /// <summary>当前关卡：关卡里写曲名和曲师（左上一颗绿点一呼一吸），关卡外写演示；下面几颗当前状态（键数、强弱拍、估算难度）。曲名太长时缩到 32 号。</summary>
    private void LevelIdentity(Settings s, Overlay overlay, Rect r)
    {
        var snapshot = overlay.Current.Snapshot;
        var inLevel = snapshot != null;
        var eyebrow = inLevel ? Lang.T("当前关卡") : Lang.T("关卡外");
        var dot = new Vector2(r.x + 4, r.y + 16);
        Circle(dot, 4, inLevel ? Ok : Text3);
        if (inLevel && !Motion.Reduced)
        {
            var p = Mathf.Repeat(Time.unscaledTime * 0.7f, 1f);
            Circle(dot, 4 + (7 * p), With(Ok, 0.3f * (1 - p)));
        }

        Label(new Rect(r.x + 16, r.y + 4, r.width - 16, 24), eyebrow, 13, Text2);
        var title = snapshot != null ? Plain(snapshot.Info.Song) : s.ShowPreview ? Lang.T("正在播放演示") : Lang.T("未进入关卡");
        title = title.Length > 0 ? title : Lang.T("当前关卡");
        var size = Measure(title, 40, Face.Display, true).x <= r.width ? 40 : 32;
        Label(new Rect(r.x - 2, r.y + 30, r.width, 56), Ellipsize(title, size, r.width, Face.Display, true), size, Text, Face.Display, true);
        var sub = snapshot != null ? Plain(snapshot.Info.Artist) : Lang.T("进入关卡后，这里显示本关的曲名与状态。");
        FitLabel(new Rect(r.x, r.y + 88, r.width, 24), sub, 14, Text2);

        var tags = _identityTags; // 复用同一个列表，不每个界面事件新建
        tags.Clear();
        tags.Add((KeyCountText(overlay.Frame.Keys), Blue));
        if (s.AutoKeyCount)
        {
            tags.Add((Lang.Experimental(Lang.T("自动选择键数")), Blue));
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
            var w = Measure(text, 12).x + 30;
            if (x + w > r.xMax)
            {
                break;
            }

            var chip = new Rect(x, r.y + 126, w, 30);
            Fill(chip, With(Color.white, 0.05f), 10);
            Circle(new Vector2(chip.x + 13, chip.center.y), 3.5f, color);
            Label(new Rect(chip.x + 22, chip.y, w - 24, chip.height), text, 12, Text2);
            x += w + 8;
        }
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
        var r = _ui.Take(22);
        var w = Measure(text, 13).x;
        Label(new Rect(r.x, r.y, w + 4, r.height), text, 13, Text3);
        Fill(new Rect(r.x + w + 14, r.center.y, r.width - w - 14, 1), With(Color.white, 0.07f));
        _ui.Gap(12);
    }

    // ---------- 七个分区 ----------

    /// <summary>
    /// 七个分区，四列两行：显示占上面一行的两格，按键、排键各一格；下面一行专属手序、回放、校准、通用。
    /// 两行平分 room（可见区里剩下的高度），不矮于 206（里面放得下）、不高于 236。
    /// </summary>
    private void Zones(Settings s, Overlay overlay, float room)
    {
        var colW = (_ui.Width - (ZoneGap * 3)) / 4;
        var rowH = Mathf.Clamp((room - ZoneGap) / 2, 206, 236);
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
        _ui.PushStagger();
        try
        {
            ZoneBody(r, c, content);
        }
        finally
        {
            _ui.PopStagger();
        }
    }

    private void ZoneBody(Rect r, Category c, Action<Rect> content)
    {
        var (icon, title, _, color) = Info(c);
        _ui.Hue = color;
        var hover = _ui.Hover(ZoneKeys[(int)c], r);
        var z = r; // 悬停不上浮，只变亮、描边染色
        Fill(z, With(Color.white, 0.035f + (0.02f * hover)), 22);
        Glow(new Rect(z.x - 90, z.y - 110, Mathf.Min(360, z.width * 1.1f), 240), With(color, 0.2f + (0.08f * hover)));
        Stroke(z, Mix(With(Color.white, 0.055f), With(color, 0.4f), hover), 1, 22);

        var tile = new Rect(z.x + 18, z.y + 16, 34, 34);
        Fill(tile, With(color, 0.2f), 11);
        Icon(tile.center, 18, icon, Color.Lerp(color, Color.white, 0.2f));
        // 标题、「试验性」标签和右边「全部 N 项」排一行，标题优先完整显示（2026-12-14 截图验收：英文「Replay」被截成「Rep...」）：
        // 放不下时先把「全部 N 项」缩成只剩箭头；标签挪到标题下面一行（小一号）；标题再放不下才换小一号的字，最后才截断。
        // 标题飞行按完整的标题、原来的位置对位
        var tag = c == Category.Replay ? Lang.T("试验性") : null;
        var tagW = tag != null ? Measure(tag, 11, Face.Body, true).x + 14 + 10 : 0;
        var tw = Measure(title, 18, Face.Display, true).x;
        var all = CatalogAllText(c);
        var aw = Measure(all, 13).x;
        var titleX = tile.xMax + 12;
        var showAll = titleX + tw + tagW + 12 <= z.xMax - 20 - aw - 16;
        var allRect = showAll ? new Rect(z.xMax - 20 - aw - 16, tile.y, aw + 18, tile.height) : new Rect(z.xMax - 20 - 18, tile.y, 18, tile.height);
        var space = allRect.x - 12 - titleX;
        var tagBelow = tag != null && tw + tagW > space;
        var (titleSize, titleFace) = tw <= space ? (18, Face.Display)
            : Measure(title, 15, Face.Body, true).x <= space ? (15, Face.Body)
            : (13, Face.Body);
        var shownW = Mathf.Min(Measure(title, titleSize, titleFace, true).x, space);
        var titleRect = new Rect(titleX, tile.center.y - 12.6f - (tagBelow ? 7 : 0), Mathf.Max(0, shownW) + 4, 25.2f);
        var landed = FlyTarget(titleRect, title);
        if (landed > 0.001f)
        {
            var savedAlpha = Alpha;
            Alpha *= landed;
            Label(titleRect, Ellipsize(title, titleSize, shownW + 1, titleFace, true), titleSize, Text, titleFace, true);
            Alpha = savedAlpha;
        }

        if (tag != null)
        {
            if (tagBelow)
            {
                Label(new Rect(titleX, titleRect.yMax - 3, space, 14), tag, 11, Warn, bold: true); // 标题下面一行，只写字不画底，省地方
            }
            else
            {
                Ui.Tag(new Vector2(titleRect.x + Mathf.Max(0, shownW) + 10, tile.center.y - 10), tag, Warn);
            }
        }

        if (showAll)
        {
            Label(new Rect(allRect.x, allRect.y, aw + 4, allRect.height), all, 13, Mix(Text3, color, hover));
        }

        Icon(new Vector2(allRect.xMax - 4 + Motion.Move(2 * hover), allRect.center.y), 14, "right", Mix(Text3, color, hover));

        content(new Rect(z.x + 20, z.y + 62, z.width - 40, z.height - 62 - 16));
        if (_ui.Click(z))
        {
            Open(c, null);
            StartFly(titleRect, title);
        }
    }

    private void LookZone(Settings s, Rect r)
    {
        var w = (r.width - 20) / 3;
        if (TileToggle("lanes", new Rect(r.x, r.y, w, 34), "lanes", Lang.T("下落面板"), s.ShowLanes))
        {
            s.ShowLanes = !s.ShowLanes;
        }

        if (TileToggle("taiko", new Rect(r.x + w + 10, r.y, w, 34), "drum", Lang.T("太鼓条"), s.ShowTaiko))
        {
            s.ShowTaiko = !s.ShowTaiko;
        }

        if (TileToggle("bpm", new Rect(r.x + ((w + 10) * 2), r.y, w, 34), "gauge", Lang.T("BPM 框"), s.ShowBpm))
        {
            s.ShowBpm = !s.ShowBpm;
        }

        var half = (r.width - 28) / 2;
        var labels = TileLabels();
        var pos = labels.Pos;
        var shapes = labels.Shapes;
        var y = r.y + 46;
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

        var arrows = Arrows;
        var dir = TileRow(new Rect(r.x, 0, half, 0), y + 46, 36, Lang.T("音符方向"), Ui.SegmentedWidth(arrows));
        s.NotesUpward = _ui.Segmented("tileDir", dir, arrows, s.NotesUpward ? 1 : 0) == 1;

        // 面板缩放（2026-12-14 用户：音符方向右边这块空着，放一条整体的缩放条）：同一行左边名字，右边一条不带加减的滑条、最右写当前倍数
        var scale = TileRow(new Rect(r.x + half + 28, 0, half, 0), y + 46, 36, Lang.T("面板缩放"), half - 84);
        Label(new Rect(scale.xMax - 46, scale.y, 46, scale.height), Times(s.UiScale), 12, Text, Face.Mono, true, TextAnchor.MiddleRight);
        s.UiScale = _ui.Slider("tileScale", new Rect(scale.x, scale.y, scale.width - 54, scale.height), s.UiScale, 0.5f, 2f, 0.05f, Times, compact: true,
            valueBox: false);
    }

    private static readonly string[] Arrows = { "↓", "↑" };
    private (string[] Pos, string[] Shapes, string[] Modes, string[] Accents) _tileLabels;
    private string? _tileLabelsLanguage;

    /// <summary>拼板里分段选择的选项文字：界面语言没变时不重建（原来每帧新建几个数组，2026-12-14 验收）。</summary>
    private (string[] Pos, string[] Shapes, string[] Modes, string[] Accents) TileLabels()
    {
        if (!string.Equals(_tileLabelsLanguage, Lang.Current, StringComparison.Ordinal))
        {
            _tileLabelsLanguage = Lang.Current;
            _tileLabels = (new[] { Lang.T("左边"), Lang.T("中间"), Lang.T("右边") }, new[] { Lang.T("横条"), Lang.T("圆形"), Lang.T("箭头") },
                new[] { Lang.T("自动"), "4K", "6K", "8K" }, new[] { Lang.T("关闭"), Lang.T("中"), Lang.T("高力度") });
        }

        return _tileLabels;
    }

    private void KeysZone(Settings s, Overlay overlay, Rect r)
    {
        var modes = TileLabels().Modes;
        var selected = s.AutoKeyCount ? 0 : Array.IndexOf(KeyLayout.Modes, s.KeyCount) + 1;
        var picked = _ui.Segmented("keyn", new Rect(r.x, r.y, r.width, 36), modes, selected);
        if (picked != selected)
        {
            SetKeyCount(s, picked);
        }

        FitLabel(new Rect(r.x, r.y + 36, r.width, 20), Lang.T("自动、6K、8K 为实验性功能"), 11, Warn);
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
            var accents = TileLabels().Accents;
            // 在窄拼板里把实验性标记放到第二行，避免挤压强弱拍的三个选项。
            var width = Mathf.Min(r.width - 70, Ui.SegmentedWidth(accents));
            var row = new Rect(r.xMax - width, r.y + 50, width, 36);
            FitLabel(new Rect(r.x, row.y, r.width - width - 8, 19), Lang.T("强弱拍"), 13, Text2);
            FitLabel(new Rect(r.x, row.y + 19, r.width - width - 8, 17), Lang.T("实验性"), 11, Warn);
            s.Accent = (AccentStrength)_ui.Segmented("tileAccent", row, accents, (int)s.Accent);
        }
    }

    private void CustomZone(Settings s, Overlay overlay, Rect r)
    {
        // 点「编辑本关手序」的结果（不在关卡里、打开失败、已打开）显示在说明文字的位置，说明文字先淡出（2026-12-13 用户：首页这里点了没有任何提示）
        var status = new Rect(r.x, r.y, r.width, 40);
        var shown = _ui.FeedbackAt(overlay.Feedback, Overlay.EditorArea, status);
        FitLabel(status, overlay.FingeringStatus, 13, With(Text3, 1 - shown));
        var sw = new Rect(r.xMax - 46, r.y + 54, 46, 26);
        FitLabel(new Rect(r.x, r.y + 50, r.width - 56, 34), Lang.T("使用专属手序"), 14, Text2);
        s.UseCustomFingering = _ui.SwitchControl("useCustom", sw, new Rect(r.x, r.y + 50, r.width, 34), s.UseCustomFingering);
        var label = overlay.EditorLabel;
        if (_ui.Button("tileEditor", new Rect(r.x, r.yMax - 38, r.width, 38), label, "edit"))
        {
            overlay.OpenEditor();
        }
    }

    /// <summary>校准分区：画面偏移（右边两颗加减圆按钮，每下 <see cref="OffsetNudge"/> 毫秒）、关卡外播放演示。</summary>
    private void CalibZone(Settings s, Rect r)
    {
        var step = 0;
        if (RoundButton("dial-:offset", new Rect(r.xMax - 60, r.y + 3, 28, 28), "minus", Teal))
        {
            step = -1;
        }

        if (RoundButton("dial+:offset", new Rect(r.xMax - 28, r.y + 3, 28, 28), "plus", Teal))
        {
            step = 1;
        }

        if (step != 0)
        {
            s.VisualOffsetMs = Mathf.Clamp(s.VisualOffsetMs + (step * OffsetNudge), -200, 200);
        }

        var value = Signed(s.VisualOffsetMs);
        var vw = Measure(value, 15, Face.Mono, true).x;
        FitLabel(new Rect(r.x, r.y, r.width - 76 - vw, 34), Lang.T("画面偏移"), 14, Text2);
        Label(new Rect(r.x, r.y, r.width - 70, 34), value, 15, Text, Face.Mono, true, TextAnchor.MiddleRight);
        var sw = new Rect(r.xMax - 46, r.y + 54, 46, 26);
        FitLabel(new Rect(r.x, r.y + 50, r.width - 56, 34), Lang.T("关卡外播放演示"), 14, Text2);
        s.ShowPreview = _ui.SwitchControl("tilePreview", sw, new Rect(r.x, r.y + 50, r.width, 34), s.ShowPreview);
    }

    private void GeneralZone(Settings s, Rect r)
    {
        var lang = new Rect(r.x, r.y, r.width, 36);
        var hover = _ui.Hover("tileLang", lang);
        Fill(lang, With(Color.white, 0.05f + (0.03f * hover)), 12);
        Icon(new Vector2(lang.x + 18, lang.center.y), 15, "globe", _ui.Hue);
        FitLabel(new Rect(lang.x + 34, lang.y, lang.width - 42, lang.height), LanguageName(s), 14, Text);
        if (_ui.Click(lang))
        {
            Open(Category.General, null, "lang");
        }

        var modes = new[] { Lang.T("完整"), Lang.T("精简") };
        var seg = TileRow(r, r.y + 50, 36, Lang.T("界面动效"), Mathf.Min(r.width - 90, Ui.SegmentedWidth(modes)));
        s.ReduceMotion = _ui.Segmented("tileMotion", seg, modes, s.ReduceMotion ? 1 : 0) == 1;
    }

    // ---------- 标题飞行 ----------

    /// <summary>点分区时：标题从分区（18 号）飞到分类页大标题（40 号）。终点等分类页画大标题时记下（<see cref="FlyTarget"/>）。精简动效时不飞。</summary>
    private void StartFly(Rect titleRect, string title)
    {
        if (!Motion.Reduced)
        {
            BeginFly(title, _ui.ToWindow(titleRect.position), false);
        }
    }

    /// <summary>从分类页点「总览」时：大标题从分类页飞回它的分区（40 号缩到 18 号），起点是上一帧大标题的位置（2026-12-14 用户：回到总览时没有飞回去）。</summary>
    private void StartFlyBack(string title)
    {
        if (!Motion.Reduced)
        {
            BeginFly(title, _heroTitleAt, true);
        }
    }

    /// <summary>
    /// 开始一段飞行。正在飞的时候又换了（刚点进分类马上返回）：不从头重播，从现在画的位置、缩放和速度接着飞向新的终点（苹果手感的关键：可以打断、保留速度）。
    /// </summary>
    private void BeginFly(string title, Vector2 from, bool back)
    {
        if (!_flying || _flyText != title)
        {
            _flyAt = from;
            _flyVelocity = Vector2.zero;
            _flyScale = back ? 1 : Small;
            _flyScaleVelocity = 0;
        }

        _flyText = title;
        _flyBack = back;
        _flyToKnown = false;
        _flying = true;
        _flyClock = Motion.Now;
        _flyBegan = Motion.Now;
        _slideDir = 0; // 标题飞的时候内容不左右滑，免得终点跟着动
    }

    private const float Small = 18f / 40f; // 总览分区标题（18 号）相对分类页大标题（40 号）的大小

    /// <summary>
    /// 这个标题要画在 titleRect：正在飞向这里时记下终点（窗口坐标）。返回终点这份标题这一帧显示多少（0–1）：
    /// 没在飞时是 1；飞行中是 0，最后一段淡入（同时飞行中的那份淡出）。
    /// </summary>
    private float FlyTarget(Rect titleRect, string title)
    {
        if (!Flying || _flyText != title)
        {
            return 1;
        }

        var to = _ui.ToWindow(titleRect.position);
        if (!_flyToKnown)
        {
            _flyDistance = Vector2.Distance(_flyAt, to);
        }

        _flyTo = to;
        _flyToKnown = true;
        return FlyLanding;
    }

    /// <summary>
    /// 在窗口最上层画飞行中的标题：位置从起点移到终点，大小在 18 号和 40 号之间（2026-12-14 用户：要苹果那种动画曲线；定为 smooth，0.38 秒、弹性 0）。
    /// 位置的两个方向和缩放各一个弹簧（<see cref="Motion.TitleFly"/>），参数相同、一起到位；按界面动画时钟推进（卡住的一帧不让标题瞬移），
    /// 离终点不到 0.1 像素、速度接近 0 时停下。剩下四分之一路程时和终点的标题交叉淡变。
    /// 以前试过的：0.46 秒 1 − (1 − p)^4、0.5 秒 cubic-bezier(0.4, 0, 0.2, 1)（Material 的，不是苹果的）、0.3 秒 cubic-bezier(0.2, 0, 0, 1)，用户都说不对。
    /// 字按 40 号排一次，用 GUI.matrix 以字的左上角为中心缩放（字号不随动画一档一档地跳），位置按小数像素走。
    /// GUI.matrix 作用在加上窗口位置以后的坐标上，缩放中心要加上窗口的位置（原来只用标题在窗口里的位置，飞行途中偏到窗口左上方，2026-12-14 用户截图）。
    /// </summary>
    private void DrawFly()
    {
        if (!_flying || _flyText == null || !Repaint)
        {
            return;
        }

        if (_flyToKnown)
        {
            var now = Motion.Now;
            var dt = Mathf.Max(0, now - _flyClock);
            _flyClock = now;
            if (dt > 0)
            {
                var spec = Motion.TitleFly;
                Motion.Step(ref _flyAt.x, ref _flyVelocity.x, _flyTo.x, spec, dt);
                Motion.Step(ref _flyAt.y, ref _flyVelocity.y, _flyTo.y, spec, dt);
                Motion.Step(ref _flyScale, ref _flyScaleVelocity, _flyBack ? Small : 1, spec, dt);
            }

            if (Vector2.Distance(_flyAt, _flyTo) < 0.1f && _flyVelocity.magnitude < 1f && Mathf.Abs(_flyScaleVelocity) < 0.01f)
            {
                _flying = false; // 到了：终点那份标题已经完全淡入
                return;
            }
        }
        else
        {
            // 终点还没量到（分类页下一帧才画大标题）：原地等，不推进；0.3 秒还没画出来（换到了搜索页这类）就不飞了
            _flyClock = Motion.Now;
            if (Motion.Now - _flyBegan > 0.3f)
            {
                _flying = false;
                return;
            }
        }

        var pivot = new Vector3(_rect.x + _flyAt.x, _rect.y + _flyAt.y, 0);
        var saved = GUI.matrix;
        var savedAlpha = Alpha;
        GUI.matrix = saved * Matrix4x4.Translate(pivot) * Matrix4x4.Scale(new Vector3(_flyScale, _flyScale, 1)) * Matrix4x4.Translate(-pivot);
        Alpha *= 1 - FlyLanding;
        Label(new Rect(_flyAt.x, _flyAt.y, 900, 56), _flyText, 40, Text, Face.Display, true);
        Alpha = savedAlpha;
        GUI.matrix = saved;
    }

    private static readonly Dictionary<string, string> PlainTexts = new();

    /// <summary>去掉关卡里的富文本标签：按原文记下结果（总览每帧都画曲名、曲师，原来每帧跑一遍正则，2026-12-14 验收）。</summary>
    private static string Plain(string text)
    {
        text ??= string.Empty;
        if (!PlainTexts.TryGetValue(text, out var plain))
        {
            if (PlainTexts.Count > 256)
            {
                PlainTexts.Clear();
            }

            plain = Regex.Replace(text, "<[^>]*>", string.Empty).Trim();
            PlainTexts[text] = plain;
        }

        return plain;
    }
}
