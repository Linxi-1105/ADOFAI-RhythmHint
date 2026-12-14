using System;
using RhythmHint.Core;
using UnityEngine;
using static RhythmHint.WindowSkin;

namespace RhythmHint;

/// <summary>
/// 第一次进入时的引导动画（2026-12-14 用户：第一次进入时有一个炫酷的进入引导动画；看过示意页第二版第 1 节后定完整版，约 13 秒）。
/// 分镜：七色色带领着深色幕布从左往右扫过，标志四根竖条依次长出、名字浮上来；竖条变成下落面板的四条轨道，音符落下；
/// 太鼓条和 BPM 框从上面滑进来；一颗 F8 键帽按下、展开成设置窗口（总览，标签页下划线一路扫到回放）；回放页按「观看这一局」，
/// 偏差曲线框放大成回放画面；收回成标志，标志飞到设置窗口标题栏的位置，打开设置向导，幕布扫走。旁边四段说明依次出现。
/// 整段是时间的纯函数（每帧按时间重画），Esc 或右下角「跳过」直接到收尾（只跳过动画，之后照常打开设置向导，用户定的）。
/// 只在 <see cref="Settings.IntroVersion"/> 小于 <see cref="IntroRevision"/> 时、关卡外、加载提示和设置窗口预排都完成后播一次：
/// 第一次安装、从旧版升级时播，引导内容大改时把 IntroRevision 加一。通用页「帮助」里可以重播，重播完回到设置窗口。
/// 画在单独的一层（<see cref="IntroLayer"/>）；播放期间挡住游戏的按键（<see cref="GameInputBlock"/>）和鼠标（Overlay 的挡板盖满屏幕）。
/// 舞台按示意页的 1280 × 720 排，按屏幕等比放大、居中；幕布、跳过按钮按整个屏幕排。
/// </summary>
internal static partial class Intro
{
    /// <summary>引导动画的版本：内容大改时加一，已经看过旧版的玩家再看一次。</summary>
    public const int IntroRevision = 1;

    private const float StageW = 1280;
    private const float StageH = 720;
    private const float SkipTo = 11.85f;    // 跳过时直接到这里：设置窗口已收起，标志正在长回来
    private const float WindowAt = 13.08f;  // 标志飞到标题栏的位置，打开设置窗口
    private const float OutAt = 13.1f;      // 幕布开始扫走
    private const float End = 13.66f;
    private const float MaxStep = 1f / 30f; // 一帧最多走这么久：卡了一下不跳一大截
    private const float Lag = 0.0055f;      // 七条色带依次落后的时间
    private const float Sweep = 0.44f;      // 幕布扫过屏幕用的时间

    private static readonly Color CoverInk = new(14 / 255f, 15 / 255f, 18 / 255f, 1f);
    private static readonly Color[] Spectrum = { Accent, Blue, Purple, Ok, Gold, Teal, Rose };
    private static readonly float[] LogoHeights = { 0.5f, 0.82f, 1f, 0.64f };
    private static readonly Color[] LogoColors = { Accent, Blue, Accent, Purple };

    // 标志、下落面板在舞台上的位置（照示意页）
    private static readonly Rect LogoBox = new(565, 186, 150, 136);

    private static float _t = -1;
    private static int _frame = -1;
    private static bool _replay;        // 从通用页重播：放完回到设置窗口的通用页，不走向导
    private static bool _opened;        // 收尾时已经打开了设置窗口
    private static bool _tried;         // 这次运行已经自动播过（或判断过不播）
    private static bool _failed;
    private static SettingsWindow? _window;
    private static Rect _logoTarget;    // 设置窗口标题栏里标志的位置（舞台坐标），收尾时标志飞过去
    private static Rect _screen;        // 整个屏幕（舞台坐标）
    private static float _k = 1;        // 舞台放大倍数（1080p 设计尺寸 / 舞台）
    private static Vector2 _o;          // 舞台左上角（1080p 设计尺寸）

    /// <summary>正在播放。</summary>
    public static bool Active => _t >= 0;

