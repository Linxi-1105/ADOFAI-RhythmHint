using System;
using System.Globalization;
using RhythmHint.Core;
using UnityEngine;
using static RhythmHint.WindowSkin;

namespace RhythmHint;

/// <summary>设置窗口：排键和专属手序两类的详情页。键数、键位和快捷键在 SettingsWindow.Keys.cs。</summary>
internal sealed partial class SettingsWindow
{
    /// <summary>多押里相邻两块最多隔多久（毫秒）：平常、谱面为此加速时。只读 FingeringOptions 的默认值，不在设置里调。</summary>
    private static readonly int CloseChordGapMs = Mathf.RoundToInt((float)(new FingeringOptions().ChordCloseGap * 1000));

    private static readonly int MaxChordGapMs = Mathf.RoundToInt((float)(new FingeringOptions().ChordMaxGap * 1000));

    /// <summary>间隔（毫秒）相当于多少 BPM 的直线：180° 直线每块砖一拍，BPM = 60000 / 毫秒。</summary>
    private static int StraightBpm(int ms) => Mathf.RoundToInt(60000f / Mathf.Max(1, ms));

    private static (string Main, string Other, string Right, string Left) Hands(Settings s)
    {
        var (right, left) = (Lang.T("右手"), Lang.T("左手"));
        return s.LeftHanded ? (left, right, right, left) : (right, left, right, left);
    }

    // ---------- 排键 ----------

    /// <summary>
    /// 排键：排法四张卡片（交替优先的参数在下面展开）、节奏分界（设置左、刻度尺右）、惯用手与多押（设置左、键位图右），
    /// 轮指和几个毫秒参数收在「更多设置」。按拍分手不读节奏分界、多押前后让手、同键最短间隔，选它时这几项收起（2026-11-26 用户）。
    /// </summary>
    private void RulesPage(Settings s, Overlay overlay)
    {
        var (main, other, right, left) = Hands(s);
        _ui.Point = OverlayPart.Lanes;
        StyleCard(s, main, other);

        var ownGaps = s.ActiveStyle == FingeringStyle.SteadyHands;
        if (_ui.BeginFold("rhythmCard", !ownGaps))
        {
            // 节奏分界：2026-11-25 用户让放在外面，单手连点跟不上时第一个要调的就是它
            _ui.BeginCard("rhythm", "gauge", Lang.T("节奏分界"));
            var ruler = _ui.BeginSplit("rhythm", 420, 420f / 104f);
            var alternate = Lang.T("左右交替");
            SettingsArt.Ruler(ruler, s.ResetWindowMs, s.UseRoll ? Lang.T("同手轮指") : alternate, alternate, Lang.T("{0}食指单点", main), Lang.T("相邻两块砖的间隔"));
            s.ResetWindowMs = _ui.SliderInt("reset", "clock", Lang.T("换手间隔"),
                Lang.T("两下间隔超过此值时{0}食指连点，短于此值时左右手交替；当前相当于 {1} BPM 的直线。", main, StraightBpm(s.ResetWindowMs)), s.ResetWindowMs, 100, 300, 5, v => Ms(v));
            _ui.Hint(Lang.T("单点连打难以跟上时可调大此值，更多音符将改为左右交替。"), 10);
            _ui.EndSplit();
            _ui.EndCard();
        }

        _ui.EndFold();

        // 惯用手与多押：两个选择 + 键位图（主手橙框、多押用的键蓝光，左撇子是整套左右镜像）
        _ui.BeginCard("hands", "keyboard", Lang.T("惯用手与多押"));
        var map = _ui.BeginSplit("hands", 420, 420f / 112f);
        var chordLeft = s.LeftHanded != s.ChordsOnOtherHand;
        SettingsArt.HandMap(map, KeyBindings.Split(s.KeyLabels), s.LeftHanded, chordLeft, left, right, Lang.T("主手"));
        s.LeftHanded = _ui.Choice("hand", "hand", Lang.T("惯用手"), Lang.T("主手：慢速单点、停顿后起手"), s.LeftHanded, right, left);
        s.ChordsOnOtherHand = _ui.Choice("chordhand", "chord", Lang.T("多押用手"), Lang.T("多押优先使用"), s.ChordsOnOtherHand, Lang.T("同惯用手"), Lang.T("另一只手"));
        _ui.EndSplit();
        _ui.EndCard();

        var ids = ownGaps ? new[] { "roll", "outer", "angle" } : new[] { "roll", "outer", "focus", "jack", "angle" };
        More(Lang.T("轮指{0}", s.UseRoll ? Lang.T("开启") : Lang.T("关闭")), ids, () => AdvancedRows(s, ownGaps));

        _ui.Point = OverlayPart.None;
        var label = Lang.T("重新排键");
        var row = _ui.Take(36);
        if (_ui.Button("rebuild", new Rect(row.x, row.y, Ui.ButtonWidth(label, "refresh"), 36), label, "refresh"))
        {
            overlay.RequestRebuild();
        }

        _ui.Gap(10);
        _ui.Feedback(overlay.Feedback, Overlay.RulesArea, 0);
    }

