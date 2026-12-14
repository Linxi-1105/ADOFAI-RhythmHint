using System.Collections.Generic;
using RhythmHint.Core;
using UnityEngine;
using static RhythmHint.WindowSkin;

namespace RhythmHint;

/// <summary>
/// 引导动画的几个场景：下落面板（音符落下、命中时按键框闪光），太鼓条与 BPM 框，缩小的设置窗口（F8 键帽展开、总览、标签页下划线扫到回放），
/// 回放页和放大后的回放画面。颜色照游戏里的面板（Painter、LaneView）和设置窗口（WindowSkin），排法照示意页。
/// </summary>
internal static partial class Intro
{
    private const float LaneSpeed = 567; // 音符下落速度（舞台像素 / 秒）
    private const float TaikoSpeed = 380;
    private const float Beat = 0.3f;

    private static readonly Rect PanelBox = new(150, 70, 272, 580);
    private static readonly float JudgeY = PanelBox.y + PanelBox.height - 70;
    private static readonly Rect WinBox = new(70, 118, 620, 476);
    private static readonly Color PanelInk = new(0x12 / 255f, 0x12 / 255f, 0x14 / 255f, 1f);
    private static readonly Color Receptor = new(0x29 / 255f, 0x2a / 255f, 0x2e / 255f, 1f);
    private static readonly Color ReceptorEdge = new(0x80 / 255f, 0x80 / 255f, 0x8c / 255f, 1f);
    private static readonly Color JudgeLine = new(0x47 / 255f, 0x47 / 255f, 0x4f / 255f, 1f);
    private static readonly Color SepLine = new(0x33 / 255f, 0x33 / 255f, 0x38 / 255f, 1f);
    private static readonly Color BpmInk = new(0x1c / 255f, 0x4d / 255f, 0x94 / 255f, 1f);
    private static readonly string[] KeyNames = { "D", "F", "J", "K" };

    /// <summary>演示谱：一小节八拍的节奏型，单押、双押都有，最后一个三押。</summary>
    private static readonly List<(float Time, int[] Lanes)> Chart = BuildChart(4.1f, 2);

    private static List<(float Time, int[] Lanes)> BuildChart(float start, int measures)
    {
        (float Beat, int[] Lanes)[] pattern =
        {
            (0, new[] { 2 }), (1, new[] { 2 }), (2, new[] { 1 }), (2.5f, new[] { 2 }), (3, new[] { 1 }), (3.5f, new[] { 2 }),
            (4, new[] { 2, 3 }), (5, new[] { 1 }), (5.5f, new[] { 2 }), (6, new[] { 3 }), (6.25f, new[] { 2 }), (6.5f, new[] { 1 }),
            (6.75f, new[] { 0 }), (7, new[] { 2 }),
        };
        var notes = new List<(float, int[])>();
        for (var m = 0; m < measures; m++)
        {
            foreach (var (b, lanes) in pattern)
            {
                notes.Add((start + (((m * 8) + b) * Beat), lanes));
            }
        }

        notes.Add((start + (measures * 8 * Beat), new[] { 0, 1, 2 }));
        return notes;
    }

    private static Color NoteColor(int[] lanes) => lanes.Length >= 3 ? Purple : lanes.Length == 2 ? Blue : Accent;

    // ---------- 下落面板、太鼓条、BPM 框 ----------

    /// <summary>3.0–7.9 秒：下落面板（分隔线从判定线往上长、判定线从中间往两边画开、四个按键框依次弹出），5.45 秒起太鼓条和 BPM 框从上面滑进来，7.55 秒起一起往左、往上退场。</summary>
    private static void Playfield()
    {
        if (_t < 3.0f || _t > 7.9f)
        {
            return;
        }

        var leave = InCubic(Seg(7.55f, 7.85f));
        var lanes = new Rect(PanelBox.x - (leave * (PanelBox.x + PanelBox.width + 30)), PanelBox.y, PanelBox.width, PanelBox.height);
        Lanes(lanes, Seg(3.0f, 3.2f));

        var tin = OutCubic(Seg(5.45f, 5.85f));
        if (tin <= 0)
        {
            return;
        }

        var tout = InCubic(Seg(7.55f, 7.8f));
        var y = -74 + (74 * tin) - (74 * tout);
        Taiko(new Rect(PanelBox.xMax, y, _screen.xMax - PanelBox.xMax, 64), PanelBox.xMax + 52);
        var count = Mathf.RoundToInt(200 * OutCubic(Seg(5.85f, 6.35f)));
        var secs = Mathf.Max(0, 84 - Mathf.FloorToInt(_t - 5.6f));
        BpmBox(new Rect(PanelBox.x, y, PanelBox.width, 64), count, $"1:{secs - 60:00}");
    }