    /// <summary>正在播放、还没打开设置窗口：挡住游戏的按键和鼠标，F8 不打开设置窗口。</summary>
    public static bool Blocking => Active && !_opened;

    /// <summary>
    /// 每帧调用（Overlay）：该播而还没播时开始。关卡外、进游戏 4 秒以后、加载提示和设置窗口预排都完成、设置窗口没开着时才播；这次运行只判断一次。
    /// </summary>
    public static void Tick(SettingsWindow window, bool inLevel, bool ready)
    {
        _window = window;
        if (Active || _tried || _failed || inLevel || !ready || window.Visible || Time.unscaledTime < 4f)
        {
            return;
        }

        _tried = true;
        if (Main.Settings.IntroVersion < IntroRevision)
        {
            Start(false);
        }
    }

    /// <summary>开始播放。replay：从通用页重播（放完回到设置窗口）。开始时就记下看过，中途退出游戏下次不再自动播。</summary>
    public static void Start(bool replay)
    {
        _replay = replay;
        _t = 0;
        _opened = false;
        _failed = false;
        _frame = Time.frameCount; // 这一帧（点按钮的这一帧）不算进动画
        Main.Settings.IntroVersion = IntroRevision;
        Main.Settings.Save(Main.Mod);
        PrepareTexts();
        GameInputBlock.Capturing = true;
        Main.Mod.Logger.Log(replay ? "引导动画：重播" : "引导动画：开始播放");
    }

    /// <summary>由 <see cref="IntroLayer"/> 每个 GUI 事件调用。</summary>
    internal static void Draw()
    {
        if (!Active)
        {
            return;
        }

        var savedAlpha = Alpha;
        var savedMatrix = GUI.matrix;
        try
        {
            Ensure();
            Advance();
            if (!Active)
            {
                return;
            }

            GUI.matrix = Stage();
            Alpha = 1;
            Scene();
        }
        catch (Exception ex) when (ex is not ExitGUIException)
        {
            // 出错就停下（只记一次），照常打开设置窗口，不卡在幕布后面
            _failed = true;
            _t = -1;
            GameInputBlock.Capturing = false;
            Main.Mod.Logger.Error($"引导动画出错，已停止：{ex}");
            if (!_opened)
            {
                _opened = true;
                _window?.AfterIntro(_replay);
            }
        }
        finally
        {
            GUI.matrix = savedMatrix;
            Alpha = savedAlpha;
        }
    }

    /// <summary>舞台：按屏幕等比放大、居中，记下放大倍数、左上角和整个屏幕在舞台上的范围，返回要用的 GUI.matrix。</summary>
    private static Matrix4x4 Stage()
    {
        var scale = ScreenScale;
        var designW = Screen.width / scale;
        _k = Mathf.Min(designW / StageW, 1080f / StageH);
        _o = new Vector2((designW - (StageW * _k)) / 2, (1080f - (StageH * _k)) / 2);
        _screen = new Rect(-_o.x / _k, -_o.y / _k, designW / _k, 1080f / _k);
        return Matrix4x4.Scale(new Vector3(scale, scale, 1)) * Matrix4x4.Translate(_o) * Matrix4x4.Scale(new Vector3(_k, _k, 1));
    }

    /// <summary>
    /// 预加载（设置窗口后台预画的最后一步、画进临时贴图时调用）：按引导动画的缩放把几档大字排一遍、画一遍（透明度 0，看不见），
    /// 开场时字体贴图不用现做（2026-12-14 用户：预加载要考虑各种东西）。这次不会播时不做。
    /// </summary>
    internal static void Warm()
    {
        if (Main.Settings.IntroVersion >= IntroRevision || !Repaint)
        {
            return;
        }

        var savedMatrix = GUI.matrix;
        var savedAlpha = Alpha;
        try
        {
            GUI.matrix = Stage();
            Alpha = 0;
            Say(Lang.T("全节奏提示"), 0, 0, 56, Text, Face.Display, true);
            Say(Lang.T("下落面板") + Lang.T("太鼓条与 BPM 框") + Lang.T("设置窗口") + Lang.T("回放"), 0, 0, 44, Text, Face.Display, true);
            Say(Lang.T("接下来完成基础设置"), 0, 0, 34, Text, Face.Display, true);
            Say("0123456789", 0, 0, 28, Text, Face.Display, true);
            Say("RHYTHMHINT 01 / 04", 0, 0, 15, Text, Face.Mono, true);
        }
        finally
        {
            GUI.matrix = savedMatrix;
            Alpha = savedAlpha;
        }
    }