    /// <summary>排法：四张卡片一排（按拍分手、右手稳拍是 Linxi-1105 的试验性排法）；选了交替优先，它自己的参数在下面展开（左边一道黄条）。</summary>
    private void StyleCard(Settings s, string main, string other)
    {
        _ui.BeginCard("style", "hand", Lang.T("排法"));
        var styles = new[] { FingeringStyle.TimeReset, FingeringStyle.ReviewPreferenceV1, FingeringStyle.SteadyHands, FingeringStyle.ReviewedTime };
        var picked = Options("rstyle", new (string, string?, string, Action<Rect>?, bool)[]
        {
            (Lang.T("标准"), Lang.T("默认"), Lang.T("较慢时{0}食指连点，稍快时左右手交替，很快时同一只手几根手指轮流按。适合大多数关卡。", main), null, s.ActiveStyle == styles[0]),
            (Lang.T("交替优先"), Lang.T("试验性"), Lang.T("四五下的快速短串改用左右手食指交替，少用同一只手轮指；多押前后少换手。"), null, s.ActiveStyle == styles[1]),
            (Lang.T("按拍分手"), Lang.T("试验性"), Lang.T("按音符落在哪一拍决定用哪只手，让两只手各自打稳自己的节奏。"), null, s.ActiveStyle == styles[2]),
            (Lang.T("右手稳拍（强弱拍）"), Lang.T("试验性"), Lang.T("{0}跟住均匀的主拍，{1}补主拍之间的音；只看相邻两下隔多久。", main, other), null, s.ActiveStyle == styles[3]),
        }, 0, perRow: 2);
        if (picked >= 0)
        {
            s.ActiveStyle = styles[picked];
        }

        _ui.Gap(10);
        if (_ui.BeginFold("alternate", s.ActiveStyle == FingeringStyle.ReviewPreferenceV1))
        {
            var (x, width) = (_ui.X, _ui.Width);
            _ui.X += Ui.Pad;
            _ui.Width -= Ui.Pad * 2;
            _ui.BeginCard("alternateGroup", fill: Well, bar: Warn);
            _ui.Gap(8);
            _ui.Hint(Lang.T("以下参数只对交替优先排法起作用；含长按的关卡与标准排法相同。"), 4);
            var half = Mathf.Max(36f, s.ResetWindowMs / 2f);
            s.ReviewShortMinGapMs = _ui.SliderInt("minGap", null, Lang.T("短串最短间隔"), null, s.ReviewShortMinGapMs, 35, Mathf.FloorToInt(half), 1, v => Ms(v));
            s.ReviewShortMaxGapMs = _ui.Slider("maxGap", null, Lang.T("短串最长间隔"), null, s.ReviewShortMaxGapMs, s.ReviewShortMinGapMs,
                Mathf.Max(s.ReviewShortMinGapMs, half), 0.5f, v => v.ToString("0.0", CultureInfo.InvariantCulture) + " ms");
            s.ReviewShortMinNotes = _ui.SliderInt("minNotes", null, Lang.T("短串最少音符数"), null, s.ReviewShortMinNotes, 2, 8, 1, v => v.ToString(CultureInfo.InvariantCulture));
            s.ReviewShortMaxNotes = _ui.SliderInt("maxNotes", null, Lang.T("短串最多音符数"), null, s.ReviewShortMaxNotes, s.ReviewShortMinNotes, 16, 1,
                v => v.ToString(CultureInfo.InvariantCulture));
            s.KeepReviewRangesOrdered();
            s.ReviewTimingToleranceMs = _ui.Slider("tolerance", null, Lang.T("节奏允许误差"), null, s.ReviewTimingToleranceMs, 0f, 10f, 0.5f,
                v => v.ToString("0.0", CultureInfo.InvariantCulture) + " ms");
            _ui.Hint(Lang.T("间隔和音符数都在范围内、节奏均匀的连打改用左右食指交替；最长间隔不超过换手间隔的一半，更快或更长的仍按轮指。"), 10);
            _ui.EndCard();
            _ui.X = x;
            _ui.Width = width;
        }

        _ui.EndFold();
        _ui.EndCard();
    }