    private static void Lanes(Rect l, float alpha)
    {
        var lw = l.width / 4;
        Alpha = alpha;
        Fill(l, With(PanelInk, 0.94f));
        var sep = OutCubic(Seg(3.1f, 3.45f));
        for (var i = 1; i < 4; i++)
        {
            var top = JudgeY - ((JudgeY - l.y) * sep);
            Fill(new Rect(l.x + (i * lw) - 0.5f, top, 1, l.yMax - top), SepLine);
        }

        // 节拍线：每拍一道，每小节深一点
        for (var k = Mathf.CeilToInt((_t - 0.2f) / Beat); ; k++)
        {
            var y = JudgeY - (((k * Beat) - _t) * LaneSpeed);
            if (y < l.y)
            {
                break;
            }

            Fill(new Rect(l.x, y, l.width, 1), k % 4 == 0 ? new Color(0.227f, 0.227f, 0.259f, 1) : new Color(0.149f, 0.149f, 0.173f, 1));
        }

        // 命中时这条轨道亮一道光柱
        foreach (var (time, keys) in Chart)
        {
            var age = _t - time;
            if (age < 0 || age > 0.28f)
            {
                continue;
            }

            foreach (var lane in keys)
            {
                FadeUp(new Rect(l.x + (lane * lw), JudgeY - 150, lw, 150), With(NoteColor(keys), 0.45f * (1 - (age / 0.28f))));
            }
        }

        var line = OutCubic(Seg(3.15f, 3.45f));
        var half = l.width / 2 * line;
        Fill(new Rect(l.center.x - half, JudgeY - 1, half * 2, 2), JudgeLine);

        // 按键框：依次弹出；命中时染上音符的颜色、描白边、外面一圈扩散
        for (var i = 0; i < 4; i++)
        {
            var pop = Seg(3.25f + (i * 0.05f), 3.5f + (i * 0.05f));
            if (pop <= 0)
            {
                continue;
            }

            var flash = 0f;
            var fc = Accent;
            foreach (var (time, keys) in Chart)
            {
                var age = _t - time;
                if (age >= 0 && age < 0.22f && System.Array.IndexOf(keys, i) >= 0)
                {
                    flash = 1 - (age / 0.22f);
                    fc = NoteColor(keys);
                }
            }

            var cx = l.x + (i * lw) + (lw / 2);
            var s = Mathf.Lerp(0.7f, 1, OutCubic(pop));
            var w = (lw - 6) * s;
            var h = 24 * s;
            var box = new Rect(cx - (w / 2), JudgeY - (h / 2), w, h);
            Alpha = alpha * Mathf.Clamp01(pop * 1.6f);
            Fill(box, flash > 0 ? Mix(Receptor, fc, 0.55f * flash) : Receptor, 5);
            Stroke(box, flash > 0.5f ? Color.white : ReceptorEdge, 2, 5);
            if (flash > 0)
            {
                var gr = 4 * (1 - flash);
                Stroke(new Rect(box.x - gr, box.y - gr, box.width + (gr * 2), box.height + (gr * 2)), With(fc, flash), 2, 5 + gr);
            }

            if (pop > 0.3f)
            {
                Alpha = alpha * Mathf.Clamp01((pop - 0.3f) / 0.7f);
                Say(KeyNames[i], cx, JudgeY + 26, 14, new Color(0.85f, 0.85f, 0.9f, 1), Face.Body, true, 0);
            }
        }

        // 音符（横条）：到判定线时正好落在按键框上，按到以后消失
        Alpha = alpha * Seg(3.2f, 3.4f);
        foreach (var (time, keys) in Chart)
        {
            var y = JudgeY - ((time - _t) * LaneSpeed);
            if (time < _t || y + 8 < l.y)
            {
                continue;
            }

            var top = Mathf.Max(y - 8, l.y);
            foreach (var lane in keys)
            {
                Fill(new Rect(l.x + (lane * lw) + 5, top, lw - 10, y + 8 - top), NoteColor(keys), 4);
            }
        }

        Alpha = 1;
    }