    /// <summary>每帧走一次时间：Esc 或点「跳过」跳到收尾；到点打开设置窗口；放完清掉。</summary>
    private static void Advance()
    {
        if (_frame == Time.frameCount)
        {
            return;
        }

        _frame = Time.frameCount;
        if (_t < SkipTo && SkipPressed())
        {
            _t = SkipTo;
            Main.Mod.Logger.Log("引导动画：跳过");
        }

        _t += Mathf.Min(Time.unscaledDeltaTime, MaxStep);
        if (!_opened)
        {
            GameInputBlock.Capturing = true;
            if (_t >= WindowAt)
            {
                _opened = true;
                GameInputBlock.Capturing = false; // 设置窗口接着管
                _window?.AfterIntro(_replay);
            }
        }

        if (_t >= End)
        {
            _t = -1;
            Main.Mod.Logger.Log("引导动画：播放完毕");
        }
    }

    /// <summary>按了 Esc，或在右下角「跳过」上按下鼠标（按屏幕坐标算，跟 GUI 事件无关）。</summary>
    private static bool SkipPressed()
    {
        if (Input.GetKeyDown(KeyCode.Escape))
        {
            return true;
        }

        if (!Input.GetMouseButtonDown(0))
        {
            return false;
        }

        var scale = ScreenScale;
        var mouse = new Vector2(Input.mousePosition.x / scale, (Screen.height - Input.mousePosition.y) / scale);
        var stage = (mouse - _o) / _k;
        return SkipRect().Contains(stage);
    }

    private static Rect SkipRect() => new(_screen.xMax - 150, _screen.yMax - 58, 118, 36);

    private static void Scene()
    {
        if (_t < OutAt)
        {
            CurtainIn(0.05f);
        }
        else
        {
            CurtainOut(OutAt);
        }

        Ambient();
        Opening();
        Playfield();
        Caption("01 / 04", Lang.T("下落面板"), Lang.T("音符落到判定线时，按下这条轨道的按键。"),
            Lang.T("单押为橙色，双押为蓝色，三押与四押为紫色。"), Accent, 3.3f, 5.35f, null);
        Caption("02 / 04", Lang.T("太鼓条与 BPM 框"), Lang.T("太鼓条按时间顺序列出即将到来的音符。"),
            Lang.T("BPM 框显示当前速度与剩余时间。"), Accent, 5.55f, 7.5f, null);
        Caption("03 / 04", Lang.T("设置窗口"), _hotkeyLine,
            Lang.T("总览放置常调的数值，七类设置各占一个标签页。"), Text2, 8.4f, 9.75f, null);
        Caption("04 / 04", Lang.T("回放"), Lang.T("关卡结束后可观看刚才的一局。"),
            Lang.T("保存的记录位于设置窗口的回放库中。"), Gold, 10.2f, 11.5f, Lang.T("试验性"));
        SettingsScene();
        Outro();
        Chrome();
    }

    // ---------- 幕布 ----------

    /// <summary>七条色带依次（每条晚 <see cref="Lag"/>）从左往右铺满，深色幕布跟在最后：两者之间露出的就是色带。</summary>
    private static void CurtainIn(float t0)
    {
        for (var k = 0; k < Spectrum.Length; k++)
        {
            var p = InOutCubic((_t - t0 - (k * Lag)) / Sweep);
            if (p > 0)
            {
                Fill(new Rect(_screen.x, _screen.y, _screen.width * p, _screen.height), Spectrum[k]);
            }
        }

        var ink = InOutCubic((_t - t0 - (Spectrum.Length * Lag)) / Sweep);
        if (ink > 0)
        {
            Fill(new Rect(_screen.x, _screen.y, _screen.width * ink, _screen.height), CoverInk);
        }
    }

