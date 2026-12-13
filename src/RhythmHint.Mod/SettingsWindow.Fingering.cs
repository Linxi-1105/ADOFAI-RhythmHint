using System;
using System.Globalization;
using System.Linq;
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
    /// 排键页（2026-12-13 用户：按现在的排法重做）：时间分组（三档速度和双押各按哪几个键、换手间隔、极快时同手轮指）、
    /// 惯用手与手区（手区示意、惯用手、一号键、多押用手）、强弱拍（只有 4K）；各套键位分开调一号二号、同键最短间隔、
    /// 合成多押的转角收进更多设置。示例和示意图按这一关（不在关卡里时按演示）现在的键数画。
    /// </summary>
    private void RulesPage(Settings s, Overlay overlay)
    {
        var count = _keyPicker.SelectedCount(s, overlay.Frame.Keys);
        _ui.Point = OverlayPart.Lanes;
        GroupingCard(s, count);
        HandsCard(s, count);
        AccentCard(s);

        var showJack = s.Accent != AccentStrength.Off || s.AutoKeyCount || s.KeyCount > Lanes.Count;
        var ids = showJack ? new[] { "leftZone", "rightZone", "jack", "angle" } : new[] { "leftZone", "rightZone", "angle" };
        More(Lang.T("合成多押的转角 {0}°", s.ChordAngleDeg), ids, () =>
        {
            _ui.Point = OverlayPart.Keys;
            _keyPicker.DrawZones(_ui, s, count);
            _ui.Point = OverlayPart.Lanes;
            AdvancedRows(s, showJack);
        });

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

    /// <summary>时间分组：先画三档速度和双押各按哪几个键，再调分界（换手间隔）和极快时要不要同手轮指，示例跟着变。</summary>
    private void GroupingCard(Settings s, int count)
    {
        _ui.BeginCard("grouping", "gauge", Lang.T("时间分组"));
        _ui.Hint(Lang.T("按相邻两下的间隔分为三档：较慢时惯用手的一号键连点，较快时两只手的一号键交替，极快时每只手先按二号、再按一号。"), 10);
        TiersRow(s, count);
        s.ResetWindowMs = _ui.SliderInt("reset", "clock", Lang.T("换手间隔"),
            Lang.T("间隔长于此值时用惯用手的一号键连点。当前分界相当于 {0} BPM 的直线；单点连打难以跟上时可调大。", StraightBpm(s.ResetWindowMs)),
            s.ResetWindowMs, 100, 300, 5, v => Ms(v));
        s.UseRoll = _ui.Switch("roll", "roll", Lang.T("极快时同手轮指"), Lang.T("关闭后极快段也由两只手的一号键交替。"), s.UseRoll);
        _ui.EndCard();
    }

    /// <summary>惯用手与手区：右边手区示意（一号、二号标在键上，惯用手那组描框），左边惯用手、一号键、多押用手三项。</summary>
    private void HandsCard(Settings s, int count)
    {
        var (right, left) = (Lang.T("右手"), Lang.T("左手"));
        _ui.BeginCard("hands", "hand", Lang.T("惯用手与手区"));
        var map = _ui.BeginSplit("hands", 420, 420f / 124f);
        SettingsArt.ZoneMap("rules:zone", map, KeyBindings.Split(s.KeyLabelsFor(count), count), s.Roles, s.LeftHanded,
            left, right, Lang.T("惯用手"), Lang.T("一号"), Lang.T("二号"));
        s.LeftHanded = _ui.Choice("hand", "hand", Lang.T("惯用手"), Lang.T("负责慢速单点和停顿后起手"), s.LeftHanded, right, left);
        FirstKeyChoice(s, "first");
        s.ChordsOnOtherHand = _ui.Choice("chordhand", "chord", Lang.T("多押用手"), Lang.T("双押由同一只手的一号、二号一起按"), s.ChordsOnOtherHand, Lang.T("同惯用手"), Lang.T("另一只手"));
        _ui.EndSplit();
        _ui.EndCard();
    }

    /// <summary>
    /// 一号键用哪根手指：食指（默认，每只手从中间数第一个键）或中指，4K、6K、8K 两只手一起改。
    /// 在更多设置里给某一套、某只手单独互换过时两个都不选，再选一次就统一。
    /// </summary>
    private void FirstKeyChoice(Settings s, string id)
    {
        var swaps = new[] { s.SwapLeft4, s.SwapRight4, s.SwapLeft6, s.SwapRight6, s.SwapLeft8, s.SwapRight8 };
        var selected = swaps.All(v => !v) ? 0 : swaps.All(v => v) ? 1 : -1;
        var sub = selected < 0 ? Lang.T("各套键位已分别设置，重新选择将统一修改") : Lang.T("负责慢速单点的手指");
        var picked = _ui.Choice(id, "hand", Lang.T("一号键"), sub, selected, Lang.T("食指"), Lang.T("中指"));
        if (picked >= 0 && picked != selected)
        {
            var swap = picked == 1;
            s.SwapLeft4 = s.SwapRight4 = s.SwapLeft6 = s.SwapRight6 = s.SwapLeft8 = s.SwapRight8 = swap;
        }
    }

    /// <summary>一号键现在用哪根手指（搜索结果里显示）；各套键位分开设置过时写「各套不同」。</summary>
    private static string FirstKeyName(Settings s)
    {
        var swaps = new[] { s.SwapLeft4, s.SwapRight4, s.SwapLeft6, s.SwapRight6, s.SwapLeft8, s.SwapRight8 };
        return swaps.All(v => !v) ? Lang.T("食指") : swaps.All(v => v) ? Lang.T("中指") : Lang.T("各套不同");
    }

    /// <summary>三档速度和双押的示例（四块并排）。</summary>
    private void TiersRow(Settings s, int count)
    {
        var r = _ui.Take(100);
        SettingsArt.Tiers(new Rect(r.x + Ui.Pad, r.y + 2, r.width - (Ui.Pad * 2), 88), TierItems(s, count));
        _ui.Mark("tiers", r);
    }

    /// <summary>
    /// 按玩家现在的设置算出某个键数下三档速度和双押各按哪几个键，和 NotePlanner 的时间分组一致（2026-12-13 用排键代码核对过：
    /// 默认 4K 慢速 J J J、较快 J F J F、极快 K J D F、双押 J+K；左手、一号换成中指、多押换手都对得上）。不含强弱拍的调整。
    /// </summary>
    private static (string Title, string Range, string[] Keys, Color Color, bool Chord)[] TierItems(Settings s, int count)
    {
        var layout = KeyLayout.Of(count);
        var keys = Array.ConvertAll(KeyBindings.Split(s.KeyLabelsFor(count), count), KeyBindings.Display);
        var roles = s.Roles;
        var main = s.LeftHanded ? 0 : 1;
        var other = 1 - main;
        string Key(int hand, int role)
        {
            var key = keys[roles.Lane(layout, hand, role)];
            return key.Length > 0 ? key : "—";
        }

        var reset = s.ResetWindowMs;
        var half = (reset / 2f).ToString("0.#", CultureInfo.InvariantCulture);
        var alternate = new[] { Key(main, 0), Key(other, 0), Key(main, 0), Key(other, 0) };
        var chordHand = s.ChordsOnOtherHand ? other : main;
        var chord = new[] { roles.Lane(layout, chordHand, 0), roles.Lane(layout, chordHand, 1) }
            .OrderBy(lane => lane).Select(lane => keys[lane].Length > 0 ? keys[lane] : "—").ToArray();
        return new[]
        {
            (Lang.T("慢速"), string.Format(CultureInfo.InvariantCulture, "> {0} ms", reset), new[] { Key(main, 0), Key(main, 0), Key(main, 0) }, Accent, false),
            (Lang.T("较快"), string.Format(CultureInfo.InvariantCulture, "{0}–{1} ms", half, reset), alternate, Blue, false),
            (Lang.T("极快"), string.Format(CultureInfo.InvariantCulture, "≤ {0} ms", half),
                s.UseRoll ? new[] { Key(main, 1), Key(main, 0), Key(other, 1), Key(other, 0) } : alternate, Purple, false),
            (Lang.T("双押"), s.ChordsOnOtherHand ? Lang.T("另一只手") : Lang.T("同惯用手"), chord, Teal, true),
        };
    }

    /// <summary>强弱拍（2026-12-13 起单独一张卡片）：只有 4K 用，固定用 6K、8K 时只写一句说明。</summary>
    private void AccentCard(Settings s)
    {
        _ui.BeginCard("style", "drum", Lang.T("强弱拍"));
        if (!s.AutoKeyCount && s.KeyCount != Lanes.Count)
        {
            _ui.Hint(Lang.T("强弱拍仅适用于 4K。切回 4K 后将恢复上次选择。"), 10);
        }
        else
        {
            s.Accent = (AccentStrength)_ui.Choice("rstyle", "hand", Lang.T("强弱拍"), Lang.T("仅调整 4K 自动排键"),
                (int)s.Accent, Lang.T("关闭"), Lang.T("中"), Lang.T("高力度"));
            var hint = s.Accent switch
            {
                AccentStrength.Regular => Lang.T("按重复的长短间隔和轨形分手，优先保持主手节奏。"),
                AccentStrength.High => Lang.T("在中档基础上，等距直角段可重新分手。前后拍点对齐时，交替会延续到中间的直线。"),
                _ => Lang.T("只按时间分组，慢速单点，快速交替，极快时可同手轮指。"),
            };
            _ui.Hint(hint, 10);
        }

        _ui.EndCard();
    }

    private void AdvancedRows(Settings s, bool showJack)
    {
        if (showJack)
        {
            s.JackWindowMs = _ui.SliderInt("jack", "repeat", Lang.T("同键最短间隔"),
                Lang.T("强弱拍和多键轮指会避免新增短于此间隔的同键连按。"), s.JackWindowMs, 50, 300, 5, v => Ms(v));
        }
        s.ChordAngleDeg = _ui.SliderInt("angle", "angle", Lang.T("合成多押的转角"),
            Lang.T("相邻两块单砖在此角度内且相隔不超过 {0} 毫秒时合为双押，谱面加速时最多 {1} 毫秒。连续三块及以上按连打处理。", CloseChordGapMs, MaxChordGapMs),
            s.ChordAngleDeg, 0, 60, 1, v => v.ToString(CultureInfo.InvariantCulture) + "°");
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

        if (Application.platform == RuntimePlatform.WindowsPlayer && EditorLauncher.HasWorkbench)
        {
            var workbench = _ui.Take(40);
            if (_ui.Button("workbench", new Rect(textX, workbench.y, textW, 36), Lang.T("整谱审核工作台"), "edit"))
            {
                overlay.OpenWorkbench();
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