    /// <summary>太鼓条：音符是圆球，从右往左滚到判定圈；命中时判定圈闪一下。三押写 3。</summary>
    private static void Taiko(Rect t, float judgeX)
    {
        Fill(t, With(PanelInk, 0.94f));
        Fill(new Rect(t.x, t.yMax - 1, t.width, 1), new Color(0.169f, 0.169f, 0.188f, 1));
        var cy = t.center.y;
        var r = t.height * 0.3f;
        var flash = 0f;
        var fc = Accent;
        foreach (var (time, keys) in Chart)
        {
            var age = _t - time;
            if (age >= 0 && age < 0.25f)
            {
                flash = 1 - (age / 0.25f);
                fc = NoteColor(keys);
            }
        }

        if (flash > 0)
        {
            GlowAt(judgeX, cy, r * 2.6f, fc, 0.45f * flash);
        }

        var ring = new Rect(judgeX - r - 3, cy - r - 3, (r + 3) * 2, (r + 3) * 2);
        Fill(ring, Receptor, r + 3);
        Stroke(ring, flash > 0.5f ? Color.white : ReceptorEdge, 2, r + 3);
        if (flash > 0)
        {
            var gr = 8 * (1 - flash);
            Stroke(new Rect(ring.x - gr, ring.y - gr, ring.width + (gr * 2), ring.height + (gr * 2)), With(fc, flash), 2, r + 3 + gr);
        }

        for (var k = Chart.Count - 1; k >= 0; k--)
        {
            var (time, keys) = Chart[k];
            var dt = time - _t;
            if (dt < -0.02f)
            {
                continue;
            }

            var x = judgeX + (dt * TaikoSpeed);
            if (x > t.xMax + r)
            {
                continue;
            }

            var c = NoteColor(keys);
            Circle(new Vector2(x, cy), r, Mix(c, Color.black, 0.35f));
            Circle(new Vector2(x, cy), r - 2.5f, c);
            if (keys.Length >= 3)
            {
                Say(keys.Length.ToString(System.Globalization.CultureInfo.InvariantCulture), x, cy + 1, 15, Color.white, Face.Body, true, 0);
            }
        }
    }

    /// <summary>BPM 框：深蓝底、BPM 数字从 0 数到 200，6.9 秒时滚到 240、描一圈白边；右边剩余时间。</summary>
    private static void BpmBox(Rect b, int count, string remain)
    {
        var inner = new Rect(b.x + 6, b.y + 6, b.width - 12, b.height - 12);
        Fill(inner, BpmInk, 8);
        var pulse = _t >= 6.9f ? 1 - Seg(6.9f, 7.25f) : 0;
        if (pulse > 0)
        {
            Stroke(inner, With(Color.white, 0.7f * pulse), 2, 8);
        }

        Say("BPM", b.x + 20, b.center.y, 13, With(Color.white, 0.6f), Face.Body, true);
        var nx = b.x + 66;
        var saved = Alpha;
        if (_t >= 6.9f && _t < 7.12f)
        {
            var p = OutCubic(Seg(6.9f, 7.12f));
            var d = b.height * 0.5f;
            GUI.BeginGroup(new Rect(nx - 4, b.y + 8, 120, b.height - 16));
            Alpha = saved * (1 - p);
            Say("200", 4, (b.height / 2) - 8 - (d * p), 28, Color.white, Face.Display, true);
            Alpha = saved * p;
            Say("240", 4, (b.height / 2) - 8 + (d * (1 - p)), 28, Color.white, Face.Display, true);
            GUI.EndGroup();
            Alpha = saved;
        }
        else
        {
            Say(_t >= 6.9f ? "240" : count.ToString(System.Globalization.CultureInfo.InvariantCulture), nx, b.center.y, 28, Color.white, Face.Display, true);
        }

        Alpha = saved * Seg(5.9f, 6.2f);
        Say(remain, b.xMax - 20, b.center.y, 15, With(Color.white, 0.75f), Face.Mono, false, 1);
        Alpha = saved;
    }

    // ---------- 设置窗口 ----------

    // 几段跟界面语言有关的字：开始播放时准备一次（PrepareTexts），画的时候不再每帧新建数组、拼字
    private static (string Title, Color Color)[] _tabs = System.Array.Empty<(string, Color)>();
    private static (string When, string Result)[] _runs = System.Array.Empty<(string, string)>();
    private static (string Value, string Label)[] _metrics = System.Array.Empty<(string, string)>();
    private static (string Label, string Value, Color Color, float Fill)[] _dials = System.Array.Empty<(string, string, Color, float)>();
    private static string[] _cardTitles = System.Array.Empty<string>();
    private static string _hotkeyLine = string.Empty;
    private static string _autoKeys = string.Empty;
    private static readonly (int Col, int Row, int Span)[] Cells = { (0, 0, 2), (2, 0, 1), (3, 0, 1), (0, 1, 1), (1, 1, 1), (2, 1, 1), (3, 1, 1) };
    private static readonly string[] Levels = { "Linear Ring", "Crimson Tidal", "Glass Orbit", "Afterglow Engine" };
    private static readonly Color[] LevelDots = { Rose, Purple, Purple, Purple };