    /// <summary>反过来：幕布先往右扫走，色带依次跟在后面，露出游戏和刚打开的设置窗口。</summary>
    private static void CurtainOut(float t0)
    {
        var n = Spectrum.Length;
        for (var k = 0; k < n; k++)
        {
            var p = InOutCubic((_t - t0 - ((n - k) * Lag)) / Sweep);
            if (p < 1)
            {
                Fill(new Rect(_screen.x + (_screen.width * p), _screen.y, _screen.width * (1 - p), _screen.height), Spectrum[k]);
            }
        }

        var ink = InOutCubic((_t - t0) / Sweep);
        if (ink < 1)
        {
            Fill(new Rect(_screen.x + (_screen.width * ink), _screen.y, _screen.width * (1 - ink), _screen.height), CoverInk);
        }
    }

    private static readonly (float From, float To, Color Color)[] AmbientParts = { (0, 7.6f, Accent), (7.6f, 9.8f, Blue), (9.8f, 11.7f, Gold), (11.7f, 99, Accent) };
    private static readonly (float From, float To, Color Color)[] ChromeParts = { (2.4f, 5.4f, Accent), (5.4f, 7.6f, Accent), (7.6f, 9.8f, Text), (9.8f, 11.6f, Gold) };

    /// <summary>右下方一团很淡的光，颜色跟着这一段：显示橙、设置蓝、回放金。</summary>
    private static void Ambient()
    {
        var a = Seg(0.5f, 1.2f) * (1 - Seg(12.6f, 12.9f));
        if (a <= 0)
        {
            return;
        }

        foreach (var (from, to, color) in AmbientParts)
        {
            var k = Seg(from - 0.3f, from + 0.3f) * (1 - Seg(to - 0.3f, to + 0.3f));
            if (k > 0)
            {
                GlowAt(StageW * 0.78f, StageH * 0.86f, 560, color, 0.1f * k * a);
            }
        }
    }

    // ---------- 标志 ----------