    /// <summary>「更多设置」里的轮指和几个毫秒参数。</summary>
    private void AdvancedRows(Settings s, bool ownGaps)
    {
        var keys = KeyBindings.Split(s.KeyLabels);
        s.UseRoll = _ui.Switch("roll", "roll", Lang.T("极快时同手轮指"), s.UseRoll ? null : Lang.T("轮指关闭时只用 {0}、{1}。", KeyBindings.Display(keys[1]), KeyBindings.Display(keys[2])), s.UseRoll);
        s.OuterRoll = _ui.Switch("outer", "swap", Lang.T("外侧手指先按"), null, s.OuterRoll);
        if (s.UseRoll)
        {
            RollOrder(s, keys);
        }

        if (!ownGaps)
        {
            s.ChordFocusMs = _ui.SliderInt("focus", "chord", Lang.T("多押前后让手"), s.ActiveStyle == FingeringStyle.ReviewPreferenceV1
                    ? Lang.T("与多押相隔不超过此值的单押交给另一只手，按多押的手专心按多押；交替优先排法下超出换手间隔的部分不起作用；0 为不让手。")
                    : Lang.T("与多押相隔不超过此值的单押交给另一只手，按多押的手专心按多押；0 为不让手。"),
                s.ChordFocusMs, 0, 800, 10, v => Ms(v));
            s.JackWindowMs = _ui.SliderInt("jack", "repeat", Lang.T("同键最短间隔"),
                Lang.T("同一个键两次按下至少相隔此值；当前相当于 {0} BPM 的直线。", StraightBpm(s.JackWindowMs)), s.JackWindowMs, 50, 300, 5, v => Ms(v));
        }

        s.ChordAngleDeg = _ui.SliderInt("angle", "angle", Lang.T("合成多押的转角"),
            Lang.T("相邻两块砖的转角不超过此值、且相隔不超过 {0} 毫秒（谱面为此加速时为 {1} 毫秒）时，当作同时按下的多押；连续 5 块以上算连打。",
                CloseChordGapMs, MaxChordGapMs), s.ChordAngleDeg, 0, 60, 1,
            v => v.ToString(CultureInfo.InvariantCulture) + "°");
    }

    /// <summary>轮指顺序：四个键帽中间画箭头（外侧先按 K J D F，食指先按 J K F D；左撇子左右镜像；写玩家自己的键位）。</summary>
    private void RollOrder(Settings s, string[] keys)
    {
        var lanes = s.OuterRoll
            ? (s.LeftHanded ? new[] { 0, 1, 3, 2 } : new[] { 3, 2, 0, 1 })
            : (s.LeftHanded ? new[] { 1, 0, 2, 3 } : new[] { 2, 3, 1, 0 });
        const float cap = 38;
        const float arrow = 26;
        var width = (4 * cap) + (3 * arrow);
        var r = _ui.Row("right", Lang.T("轮指顺序"), null, width, cap);
        for (var i = 0; i < 4; i++)
        {
            var x = r.x + (i * (cap + arrow));
            var shown = KeyBindings.Display(keys[lanes[i]]);
            SettingsArt.Cap(new Rect(x, r.y, cap, cap), shown, i == 0, shown.Length > 3 ? 11 : 14);
            if (i < 3)
            {
                Icon(new Vector2(x + cap + (arrow / 2), r.center.y - 1), 14, "right", Text3);
            }
        }
    }

