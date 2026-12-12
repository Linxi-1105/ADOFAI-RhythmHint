using System;
using System.Collections.Generic;
using System.Globalization;
using RhythmHint.Core;
using UnityEngine;

namespace RhythmHint;

/// <summary>
/// 回放的界面（第四版原型，以第一轮效果图 C 版为骨架，2026-12-09 用户定下）：顶部居中的回放标记，
/// 底部控制栏（偏差曲线进度条、播放键、时间、上一处 / 下一处失误、倍速档位、退出回放），右侧常驻卡片（这一下、整局偏差分布、统计），
/// 播完时的本局总结。只画在游戏画面里（提示面板让出去的部分不画）。按 1280×720 设计，按屏幕高度缩放。
/// IMGUI 画的界面游戏的 uGUI 看不见，底下垫透明挡板（同设置窗口），点控制栏不会点到游戏自己的按钮。
/// </summary>
internal sealed partial class ReplayHud : MonoBehaviour
{
    private static readonly Color Surface = new(18 / 255f, 19 / 255f, 23 / 255f, 0.86f);
    private static readonly Color Surface2 = new(26 / 255f, 28 / 255f, 33 / 255f, 0.96f);
    private static readonly Color Tint = new(1, 1, 1, 0.045f);
    private static readonly Color Tint2 = new(1, 1, 1, 0.08f);
    private static readonly Color Text1 = new(0.95f, 0.953f, 0.96f);
    private static readonly Color Text2 = new(0.667f, 0.69f, 0.73f);
    private static readonly Color Text3 = new(0.43f, 0.455f, 0.5f);
    private static readonly Color Accent = new(0.96f, 0.47f, 0.16f);
    private static readonly Color Accent2 = new(1f, 0.61f, 0.36f);

    /// <summary>一行里几项之间的空隙（全角空格）。</summary>
    private const string Gap = "\u3000";

    private static bool _cardOpen = true;

    private static Message? _notice;

    private static float _noticeAt = -100;

    private InputShield? _barShield;
    private InputShield? _cardShield;
    private InputShield? _hintShield;
    private Rect? _hintRect;
    private float _hintSince = -1;
    private bool _cursorForced;
    private Texture2D? _timeline;
    private ReplayRecording? _timelineFor;
    private int _timelineWidth;
    private float _lastActivity;
    private Vector3 _lastMouse;
    private float _shown;
    private double? _hoverTime;
    private bool _dragging;
    private float _s = 1;

    /// <summary>Tab：收起或展开右侧卡片。</summary>
    public static void ToggleCard() => _cardOpen = !_cardOpen;

    /// <summary>在游戏画面顶部显示一句说明（约 3 秒），同时写日志（例如按 F7 时为什么不能播放）。</summary>
    public static void Notice(Message message)
    {
        _notice = message;
        _noticeAt = Time.unscaledTime;
        Main.Mod.Logger.Log("回放：" + message);
    }

    private void Awake()
    {
        _barShield = new InputShield(transform);
        _cardShield = new InputShield(transform);
        _hintShield = new InputShield(transform);
    }

    /// <summary>
    /// 鼠标正停在死亡、通关画面的「观看这一局」按钮上：这时游戏的「按任意键重来」不算（点按钮的这一下鼠标也是游戏按键，
    /// 见 ReplayHooks.AnyValidInputPostfix）。
    /// </summary>
    internal static bool PointerOverButton { get; private set; }

    private void OnDestroy()
    {
        if (_timeline != null)
        {
            Destroy(_timeline);
        }
    }

    // 临时：测试版里超过 50 毫秒记日志（FrameLog.Slow）
    private void Update()
    {
        var slow = FrameLog.Start();
        try
        {
            UpdateBody();
        }
        finally
        {
            FrameLog.Slow("ReplayHud.Update", slow);
        }
    }