    /// <summary>
    /// 开场：标志四根竖条依次长出（每根晚 0.08 秒），轻轻起伏两下；名字、RHYTHMHINT 和版本、一道七色细线依次浮上来；
    /// 2.45 秒起竖条横着拉宽、竖着拉长，变成下落面板的四条轨道（颜色褪成面板的底色），名字往上淡出。
    /// </summary>
    private static void Opening()
    {
        if (_t < 0.4f || _t > 3.3f)
        {
            return;
        }

        var bar = LogoBox.width / 5.2f;
        var gap = (LogoBox.width - (bar * 4)) / 3;
        var wave = Mathf.Sin(Mathf.PI * Seg(1.55f, 2.4f)) * 0.9f;
        for (var i = 0; i < 4; i++)
        {
            var g = OutCubic(Seg(0.45f + (i * 0.08f), 0.87f + (i * 0.08f)));
            if (g <= 0)
            {
                continue;
            }

            var bh = LogoBox.height * LogoHeights[i];
            var bx = LogoBox.x + (i * (bar + gap));
            var by = LogoBox.yMax - bh;
            var m = InOutCubic(Seg(2.45f + (i * 0.035f), 3.05f + (i * 0.035f)));
            var wv = 1 - (wave * 0.28f * (0.5f + (0.5f * Mathf.Sin((_t * 7.8f) - (i * 1.6f)))));
            var startH = bh * g * wv;
            var x = Mathf.Lerp(bx, PanelBox.x + (i * (PanelBox.width / 4)), m);
            var w = Mathf.Lerp(bar, PanelBox.width / 4, m);
            var y = Mathf.Lerp(by + bh - startH, PanelBox.y, m);
            var h = Mathf.Lerp(startH, PanelBox.height, m);
            var color = Mix(LogoColors[i], PanelInk, Mathf.Clamp01((m - 0.3f) / 0.65f));
            Alpha = Mathf.Clamp01(g * 3) * (1 - Seg(3.1f, 3.25f));
            Fill(new Rect(x, y, w + (m > 0.9f ? 0.6f : 0), h), color, Mathf.Lerp(bar * 0.4f, 0, m));
        }

        var leave = Seg(2.32f, 2.55f);
        var a1 = OutCubic(Seg(0.95f, 1.35f));
        Alpha = a1 * (1 - leave);
        Say(Lang.T("全节奏提示"), StageW / 2, 386 + ((1 - a1) * 18) - (leave * 12), 56, Text, Face.Display, true, 0);

        var a2 = OutCubic(Seg(1.1f, 1.5f));
        Alpha = a2 * (1 - leave);
        const string brand = "RHYTHMHINT";
        var version = Main.Mod.Info.Version;
        var brandW = Measure(brand, 15, Face.Mono).x;
        var chipW = Measure(version, 12, Face.Mono).x + 18;
        var sx = (StageW / 2) - ((brandW + 12 + chipW) / 2);
        var sy = 440 + ((1 - a2) * 14) - (leave * 12);
        Say(brand, sx, sy, 15, Text3, Face.Mono);
        var chip = new Rect(sx + brandW + 12, sy - 11, chipW, 22);
        Fill(chip, Surface2, 6);
        Stroke(chip, Border2, 1, 6);
        Say(version, chip.center.x, sy, 12, Text2, Face.Mono, false, 0);

        Alpha = 1 - leave;
        SpectrumLine(new Rect((StageW / 2) - 160, 474 - (leave * 12), 320, 3), OutCubic(Seg(1.25f, 1.8f)));
        Alpha = 1;
    }

    /// <summary>七色细线：从中间往两边画出来，p 是画出来的比例。</summary>
    private static void SpectrumLine(Rect r, float p)
    {
        if (p <= 0)
        {
            return;
        }

        var from = r.center.x - (r.width * p / 2);
        var to = r.center.x + (r.width * p / 2);
        var segW = r.width / Spectrum.Length;
        for (var i = 0; i < Spectrum.Length; i++)
        {
            var a = Mathf.Max(from, r.x + (i * segW));
            var b = Mathf.Min(to, r.x + ((i + 1) * segW));
            if (b > a)
            {
                Fill(new Rect(a, r.y, b - a + 0.5f, r.height), Spectrum[i]);
            }
        }
    }

    // ---------- 说明 ----------

    /// <summary>
    /// 右边的一段说明：编号和一道短线淡入，标题从下面被裁着露出来，两句说明依次浮上来；tOut 起往上淡出。说明按 500 宽换行。
    /// </summary>
    private static void Caption(string no, string title, string line1, string line2, Color color, float tIn, float tOut, string? tag)
    {
        if (_t < tIn || _t > tOut + 0.2f)
        {
            return;
        }

        const float x = 740;
        const float y = 262;
        var keep = 1 - Seg(tOut, tOut + 0.16f);
        var dy = -10 * OutCubic(1 - keep);
        var a1 = OutCubic(Seg(tIn, tIn + 0.3f));
        Alpha = a1 * keep;
        Say(no, x, y + ((1 - a1) * 10) + dy, 14, color, Face.Mono, true);
        Fill(new Rect(x, y + 18 + dy, 30 * a1, 2), color);

        // 标题：裁剪框里从下往上露出来
        var a2 = OutQuint(Seg(tIn + 0.06f, tIn + 0.46f));
        Alpha = keep;
        var clip = new Rect(x - 4, y + 30 + dy, 540, 62);
        GUI.BeginGroup(clip);
        Say(Ellipsize(title, 44, 530, Face.Display, true), 4, 32 + ((1 - a2) * 56), 44, Text, Face.Display, true);
        GUI.EndGroup();
        if (tag != null)
        {
            var tw = Mathf.Min(Measure(title, 44, Face.Display, true).x, 530);
            Alpha = keep * Seg(tIn + 0.3f, tIn + 0.5f);
            var tagW = Measure(tag, 13, Face.Body, true).x + 22;
            Fill(new Rect(x + tw + 14, y + 52 + dy, tagW, 24), With(Warn, 0.16f), 6);
            Say(tag, x + tw + 14 + (tagW / 2), y + 64 + dy, 13, Warn, Face.Body, true, 0);
        }

        var ly = y + 104 + dy;
        for (var i = 0; i < 2; i++)
        {
            var line = i == 0 ? line1 : line2;
            var a = OutCubic(Seg(tIn + 0.18f + (i * 0.06f), tIn + 0.5f + (i * 0.06f)));
            var h = WrappedHeight(line, 19, 500);
            Alpha = a * keep;
            Label(new Rect(x, ly + ((1 - a) * 12), 500, h + 4), line, 19, Text2, wrap: true, anchor: TextAnchor.UpperLeft);
            ly += h + 8;
        }

        Alpha = 1;
    }