    private static void PrepareTexts()
    {
        _tabs = new[]
        {
            (Lang.T("总览"), Accent), (Lang.T("显示"), Accent), (Lang.T("按键"), Blue), (Lang.T("排键"), Purple),
            (Lang.T("专属手序"), Ok), (Lang.T("回放"), Gold), (Lang.T("校准"), Teal), (Lang.T("通用"), Rose),
        };
        _runs = new[]
        {
            ("20:31", Lang.T("死亡于第 {0} 块", 412)), ("20:24", Lang.T("死亡于第 {0} 块", 268)),
            ("23:08", Lang.T("通关")), ("22:51", Lang.T("死亡于第 {0} 块", 530)),
        };
        _metrics = new[] { ("96.12%", Lang.T("准确率")), ("+4 ms", Lang.T("平均偏差")) };
        _dials = new[] { (Lang.T("下落速度"), "1.00", Accent, 0.26f), (Lang.T("画面偏移"), "+0", Teal, 0.5f), (Lang.T("换手间隔"), "130", Purple, 0.15f) };
        _cardTitles = new[] { Lang.T("这一下"), Lang.T("整局偏差分布"), Lang.T("准确率") };
        _hotkeyLine = Lang.T("按 {0} 可随时打开设置窗口。", KeyBindings.Display(Main.Settings.SettingsHotkey));
        _autoKeys = "4K   " + Lang.T("自动选择键数");
    }

    private static (string Title, Color Color)[] Tabs() => _tabs;

    /// <summary>每个标签页的第二种色晕颜色（同设置窗口的 PageHues）。</summary>
    private static readonly Color[] TabHue2 = { Blue, Rose, Purple, Blue, Teal, Accent, Blue, Purple };

    /// <summary>
    /// 7.7–11.9 秒：画面中间一颗 F8 键帽浮上来、按下（一圈涟漪），展开成设置窗口；色晕淡入，总览（当前关卡、三个数值、七个分区）浮上来，
    /// 停一会儿后标签页下划线从总览一路扫到回放（色晕跟着变色），回放页浮上来，按「观看这一局」，偏差曲线框放大成回放画面；11.6 秒起整个窗口缩小淡出。
    /// </summary>
    private static void SettingsScene()
    {
        if (_t < 7.7f || _t > 11.9f)
        {
            return;
        }

        var kc = WinBox.center;
        var keyIn = OutCubic(Seg(7.72f, 7.98f));
        var press = _t >= 8.04f ? Mathf.Sin(Mathf.PI * Seg(8.04f, 8.16f)) : 0;
        var open = InOutCubic(Seg(8.15f, 8.55f));
        if (_t < 8.6f)
        {
            var rp = Seg(8.06f, 8.5f);
            if (rp > 0 && rp < 1)
            {
                var rr = 40 + (90 * OutCubic(rp));
                Stroke(new Rect(kc.x - rr, kc.y - rr, rr * 2, rr * 2), With(Accent, 0.6f * (1 - rp)), 2, rr);
            }

            if (press > 0)
            {
                GlowAt(kc.x, kc.y, 120, Accent, 0.25f * press);
            }
        }

        var s = Mathf.Lerp(0.8f, 1, keyIn) * (1 - (0.08f * press));
        var kw = 78 * s;
        var kh = 66 * s;
        var r = new Rect(
            Mathf.Lerp(kc.x - (kw / 2), WinBox.x, open),
            Mathf.Lerp(kc.y - (kh / 2), WinBox.y, open),
            Mathf.Lerp(kw, WinBox.width, open),
            Mathf.Lerp(kh, WinBox.height, open));
        var gone = Seg(11.6f, 11.85f);
        var tabF = 5 * InOutCubic(Seg(9.25f, 9.75f));
        var (hue, hue2) = HueAtTab(tabF);
        var saved = ScaleAround(WinBox.center, 1 - (0.08f * OutCubic(gone)));
        var a = keyIn * (1 - gone);
        Alpha = a;
        if (open < 1)
        {
            var radius = Mathf.Lerp(10, 22, open);
            Fill(r, Mix(Surface3, Base, open), radius);
            Stroke(r, With(Color.white, 0.12f), 1, radius);
            Alpha = a * (1 - Seg(8.15f, 8.28f));
            Say("F8", r.center.x, r.center.y - 2, Mathf.Max(8, Mathf.RoundToInt(26 * s)), Text, Face.Mono, true, 0);
        }
        else
        {
            var washIn = Seg(8.45f, 8.9f);
            Shadow(WinBox, 26, 0.6f * a, 14);
            Wash(WinBox, Mix(Base, hue, washIn), Mix(Base, hue2, washIn), 22);
            Stroke(WinBox, With(Color.white, 0.08f), 1, 22);
            MiniTop(a * Seg(8.45f, 8.7f), tabF, hue);

            var ovOut = Seg(9.22f, 9.36f);
            if (ovOut < 1)
            {
                var m = Shift(-24 * OutCubic(ovOut), (1 - OutCubic(Seg(8.55f, 8.95f))) * 12);
                Alpha = a * OutCubic(Seg(8.55f, 8.9f)) * (1 - ovOut);
                OverviewMini();
                GUI.matrix = m;
            }

            var rIn = OutCubic(Seg(9.68f, 9.98f));
            if (rIn > 0)
            {
                var m = Shift(24 * (1 - rIn), 0);
                Alpha = a * rIn * (1 - Seg(10.15f, 10.28f));
                ReplayMini(Mathf.Sin(Mathf.PI * Seg(10.0f, 10.15f)), _t >= 10.15f);
                GUI.matrix = m;
            }

            if (_t >= 10.15f)
            {
                Alpha = a;
                ReplayView(InOutCubic(Seg(10.15f, 10.55f)), a);
            }
        }

        GUI.matrix = saved;
        Alpha = 1;
    }