    private void UpdateBody()
    {
        var hint = !ReplayPlayer.Active && WantsHint();
        _hintSince = hint ? (_hintSince < 0 ? Time.unscaledTime : _hintSince) : -1;
        if (!hint)
        {
            _hintRect = null;
        }

        _hintShield?.Cover(_hintRect);
        var mouse = Input.mousePosition;
        PointerOverButton = _hintRect is Rect r && r.Contains(new Vector2(mouse.x, Screen.height - mouse.y));
        if (!ReplayPlayer.Active)
        {
            _shown = 0;
            _barShield?.Cover(null);
            _cardShield?.Cover(null);
            ShowCursor(hint);
            return;
        }

        if (Input.mousePosition != _lastMouse || Input.anyKeyDown)
        {
            _lastMouse = Input.mousePosition;
            _lastActivity = Time.unscaledTime;
        }

        // 鼠标不动 2.5 秒后控制栏和标题淡出；暂停、播完、正在拖进度条时一直显示
        var wantShown = ReplayPlayer.Paused || ReplayPlayer.Ended || ReplayPlayer.Busy || _dragging || Time.unscaledTime - _lastActivity < 2.5f;
        _shown = Mathf.MoveTowards(_shown, wantShown ? 1 : 0, Time.unscaledDeltaTime / 0.3f);
        ShowCursor(wantShown);
    }

    /// <summary>
    /// 回放的控制栏、死亡画面的按钮要用鼠标点：游戏设置了「游玩时隐藏光标」时关卡里看不到光标，这时由这里显示出来，
    /// 控制栏淡出、离开回放和死亡画面后再藏回去（只藏这里显示出来的，游戏自己显示的不动）。
    /// </summary>
    private void ShowCursor(bool wanted)
    {
        if (wanted && !Cursor.visible)
        {
            Cursor.visible = true;
            _cursorForced = true;
        }
        else if (!wanted && _cursorForced)
        {
            Cursor.visible = false;
            _cursorForced = false;
        }
    }

    // 临时：测试版里超过 50 毫秒记日志（FrameLog.Slow）
    private void OnGUI()
    {
        var slow = FrameLog.Start();
        try
        {
            OnGUIBody();
        }
        finally
        {
            FrameLog.Slow("ReplayHud.OnGUI", slow);
        }
    }

    private void OnGUIBody()
    {
        GUI.depth = 101; // 画在提示面板（100）底下：面板放在游戏画面中间时盖得住控制栏，设置窗口照样在最上面
        var active = ReplayPlayer.Active && ReplayPlayer.Recording != null && ReplayPlayer.Analysis != null;
        var noticeAge = Time.unscaledTime - _noticeAt;
        var hint = !active && WantsHint();
        if (!active && noticeAge > 3.2f && !hint)
        {
            return;
        }

        try
        {
            WindowSkin.Ensure();
            var saved = WindowSkin.Alpha;
            var area = GameArea();
            _s = Mathf.Clamp(area.height / 720f, 0.6f, 2.5f);
            if (active)
            {
                Draw(area, ReplayPlayer.Recording!, ReplayPlayer.Analysis!);
            }
            else if (hint)
            {
                DrawHint(area);
            }

            if (noticeAge <= 3.2f && _notice != null)
            {
                WindowSkin.Alpha = Mathf.Clamp01((3.2f - noticeAge) / 0.3f) * Mathf.Clamp01(noticeAge / 0.12f);
                DrawNotice(area, Lang.T(_notice));
            }

            WindowSkin.Alpha = saved;
        }
        catch (Exception ex) when (ex is not ExitGUIException)
        {
            if (!_failed)
            {
                _failed = true;
                Main.Mod.Logger.Error($"回放：画界面出错（之后不再记录）：{ex}");
            }
        }
    }

    private bool _failed;

    /// <summary>游戏画面所在的区域（提示面板让出去的部分不算）。</summary>
    private static Rect GameArea()
    {
        var margins = Main.Overlay != null ? Main.Overlay.GameMargins : default;
        return new Rect((float)margins.Left, (float)margins.Top, Screen.width - (float)(margins.Left + margins.Right), Screen.height - (float)(margins.Top + margins.Bottom));
    }