    // ---------- 收尾 ----------

    /// <summary>
    /// 收尾：标志在中间重新长出来，「接下来完成基础设置」浮上来又淡出（重播时不写），标志缩小、飞到设置窗口标题栏里标志的位置，
    /// 设置窗口在那里打开（它的标志正好接上），标志淡出，幕布扫走。
    /// </summary>
    private static void Outro()
    {
        if (_t < 11.75f)
        {
            return;
        }

        if (_window != null && _t < WindowAt)
        {
            var w = _window.PlannedLogo(); // 1080p 设计尺寸：换成舞台坐标
            _logoTarget = new Rect((w.x - _o.x) / _k, (w.y - _o.y) / _k, w.width / _k, w.height / _k);
        }

        var fly = InOutCubic(Seg(12.6f, WindowAt));
        var target = _logoTarget.width > 0 ? _logoTarget : new Rect((StageW / 2) - 10, 120, 20, 18);
        var r = new Rect(
            Mathf.Lerp(LogoBox.x, target.x, fly),
            Mathf.Lerp(LogoBox.y, target.y, fly),
            Mathf.Lerp(LogoBox.width, target.width, fly),
            Mathf.Lerp(LogoBox.height, target.height, fly));
        Alpha = 1 - Seg(WindowAt + 0.04f, WindowAt + 0.22f);
        var bar = r.width / 5.2f;
        var gap = (r.width - (bar * 4)) / 3;
        for (var i = 0; i < 4; i++)
        {
            var grow = OutCubic(Seg(11.8f + (i * 0.05f), 12.1f + (i * 0.05f)));
            var h = r.height * LogoHeights[i] * grow;
            if (h > 0.2f)
            {
                Fill(new Rect(r.x + (i * (bar + gap)), r.yMax - h, bar, h), LogoColors[i], bar * 0.4f);
            }
        }

        if (!_replay)
        {
            var ta = OutCubic(Seg(12.0f, 12.3f)) * (1 - Seg(12.48f, 12.62f));
            Alpha = ta;
            Say(Lang.T("接下来完成基础设置"), StageW / 2, 392 + ((1 - ta) * 14), 34, Text, Face.Display, true, 0);
            Say(Lang.T("共八步，每一步都可在设置窗口中随时修改。"), StageW / 2, 438 + ((1 - ta) * 14), 17, Text2, Face.Body, false, 0);
        }

        Alpha = 1;
    }