    private static (Color Hue, Color Hue2) HueAtTab(float f)
    {
        var tabs = Tabs();
        var i = Mathf.Clamp(Mathf.FloorToInt(f), 0, 7);
        var j = Mathf.Min(7, i + 1);
        var k = f - i;
        return (Color.Lerp(tabs[i].Color, tabs[j].Color, k), Color.Lerp(TabHue2[i], TabHue2[j], k));
    }

    /// <summary>缩小的标题栏：标志、名字、八个标签页（下划线在第 tabF 个，可以是小数，带光）、返回游戏。放不下时标签页字号缩小。</summary>
    private static void MiniTop(float a, float tabF, Color hue)
    {
        var saved = Alpha;
        Alpha = a;
        var top = WinBox.y;
        Logo(new Rect(WinBox.x + 18, top + 16, 16, 14));
        Say(Lang.T("全节奏提示"), WinBox.x + 40, top + 23, 12, Text, Face.Display, true);
        var tabs = Tabs();
        var back = Lang.T("返回游戏");
        var backW = Measure(back, 10).x;
        var room = WinBox.xMax - 30 - backW - 26 - (WinBox.x + 116) - 10;
        var size = 10;
        float Total(int sz)
        {
            var sum = 0f;
            foreach (var (title, _) in tabs)
            {
                sum += Measure(title, sz).x + 13;
            }

            return sum;
        }

        while (size > 7 && Total(size) > room)
        {
            size--;
        }

        var xs = new float[tabs.Length];
        var ws = new float[tabs.Length];
        var x = WinBox.x + 116;
        for (var i = 0; i < tabs.Length; i++)
        {
            xs[i] = x;
            ws[i] = Measure(tabs[i].Title, size).x;
            x += ws[i] + 13;
            var on = Mathf.Max(0, 1 - Mathf.Abs(i - tabF));
            if (i > 0)
            {
                Circle(new Vector2(xs[i] - 5, top + 23), 2, With(tabs[i].Color, 0.8f));
            }

            Say(tabs[i].Title, xs[i], top + 23, size, Mix(Text3, Text, on), Face.Body, on > 0.5f);
        }

        var i0 = Mathf.Clamp(Mathf.FloorToInt(tabF), 0, 7);
        var i1 = Mathf.Min(7, i0 + 1);
        var f = tabF - i0;
        var ux = Mathf.Lerp(xs[i0], xs[i1], f);
        var uw = Mathf.Lerp(ws[i0], ws[i1], f);
        Glow(new Rect(ux - 6, top + 26, uw + 12, 12), With(hue, 0.6f));
        Fill(new Rect(ux, top + 31, uw, 2), hue, 1);
        var cap = new Rect(WinBox.xMax - 30 - backW - 26, top + 15, 20, 16);
        Fill(cap, With(Color.white, 0.08f), 4);
        Say("F8", cap.center.x, cap.center.y, 8, Text2, Face.Mono, true, 0);
        Say(back, cap.xMax + 6, top + 23, 10, Text2);
        Alpha = saved;
    }