    // ---------- 专属手序 ----------

    /// <summary>专属手序：上面编辑入口（缩略图、按钮、手序文件夹），下面左边本关手序、右边使用方法，两列等高。</summary>
    private void CustomPage(Settings s, Overlay overlay)
    {
        EditorCard(overlay);
        _ui.BeginColumns("custom");
        FingeringStatusCard(s, overlay, overlay.Current.Snapshot?.Fingering);
        _ui.NextColumn();
        HowToCard();
        _ui.EndColumns();
    }

    /// <summary>编辑器入口：示意图、大号「编辑本关手序」、结果说明；同一排是打开手序文件夹、桌面快捷方式。</summary>
    private void EditorCard(Overlay overlay)
    {
        _ui.BeginCard("editor", "edit", Lang.T("编辑本关手序"));
        var label = Lang.T("编辑本关手序");
        var message = overlay.EditorMessage;
        const float artW = 200;
        var textX = _ui.X + Ui.Pad + artW + 22;
        var textW = _ui.Width - (textX - _ui.X) - Ui.Pad;
        var mh = WrappedHeight(message, 13, textW);
        var r = _ui.Take(Mathf.Max(128, 8 + 46 + 12 + mh + 14 + 36 + 8));
        SettingsArt.EditorArt(new Rect(r.x + Ui.Pad, r.y + 6, artW, r.height - 12), SettingsArt.KeyLabels(Main.Settings));
        var y = r.y + 8;
        var bw = Ui.ButtonWidth(label, "edit", true);
        if (_ui.Button("open", new Rect(textX, y, bw, 46), label, "edit", ButtonKind.Primary, true))
        {
            overlay.OpenEditor();
        }

        Label(new Rect(textX, y + 58, textW, mh), message, 13, Text3, wrap: true, anchor: TextAnchor.UpperLeft);

        // 桌面快捷方式是 Windows 的 .lnk，别的系统不显示
        var x = textX;
        var by = y + 58 + mh + 14;
        var folder = Lang.T("打开手序文件夹");
        var fw = Ui.ButtonWidth(folder, "folder");
        if (_ui.Button("folder", new Rect(x, by, fw, 36), folder, "folder"))
        {
            overlay.OpenFingeringFolder();
        }

        if (Application.platform == RuntimePlatform.WindowsPlayer)
        {
            var shortcut = Lang.T("创建桌面快捷方式");
            if (_ui.Button("shortcut", new Rect(x + fw + 8, by, Ui.ButtonWidth(shortcut, "shortcut"), 36), shortcut, "shortcut"))
            {
                overlay.CreateEditorShortcut();
            }
        }

        _ui.Mark("edit", r);
        _ui.Gap(6);
        _ui.Feedback(overlay.Feedback, Overlay.EditorArea);
        _ui.EndCard();
    }

    /// <summary>本关用的是哪份手序 + 开关；分不清是哪份、或者玩家选过时列出候选（选择按谱面指纹记住）。</summary>
    private void FingeringStatusCard(Settings s, Overlay overlay, FingeringResult? fingering)
    {
        _ui.BeginCard("fingering", "file", Lang.T("本关手序"), stretch: true);
        s.UseCustomFingering = _ui.Switch("usecustom", "file", Lang.T("使用专属手序"), overlay.FingeringStatus, s.UseCustomFingering);
        if (fingering != null && (fingering.Candidates.Count > 0 || fingering.ChosenByPlayer))
        {
            _ui.Gap(6);
            for (var i = 0; i < fingering.Candidates.Count; i++)
            {
                var c = fingering.Candidates[i];
                if (Candidate("cand" + i, c.Name, Lang.T("对上 {0}/{1}", c.MatchedHits, c.TotalHits), fingering.UsedFile == c.Name))
                {
                    overlay.ChooseFingering(c.Name);
                }
            }

            if (Candidate("none", Lang.T("都不用"), null, fingering.ChosenByPlayer && fingering.UsedFile.Length == 0))
            {
                overlay.ChooseFingering(string.Empty);
            }

            if (fingering.ChosenByPlayer && Candidate("auto", Lang.T("重新自动识别"), null, false, "refresh"))
            {
                overlay.ChooseFingering(null);
            }

            _ui.Gap(8);
        }

        _ui.EndCard();
    }