    /// <summary>右下角「跳过 Esc」按钮和左下角四段进度（每段一种颜色）。收尾前淡出。</summary>
    private static void Chrome()
    {
        var a = Seg(0.55f, 0.8f) * (1 - Seg(12.3f, 12.45f));
        if (a <= 0)
        {
            return;
        }

        Alpha = a;
        var skip = SkipRect();
        var label = Lang.T("跳过");
        Fill(skip, new Color(34 / 255f, 37 / 255f, 43 / 255f, 0.85f), 10);
        Stroke(skip, Border2, 1, 10);
        Say(Ellipsize(label, 14, skip.width - 66), skip.x + 16, skip.center.y, 14, Text2);
        var key = new Rect(skip.xMax - 52, skip.y + 7, 40, 22);
        Fill(key, Surface3, 5);
        Say("Esc", key.center.x, key.center.y, 12, Text2, Face.Mono, true, 0);

        var parts = ChromeParts;
        for (var i = 0; i < parts.Length; i++)
        {
            var x = _screen.x + 40 + (i * 50);
            var y = _screen.yMax - 40;
            Fill(new Rect(x, y, 44, 3), With(Color.white, 0.12f));
            Fill(new Rect(x, y, 44 * Seg(parts[i].From, parts[i].To), 3), parts[i].Color);
        }

        Alpha = 1;
    }

    // ---------- 小工具 ----------

    /// <summary>时间 t 在 a–b 之间走了多少（0–1）。</summary>
    private static float Seg(float a, float b) => Mathf.Clamp01((_t - a) / (b - a));

    private static float OutCubic(float x)
    {
        x = Mathf.Clamp01(x);
        return 1 - Mathf.Pow(1 - x, 3);
    }

    private static float InCubic(float x)
    {
        x = Mathf.Clamp01(x);
        return x * x * x;
    }

    private static float InOutCubic(float x)
    {
        x = Mathf.Clamp01(x);
        return x < 0.5f ? 4 * x * x * x : 1 - (Mathf.Pow((-2 * x) + 2, 3) / 2);
    }

    private static float OutQuint(float x)
    {
        x = Mathf.Clamp01(x);
        return 1 - Mathf.Pow(1 - x, 5);
    }

    /// <summary>以 (cx, cy) 为中心、半径 r 的一团柔光。</summary>
    private static void GlowAt(float cx, float cy, float r, Color c, float a) => Glow(new Rect(cx - r, cy - r, r * 2, r * 2), With(c, a));

    /// <summary>一行字，y 是这一行的竖直中线。align：-1 从 x 往右，0 以 x 为中心，1 到 x 为止。</summary>
    private static void Say(string s, float x, float y, int size, Color c, Face face = Face.Body, bool bold = false, int align = -1)
    {
        const float w = 1400;
        var rect = align < 0 ? new Rect(x, y - size, w, size * 2) : align == 0 ? new Rect(x - (w / 2), y - size, w, size * 2) : new Rect(x - w, y - size, w, size * 2);
        var anchor = align < 0 ? TextAnchor.MiddleLeft : align == 0 ? TextAnchor.MiddleCenter : TextAnchor.MiddleRight;
        Label(rect, s, size, c, face, bold, anchor);
    }

    /// <summary>以 pivot 为中心缩放接下来画的东西（舞台坐标，不在 GUI 组里）。返回原来的矩阵，画完还原。</summary>
    private static Matrix4x4 ScaleAround(Vector2 pivot, float s)
    {
        var saved = GUI.matrix;
        GUI.matrix = saved * Matrix4x4.Translate(pivot) * Matrix4x4.Scale(new Vector3(s, s, 1)) * Matrix4x4.Translate(-pivot);
        return saved;
    }

    /// <summary>接下来画的东西整体平移。返回原来的矩阵，画完还原。</summary>
    private static Matrix4x4 Shift(float dx, float dy)
    {
        var saved = GUI.matrix;
        GUI.matrix = saved * Matrix4x4.Translate(new Vector3(dx, dy, 0));
        return saved;
    }
}

/// <summary>引导动画单独的一层：GUI.depth 比提示面板（100）、回放界面（101）、回放加载过渡（90）都小，盖在它们上面；设置窗口是 GUI.Window，仍在最上面。</summary>
internal sealed class IntroLayer : MonoBehaviour
{
    private void OnGUI()
    {
        GUI.depth = 80;
        Intro.Draw();
    }
}