    /// <summary>缩小的总览：当前关卡、三个常调数值的小卡片、七个分区（显示占两格，依次浮上来）。</summary>
    private static void OverviewMini()
    {
        var x0 = WinBox.x + 22;
        var y0 = WinBox.y + 52;
        Circle(new Vector2(x0 + 3, y0 + 8), 3, Ok);
        Say(Lang.T("当前关卡"), x0 + 12, y0 + 8, 9, Text2);
        Say("Crimson Tidal", x0, y0 + 36, 26, Text, Face.Display, true);
        Say(_autoKeys, x0, y0 + 62, 10, Text3);
        var dials = _dials;
        for (var i = 0; i < dials.Length; i++)
        {
            var d = new Rect(WinBox.xMax - 22 - ((3 - i) * 96) + 6, y0, 90, 72);
            Fill(d, With(Color.white, 0.045f), 12);
            Glow(new Rect(d.xMax - 60, d.y - 10, 66, 60), With(dials[i].Color, 0.35f));
            Say(dials[i].Label, d.x + 10, d.y + 14, 8, Text3);
            Say(dials[i].Value, d.x + 10, d.y + 38, 20, Text, Face.Mono, true);
            Fill(new Rect(d.x + 10, d.y + 57, d.width - 20, 3), With(Color.white, 0.1f), 1.5f);
            Fill(new Rect(d.x + 10, d.y + 57, (d.width - 20) * dials[i].Fill, 3), dials[i].Color, 1.5f);
        }

        var tabs = Tabs();
        var gx = WinBox.x + 22;
        var gy = y0 + 100;
        var gw = WinBox.width - 44;
        var gh = WinBox.yMax - 22 - gy;
        const float gap = 8;
        var cw = (gw - (gap * 3)) / 4;
        var rh = (gh - gap) / 2;
        var cells = Cells;
        var saved = Alpha;
        for (var i = 0; i < cells.Length; i++)
        {
            var (col, row, span) = cells[i];
            var (title, color) = tabs[i + 1];
            var p = OutCubic(Seg(8.62f + (i * 0.05f), 8.92f + (i * 0.05f)));
            Alpha = saved * p;
            var z = new Rect(gx + (col * (cw + gap)), gy + (row * (rh + gap)) + ((1 - p) * 10), (span * cw) + ((span - 1) * gap), rh);
            Fill(z, With(Color.white, 0.04f), 12);
            Glow(new Rect(z.x - 30, z.y - 30, 120, 90), With(color, 0.3f));
            Fill(new Rect(z.x + 10, z.y + 10, 18, 18), With(color, 0.22f), 6);
            Circle(new Vector2(z.x + 19, z.y + 19), 3.5f, color);
            Say(Ellipsize(title, 12, z.width - 44, Face.Display, true), z.x + 34, z.y + 19, 12, Text, Face.Display, true);
            Fill(new Rect(z.x + 10, z.y + 42, z.width * 0.45f, 5), With(Color.white, 0.16f), 2.5f);
            Fill(new Rect(z.xMax - 46, z.y + 40, 36, 10), With(color, 0.55f), 5);
            Fill(new Rect(z.x + 10, z.y + 62, z.width * 0.35f, 5), With(Color.white, 0.1f), 2.5f);
        }

        Alpha = saved;
    }

    /// <summary>回放页上偏差曲线框的位置（放大成回放画面的起点）。</summary>
    private static Rect ReplayBox => new(WinBox.x + 360, WinBox.y + 196, WinBox.width - 382, 74);