    /// <summary>候选手序的一行：单选圆点、名字、右边对上了多少。</summary>
    private bool Candidate(string id, string name, string? meta, bool selected, string? icon = null)
    {
        var r = _ui.Take(46);
        var item = new Rect(r.x + Ui.Pad, r.y, r.width - (Ui.Pad * 2), 40);
        var clicked = _ui.Click(item);
        var hover = _ui.Hover(id, item);
        var t = Motion.Ease("custom:" + id, selected ? 1 : 0, 0.18f);
        Fill(item, Mix(Surface2, Surface3, hover), 9);
        Stroke(item, Mix(Border, With(_ui.Hue, 0.6f), t), 1, 9);
        var dot = new Vector2(item.x + 22, item.center.y);
        if (icon != null)
        {
            Icon(dot, 16, icon, Text2);
        }
        else
        {
            Stroke(new Rect(dot.x - 8, dot.y - 8, 16, 16), Mix(Border2, _ui.Hue, t), 2, 8);
            Circle(dot, 4 * t, _ui.Hue);
        }

        var metaW = meta == null ? 0 : Measure(meta, 12, Face.Mono).x;
        Label(new Rect(item.x + 42, item.y, item.width - 60 - metaW, item.height), Ellipsize(name, 14, item.width - 60 - metaW), 14, Text);
        if (meta != null)
        {
            Label(new Rect(item.xMax - 14 - metaW, item.y, metaW + 2, item.height), meta, 12, Text3, Face.Mono);
        }

        return clicked;
    }

    /// <summary>使用方法：三步竖排，编号圆圈之间一条虚线。</summary>
    private void HowToCard()
    {
        var steps = new (string Icon, string Title, string Desc)[]
        {
            ("play", Lang.T("进入关卡"), Lang.T("游玩或在编辑器中试玩时，点击编辑本关手序。")),
            ("edit", Lang.T("在浏览器中修改"), Lang.T("逐个音符改键并保存，保存后立即生效。")),
            ("share", Lang.T("自动使用与分享"), Lang.T("再次进入这首歌时自动使用；也可以把文件发给他人。")),
        };
        _ui.BeginCard("howto", "flag", Lang.T("使用方法"), stretch: true);
        var textX = _ui.X + Ui.Pad + 52;
        var textW = _ui.Width - (textX - _ui.X) - Ui.Pad;
        for (var i = 0; i < steps.Length; i++)
        {
            var dh = WrappedHeight(steps[i].Desc, 13, textW);
            var r = _ui.Take(Mathf.Max(54, 26 + dh + 12));
            var circle = new Vector2(_ui.X + Ui.Pad + 19, r.y + 22);
            if (i < steps.Length - 1)
            {
                for (var d = circle.y + 24; d < r.yMax + 2; d += 8)
                {
                    Fill(new Rect(circle.x, d, 1, 4), Border2);
                }
            }

            Circle(circle, 18, Surface3);
            Stroke(new Rect(circle.x - 18, circle.y - 18, 36, 36), Border2, 1, 18);
            Icon(circle, 17, steps[i].Icon, _ui.HueLight);
            Label(new Rect(textX, r.y + 2, textW, 22), (i + 1).ToString(CultureInfo.InvariantCulture) + ". " + steps[i].Title, 14, Text, bold: true);
            Label(new Rect(textX, r.y + 26, textW, dh), steps[i].Desc, 13, Text3, wrap: true, anchor: TextAnchor.UpperLeft);
        }

        _ui.Gap(4);
        _ui.Hint(Lang.T("手序文件放进手序文件夹后就不用再管：进到对应的歌时自动使用；谱面更新后对不上的地方改用自动排键，并在开局时提醒。"));
        _ui.EndCard();
    }
}