    /// <summary>死亡、通关画面上放「观看这一局」按钮（这一关刚录到一局、回放能用时）。</summary>
    private static bool WantsHint() =>
        ReplayController.State is "Fail" or "Fail2" or "Won"
        && ReplayPatches.PlayReady
        && ReplayRecorder.Last is { AsyncInput: true } last
        && string.Equals(last.LevelPath, ReplayController.LevelPath, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// 死亡、通关画面的「观看这一局」按钮（2026-12-09 用户：原来底部居中的小提示位置不好、要能用鼠标点、样子要好看；
    /// 看了效果图选了方案 B）：游戏画面下方居中一颗橙色胶囊按钮（播放三角、标题、快捷键键帽），下面一行小字写这一局怎么结束的。
    /// 进死亡画面后稍等一下再从下往上淡入。
    /// </summary>
    private void DrawHint(Rect area)
    {
        var last = ReplayRecorder.Last!;
        var age = Time.unscaledTime - _hintSince;
        var t = Mathf.Clamp01((age - 0.35f) / 0.3f);
        var ease = 1 - ((1 - t) * (1 - t));
        if (t <= 0)
        {
            _hintRect = null;
            return;
        }

        var title = Lang.T("观看这一局");
        var sub = last.Result.StartsWith("died", StringComparison.Ordinal)
            ? Lang.T("死亡于第 {0} 块", last.EndFloor) + Gap + Lang.T("进度 {0}%", (Progress(last) * 100).ToString("0.0", CultureInfo.InvariantCulture))
            : last.Accuracy > 0 ? Lang.T("已通关") + Gap + Lang.T("准确率") + " " + (last.Accuracy * 100).ToString("0.00", CultureInfo.InvariantCulture) + "%" : Lang.T("已通关");
        var key = ReplayController.Hotkey != KeyCode.None ? KeyBindings.Display(Main.Settings.ReplayHotkey.Trim()) : string.Empty;
        var titleSize = Font(15);
        var keySize = Font(11.5f);
        var subSize = Font(11.5f);
        var titleWidth = MeasureText(title, titleSize, WindowSkin.Face.Body, true).x;
        var keyWidth = key.Length > 0 ? MeasureText(key, keySize, WindowSkin.Face.Display, true).x + S(20) : 0;
        var h = S(46);
        var w = S(18) + S(11) + S(10) + titleWidth + (keyWidth > 0 ? S(10) + keyWidth + S(8) : S(18));
        var lift = S(8) * (1 - ease);
        var r = new Rect(area.center.x - (w / 2), area.yMax - S(96) - h + lift, w, h);
        _hintRect = r;
        var hover = Hover(r);
        var ink = new Color(0.1f, 0.05f, 0.01f);
        WindowSkin.Alpha = ease;
        WindowSkin.Glow(new Rect(r.x - S(18), r.y - S(14), r.width + S(36), r.height + S(28)), new Color(Accent.r, Accent.g, Accent.b, hover ? 0.6f : 0.42f));
        WindowSkin.Shadow(r, S(20), 0.5f, S(6));
        WindowSkin.Fill(r, hover ? Accent2 : Accent, h / 2);
        WindowSkin.Icon(new Vector2(r.x + S(18) + S(5.5f), r.center.y), S(15), "play", ink);
        var textX = r.x + S(18) + S(11) + S(10);
        Text(new Rect(textX, r.y, titleWidth + S(4), r.height), title, titleSize, ink, WindowSkin.Face.Body, true);
        if (keyWidth > 0)
        {
            var cap = new Rect(r.xMax - S(8) - keyWidth, r.center.y - S(15), keyWidth, S(30));
            WindowSkin.Fill(cap, new Color(ink.r, ink.g, ink.b, 0.18f), S(15));
            WindowSkin.Stroke(cap, new Color(ink.r, ink.g, ink.b, 0.28f), S(1), S(15));
            Text(cap, key, keySize, ink, WindowSkin.Face.Display, true, TextAnchor.MiddleCenter);
        }

        var subWidth = MeasureText(sub, subSize).x;
        Text(new Rect(area.center.x - (subWidth / 2) - S(2), r.yMax + S(8), subWidth + S(4), S(18)), sub, subSize, Text2);
        if (Clicked(r))
        {
            ReplayController.StartLast();
        }
    }

    private static double Progress(ReplayRecording recording) =>
        recording.FloorCount > 1 ? Math.Min(1, recording.EndFloor / (double)(recording.FloorCount - 1)) : 0;

    private void DrawNotice(Rect area, string text)
    {
        var size = Font(12.5f);
        var w = MeasureText(text, size).x + S(32);
        var r = new Rect(area.center.x - (w / 2), area.y + S(20), w, S(32));
        WindowSkin.Shadow(r, S(10), 0.35f, S(3));
        WindowSkin.Fill(r, Surface2, S(10));
        Text(r, text, size, Text1, anchor: TextAnchor.MiddleCenter);
    }

    private void Draw(Rect area, ReplayRecording recording, ReplayAnalysis analysis)
    {
        var now = ReplayPlayer.Now;
        var length = Math.Max(recording.SongLength, recording.EndT + 1);

        var bar = BarRect(area);
        var card = _cardOpen && !ReplayPlayer.Ended ? CardRect(area, analysis) : (Rect?)null;
        _barShield?.Cover(_shown > 0.05f ? bar : null);
        _cardShield?.Cover(card);

        WindowSkin.Alpha = _shown;
        DrawTitle(area, recording);
        DrawBar(bar, recording, analysis, now, length);
        WindowSkin.Alpha = 1;
        if (card is Rect cardRect)
        {
            DrawCard(cardRect, analysis, now);
        }

        DrawTileLabels(analysis, now);
        if (ReplayPlayer.Ended)
        {
            DrawSummary(area, recording, analysis);
        }
    }

    private float S(float v) => v * _s;

    /// <summary>字号（按 1280×720 设计，跟画面一起缩放成屏幕像素）。</summary>
    private int Font(float size) => Mathf.Max(8, Mathf.RoundToInt(size * _s));

    private static readonly GUIContent TextContent = new();
    private static readonly Dictionary<(string, int, WindowSkin.Face, bool), Vector2> TextSizes = new();
    private static GUIStyle? _textStyle;

    /// <summary>
    /// 回放界面的字：借设置窗口的字体，按屏幕像素的字号画（不用 WindowSkin.Label：它把字号归到窗口的几档，
    /// 正文最大 15、标题直接跳到 25、52，回放界面按屏幕缩放后正文变小、数字变大，2026-12-09 实测控制栏的倍速挤在一起）。
    /// </summary>
    private static GUIStyle TextStyle(int size, WindowSkin.Face face, bool bold, TextAnchor anchor)
    {
        _textStyle ??= new GUIStyle(GUI.skin.label) { padding = new RectOffset(0, 0, 0, 0), margin = new RectOffset(0, 0, 0, 0), wordWrap = false, clipping = TextClipping.Overflow, richText = false };
        _textStyle.font = WindowSkin.FontOf(face) ?? GUI.skin.font;
        _textStyle.fontSize = size;
        _textStyle.fontStyle = bold || face == WindowSkin.Face.Display ? FontStyle.Bold : FontStyle.Normal;
        _textStyle.alignment = anchor;
        return _textStyle;
    }

    private static void Text(Rect r, string text, int size, Color color, WindowSkin.Face face = WindowSkin.Face.Body, bool bold = false, TextAnchor anchor = TextAnchor.MiddleLeft)
    {
        if (!WindowSkin.Repaint || text.Length == 0)
        {
            return;
        }

        var style = TextStyle(size, face, bold, anchor);
        style.normal.textColor = WindowSkin.Fade(color);
        TextContent.text = text;
        style.Draw(r, TextContent, false, false, false, false);
    }

    private static Vector2 MeasureText(string text, int size, WindowSkin.Face face = WindowSkin.Face.Body, bool bold = false)
    {
        var key = (text, size, face, bold);
        if (TextSizes.TryGetValue(key, out var cached))
        {
            return cached;
        }

        if (TextSizes.Count > 2000)
        {
            TextSizes.Clear();
        }

        TextContent.text = text;
        return TextSizes[key] = TextStyle(size, face, bold, TextAnchor.MiddleLeft).CalcSize(TextContent);
    }

    private Rect BarRect(Rect area)
    {
        var height = S(116);
        return new Rect(area.x + S(20), area.yMax - S(16) - height, area.width - S(40), height);
    }

    // ---------------- 顶部标记 ----------------

    private void DrawTitle(Rect area, ReplayRecording recording)
    {
        var items = new System.Collections.Generic.List<(string Text, Color Back, Color Fore, bool Dot)>
        {
            (Lang.T("回放") + Gap + recording.Title + Gap + recording.RecordedAt.ToString("MM-dd HH:mm", CultureInfo.InvariantCulture), Surface, Text2, true),
        };
        if (recording.StartFloor > 0)
        {
            items.Add((Lang.T("从第 {0} 块开始", recording.StartFloor), Surface, Text2, false));
        }

        if (Math.Abs(ReplayPlayer.Speed - 1) > 1e-3)
        {
            items.Add((Speed(ReplayPlayer.Speed), Accent, new Color(0.1f, 0.05f, 0.01f), false));
        }

        if (ReplayPlayer.Paused && !ReplayPlayer.Ended)
        {
            items.Add((Lang.T("已暂停"), Surface, Text1, false));
        }

        var size = Font(12.5f);
        var widths = new float[items.Count];
        var total = 0f;
        for (var i = 0; i < items.Count; i++)
        {
            widths[i] = MeasureText(items[i].Text, size).x + S(items[i].Dot ? 38 : 24);
            total += widths[i] + (i > 0 ? S(8) : 0);
        }

        var x = area.center.x - (total / 2);
        var y = area.y + S(20);
        for (var i = 0; i < items.Count; i++)
        {
            var r = new Rect(x, y, widths[i], S(30));
            WindowSkin.Shadow(r, S(10), 0.35f, S(3));
            WindowSkin.Fill(r, items[i].Back, S(10));
            var textX = r.x + S(12);
            if (items[i].Dot)
            {
                WindowSkin.Circle(new Vector2(r.x + S(16), r.center.y), S(3), Accent);
                textX += S(14);
            }

            Text(new Rect(textX, r.y, r.xMax - textX, r.height), items[i].Text, size, items[i].Fore);
            x += widths[i] + S(8);
        }

        if (ReplayPlayer.Busy)
        {
            var text = ReplayPlayer.PendingSpeedChange
                ? Lang.T("正在切换到 {0}", Speed(ReplayPlayer.Speed))
                : Lang.T("正在跳转到 {0}", Clock(ReplayPlayer.PendingTime));
            var w = MeasureText(text, size).x + S(44);
            var r = new Rect(area.center.x - (w / 2), y + S(40), w, S(32));
            WindowSkin.Fill(r, Surface2, S(10));
            var angle = Time.unscaledTime * 360f;
            WindowSkin.Icon(new Vector2(r.x + S(18), r.center.y), S(12), "spinner", Accent, angle);
            Text(new Rect(r.x + S(32), r.y, w - S(36), r.height), text, size, Text1);
        }
    }

    // ---------------- 控制栏 ----------------

    private void DrawBar(Rect bar, ReplayRecording recording, ReplayAnalysis analysis, double now, double length)
    {
        if (_shown <= 0.01f)
        {
            return;
        }

        WindowSkin.Shadow(bar, S(24), 0.5f, S(6));
        WindowSkin.Fill(bar, Surface, S(18));
        WindowSkin.Fill(new Rect(bar.x + S(18), bar.y, bar.width - S(36), 1), new Color(1, 1, 1, 0.06f));

        var line = new Rect(bar.x + S(16), bar.y + S(12), bar.width - S(32), S(46));
        DrawTimeline(line, recording, analysis, now, length);

        var row = new Rect(bar.x + S(16), line.yMax + S(8), bar.width - S(32), S(40));
        var x = row.x;

        // 播放 / 暂停
        var play = new Rect(x, row.y, S(40), S(40));
        WindowSkin.Circle(play.center, S(20), Hover(play) ? Accent2 : Accent);
        WindowSkin.Icon(play.center, S(18), ReplayPlayer.Paused || ReplayPlayer.Ended ? "play" : "pause", new Color(0.1f, 0.05f, 0.01f));
        if (Clicked(play))
        {
            if (ReplayPlayer.Ended)
            {
                ReplayPlayer.SeekTo(0);
            }
            else
            {
                ReplayPlayer.TogglePause();
            }
        }

        x = play.xMax + S(14);
        var timeText = Clock(now) + " / " + Clock(length);
        var timeSize = Font(14);
        var timeWidth = MeasureText(timeText, timeSize, WindowSkin.Face.Display, true).x;
        Text(new Rect(x, row.y, timeWidth + S(4), row.height), timeText, timeSize, Text1, WindowSkin.Face.Display, true);
        x += timeWidth + S(14);

        // 上一处 / 下一处失误（2026-12-09 用户：紧跟在时间右边）
        x = Chip(new Vector2(x, row.center.y), Lang.T("上一处失误"), "prev", true, () => JumpMistake(analysis, -1)) + S(6);
        Chip(new Vector2(x, row.center.y), Lang.T("下一处失误"), "next", false, () => JumpMistake(analysis, 1));

        // 右边：倍速档位 | 退出回放
        var right = row.xMax;
        var exitText = Lang.T("退出回放");
        var exitWidth = MeasureText(exitText, Font(12.5f)).x + S(42);
        var exit = new Rect(right - exitWidth, row.center.y - S(16), exitWidth, S(32));
        Button(exit, exitText, "exit", ReplayPlayer.Exit);
        right = exit.x - S(10);
        WindowSkin.Fill(new Rect(right - 1, row.center.y - S(10), 1, S(20)), new Color(1, 1, 1, 0.1f));
        right -= S(10);
        DrawSpeeds(right, row.center.y, recording);
    }

    private void DrawSpeeds(float right, float centerY, ReplayRecording recording)
    {
        var speeds = ReplayPlayer.Speeds;
        var cell = S(46);
        var width = (cell * speeds.Length) + S(6);
        var r = new Rect(right - width, centerY - S(16), width, S(32));
        WindowSkin.Fill(r, new Color(0, 0, 0, 0.28f), S(11));
        for (var i = 0; i < speeds.Length; i++)
        {
            var speed = speeds[i];
            var c = new Rect(r.x + S(3) + (i * cell), r.y + S(3), cell, S(26));
            var current = Math.Abs(speed - ReplayPlayer.Speed) < 1e-3;
            var usable = ReplayPlayer.SpeedAvailable || Math.Abs(speed - recording.Speed) < 1e-3;
            if (current)
            {
                WindowSkin.Fill(c, Text1, S(8));
            }
            else if (usable && Hover(c))
            {
                WindowSkin.Fill(c, Tint2, S(8));
            }

            Text(c, Speed(speed), Font(12.5f), current ? new Color(0.07f, 0.07f, 0.09f) : usable ? Text2 : Text3, WindowSkin.Face.Display, true, TextAnchor.MiddleCenter);
            if (usable && !current && Clicked(c))
            {
                ReplayPlayer.SetSpeed(speed);
            }
        }
    }

    private static void JumpMistake(ReplayAnalysis analysis, int direction)
    {
        var now = ReplayPlayer.Now;
        // 跳过去时停在失误前 1.2 秒；再按一次要越过刚才那一处
        if (analysis.NextMistake(now + (direction > 0 ? 1.2 : -1.2), direction) is double t)
        {
            ReplayPlayer.SeekTo(t - 1.2);
        }
    }

    /// <summary>带图标的小按钮（上一处失误、下一处失误）；返回右边缘。</summary>
    private float Chip(Vector2 leftCenter, string text, string icon, bool iconFirst, Action action)
    {
        var size = Font(12.5f);
        var w = MeasureText(text, size).x + S(40);
        var r = new Rect(leftCenter.x, leftCenter.y - S(16), w, S(32));
        WindowSkin.Fill(r, Hover(r) ? Tint2 : Tint, S(10));
        var iconX = iconFirst ? r.x + S(16) : r.xMax - S(16);
        WindowSkin.Icon(new Vector2(iconX, r.center.y), S(14), icon, Hover(r) ? Text1 : Text2);
        var textX = iconFirst ? r.x + S(28) : r.x + S(12);
        Text(new Rect(textX, r.y, w - S(40), r.height), text, size, Hover(r) ? Text1 : Text2);
        if (Clicked(r))
        {
            action();
        }

        return r.xMax;
    }

    private void Button(Rect r, string text, string icon, Action action)
    {
        WindowSkin.Fill(r, Hover(r) ? Tint2 : Tint, S(10));
        WindowSkin.Icon(new Vector2(r.x + S(17), r.center.y), S(16), icon, Text1);
        Text(new Rect(r.x + S(30), r.y, r.width - S(34), r.height), text, Font(12.5f), Text1);
        if (Clicked(r))
        {
            action();
        }
    }

    private static string Speed(float speed) => speed.ToString("0.##", CultureInfo.InvariantCulture) + "×";

    private static string Clock(double seconds)
    {
        seconds = Math.Max(0, seconds);
        var minutes = (int)(seconds / 60);
        return minutes.ToString(CultureInfo.InvariantCulture) + ":" + (seconds - (minutes * 60)).ToString("00.0", CultureInfo.InvariantCulture);
    }

    private static bool Hover(Rect r) => r.Contains(Event.current.mousePosition);

    private static bool Clicked(Rect r)
    {
        var e = Event.current;
        if (e.type == EventType.MouseDown && e.button == 0 && r.Contains(e.mousePosition))
        {
            e.Use();
            return true;
        }

        return false;
    }
}