    /// <summary>缩小的回放页：关卡列表、这一关的每一局、详情（准确率、平均偏差、偏差曲线框）和金色的「观看这一局」（press 时按下去）。</summary>
    private static void ReplayMini(float press, bool hideBox)
    {
        var x = WinBox.x + 22;
        var top = WinBox.y;
        Say(Lang.T("回放"), x, top + 76, 30, Text, Face.Display, true);
        var tag = Lang.T("试验性");
        var tagW = Measure(tag, 8, Face.Body, true).x + 12;
        var tx = x + Measure(Lang.T("回放"), 30, Face.Display, true).x + 10;
        Fill(new Rect(tx, top + 66, tagW, 16), With(Warn, 0.16f), 4);
        Say(tag, tx + (tagW / 2), top + 74, 8, Warn, Face.Body, true, 0);

        var levels = Levels;
        var dots = LevelDots;
        for (var i = 0; i < levels.Length; i++)
        {
            var y = top + 112 + (i * 34);
            if (i == 0)
            {
                Gradient(new Rect(x, y - 13, 148, 28), With(Gold, 0.25f), With(Color.white, 0.02f), 8);
                Fill(new Rect(x - 1, y - 6, 2, 14), Color.white, 1);
            }

            Circle(new Vector2(x + 14, y), 7, dots[i]);
            Say(levels[i], x + 28, y, 10, Text, Face.Body, true);
        }

        var runs = _runs;
        for (var i = 0; i < runs.Length; i++)
        {
            var y = top + 112 + (i * 34);
            if (i == 0)
            {
                Fill(new Rect(x + 164, y - 13, 160, 28), With(Color.white, 0.06f), 8);
            }

            Say(runs[i].When, x + 174, y, 9, i == 0 ? Text : Text2, Face.Mono);
            Say(Ellipsize(runs[i].Result, 9, 100), x + 210, y, 9, i == 0 ? Text : Text2);
        }

        var dx = WinBox.x + 360;
        var dy = top + 96;
        Say("Linear Ring", dx, dy + 12, 18, Text, Face.Display, true);
        var metrics = _metrics;
        for (var i = 0; i < metrics.Length; i++)
        {
            Say(metrics[i].Value, dx + (i * 90), dy + 44, 13, Text, Face.Mono, true);
            Say(metrics[i].Label, dx + (i * 90), dy + 60, 8, Text3);
        }

        if (!hideBox)
        {
            var b = ReplayBox;
            Fill(b, With(Color.black, 0.3f), 10);
            Curve(new Rect(b.x + 6, b.y, b.width - 12, b.height), 1, 5, With(Gold, 0.9f));
        }

        CtaButton(new Rect(dx, top + 290, 150, 38), Lang.T("观看这一局"), Gold, press);
    }

    /// <summary>偏差曲线：一串小方点连成的起伏线（IMGUI 没有画线，用 1.6 像素的小方块排成），p 是从左往右画出来的比例。</summary>
    private static void Curve(Rect r, float p, float amp, Color c)
    {
        const int n = 160;
        var last = Mathf.RoundToInt(n * Mathf.Clamp01(p));
        for (var k = 0; k <= last; k++)
        {
            var u = k / (float)n * 60;
            var x = r.x + (r.width * k / n);
            var y = r.center.y - (Mathf.Sin(u * 0.5f) * amp * Mathf.Cos(u * 0.13f)) - (u > 42 && u < 45 ? amp * 2.4f : 0);
            Fill(new Rect(x - 0.8f, y - 0.8f, 1.6f, 1.6f), c);
        }
    }

    /// <summary>渐变主按钮（同设置窗口）：亮到暗的渐变、底下一团光、按下时缩小一点；右边一颗 Enter 键帽。</summary>
    private static void CtaButton(Rect r, string label, Color hue, float press)
    {
        var saved = ScaleAround(r.center, 1 - (0.04f * press));
        GlowAt(r.center.x, r.center.y + 8, r.width * 0.7f, hue, 0.35f + (0.25f * press));
        Gradient(r, Color.Lerp(hue, Color.white, 0.45f), hue, r.height * 0.32f);
        var size = Mathf.RoundToInt(r.height * 0.36f);
        Say(Ellipsize(label, size, r.width - 64, Face.Display, true), r.x + 14, r.center.y, size, Ink, Face.Display, true);
        var key = new Rect(r.xMax - 44, r.center.y - 9, 36, 18);
        Fill(key, With(Color.black, 0.14f), 5);
        Say("Enter", key.center.x, key.center.y, 9, Ink, Face.Mono, true, 0);
        GUI.matrix = saved;
    }

    /// <summary>
    /// 回放画面：偏差曲线框（共享元素）放大到整个窗口内容区；砖块浮现，顶上「回放」小胶囊落下，底部居中的浮动控制栏升上来
    /// （播放键、时间、进度条和偏差曲线、倍速），右边三张玻璃卡片依次滑进来（这一下、整局偏差分布、准确率）。
    /// </summary>
    private static void ReplayView(float ex, float a)
    {
        var from = ReplayBox;
        var to = new Rect(WinBox.x + 1, WinBox.y + 42, WinBox.width - 2, WinBox.height - 43);
        var r = new Rect(Mathf.Lerp(from.x, to.x, ex), Mathf.Lerp(from.y, to.y, ex), Mathf.Lerp(from.width, to.width, ex), Mathf.Lerp(from.height, to.height, ex));
        Alpha = a;
        var radius = Mathf.Lerp(10, 0, ex);
        Gradient(r, Color.Lerp(new Color(0.063f, 0.067f, 0.078f, 1), new Color(0.114f, 0.133f, 0.2f, 1), ex), new Color(0.043f, 0.047f, 0.063f, 1),
            Mathf.Max(radius, 0.01f));
        Glow(new Rect(r.x, r.y, r.width * 0.8f, r.height * 0.8f), With(Gold, 0.22f));

        Alpha = a * Seg(10.37f, 10.67f);
        for (var k = 0; k < 9; k++)
        {
            Fill(new Rect(to.x + 70 + (k * 44), to.y + 150 + (Mathf.Sin(k * 0.8f) * 24), 36, 36), k == 4 ? With(Gold, 0.55f) : With(Color.white, 0.08f), 6);
        }

        var t1 = OutCubic(Seg(10.42f, 10.67f));
        Alpha = a * t1;
        var tagText = Lang.T("回放");
        var tagW = Measure(tagText, 12, Face.Body, true).x + 44;
        var tag = new Rect(to.center.x - (tagW / 2), to.y + 14 - ((1 - t1) * 22), tagW, 26);
        Fill(tag, new Color(0.063f, 0.071f, 0.09f, 0.78f), 13);
        Circle(new Vector2(tag.x + 16, tag.center.y), 4, Gold);
        Say(tagText, tag.x + 28, tag.center.y, 12, Text, Face.Body, true);

        // 底部居中的浮动控制栏
        var t2 = OutCubic(Seg(10.47f, 10.77f));
        Alpha = a * t2;
        var bar = new Rect(to.center.x - 210, to.yMax - 64 + ((1 - t2) * 40), 420, 48);
        Shadow(bar, 14, 0.55f * a * t2, 10);
        Fill(bar, new Color(0.063f, 0.071f, 0.09f, 0.78f), 18);
        Stroke(bar, With(Color.white, 0.08f), 1, 18);
        var play = new Vector2(bar.x + 26, bar.center.y);
        GlowAt(play.x, play.y, 30, Gold, 0.4f);
        Gradient(new Rect(play.x - 16, play.y - 16, 32, 32), Color.Lerp(Gold, Color.white, 0.4f), Gold, 16);
        Icon(play, 16, "play", Ink);
        Say("0:42", bar.x + 52, bar.center.y, 13, Text, Face.Mono, true);
        var track = new Rect(bar.x + 96, bar.center.y - 1, bar.width - 156, 2);
        Fill(track, With(Color.white, 0.1f));
        var cp = OutCubic(Seg(10.59f, 11.17f));
        Fill(new Rect(track.x, track.y, track.width * 0.31f * cp, 2), Gold);
        Curve(new Rect(track.x, track.y - 14, track.width, 12), cp, 3, With(Gold, 0.85f));
        Say("1×", bar.xMax - 30, bar.center.y, 12, Text2, Face.Mono, true, 0);

        // 右边三张玻璃卡片
        var titles = _cardTitles;
        for (var i = 0; i < titles.Length; i++)
        {
            var c = OutCubic(Seg(10.59f + (i * 0.07f), 10.89f + (i * 0.07f)));
            Alpha = a * c;
            var card = new Rect(to.xMax - 164 + ((1 - c) * 60), to.y + 52 + (i * 60), 150, 52);
            Fill(card, new Color(0.063f, 0.071f, 0.09f, 0.72f), 12);
            Say(Ellipsize(titles[i], 10, card.width - 24), card.x + 12, card.y + 15, 10, Text3);
            if (i == 0)
            {
                Say(Lang.T("{0} 毫秒", "+12"), card.x + 12, card.y + 35, 14, Warn, Face.Mono, true);
            }
            else if (i == 1)
            {
                for (var k = 0; k < 12; k++)
                {
                    var hh = 20 * Mathf.Exp(-Mathf.Pow((k - 5.5f) / 2.4f, 2));
                    Fill(new Rect(card.x + 12 + (k * 11), card.y + 46 - hh, 8, hh), With(Gold, 0.8f), 2);
                }
            }
            else
            {
                Say("97.84%", card.x + 12, card.y + 35, 14, Text, Face.Mono, true);
            }
        }

        Alpha = a;
    }
}
