using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using RhythmHint.Core;
using UnityEngine;
using static RhythmHint.WindowSkin;

namespace RhythmHint;

/// <summary>
/// 编辑页（示意页 v2 第 2 页）：顶栏（返回、曲名、键数、未保存、撤销重做、待检查、从此处试玩、保存、手序信息），
/// 左边音符区为主角（EditorLayer.Field.cs），右边只放选中的音符和对照，底部浮动的播放胶囊（EditorLayer.Transport.cs）。
/// </summary>
internal sealed partial class EditorLayer
{
    private const float Margin = 36;
    private const float InspectorWidth = 396;
    private const float HeaderTop = 22;
    private const float HeaderHeight = 52;

    private bool _drawer;      // 手序信息抽屉开着
    private bool _refMenu;     // 「套用对照」的菜单开着
    private bool _autoAdvance = true; // 单选改键后自动选下一个（网页版的偏好，默认开）
    private double _viewTarget = double.NaN; // 判定线要平滑滚到的时间（键盘换选中、点概览条）

    private static readonly Color CardFill = new(1, 1, 1, 0.035f);
    private static readonly Color CardEdge = new(1, 1, 1, 0.055f);

    private void EditPage(EditSession s, Rect whole)
    {
        var hue = s.Tab.Doc.Keys switch { 6 => Blue, 8 => Purple, _ => Accent };
        Wash(whole, EaseColor("ed:hue", hue), EaseColor("ed:hue2", Purple), 0);

        // 右上角淡淡铺一层这一关的模糊试听图，和曲库连起来（编辑页内容多，压得很淡）
        var lib = _library.Find(s.LevelPath);
        if (lib?.Blur is { } blur)
        {
            var a = Alpha;
            Alpha = a * 0.2f * Build(_pageAt, 0, 0.9f);
            GUI.DrawTexture(new Rect(whole.width * 0.3f, -whole.height * 0.35f, whole.width * 0.85f, whole.height), blur, ScaleMode.ScaleAndCrop, true, 0, Fade(Color.white), 0, 0);
            Alpha = a;
            FadeUp(new Rect(0, whole.height * 0.25f, whole.width, whole.height * 0.75f), Base);
        }

        SmoothView(s);

        var header = new Rect(Margin, HeaderTop, whole.width - (Margin * 2), HeaderHeight);
        var body = new Rect(Margin, header.yMax + 24, whole.width - (Margin * 2), whole.height - header.yMax - 24 - 132);
        var field = new Rect(body.x, body.y, body.width - InspectorWidth - 28, body.height);
        var inspector = new Rect(field.xMax + 28, body.y, InspectorWidth, body.height);
        var saved = _ui.Interactive;
        _ui.Interactive = saved && !_drawer && !_refMenu;
        // 分批搭起来：音符区从判定线往上展开，右栏卡片一张张从右边滑进来，播放胶囊从中间往两边展开，顶栏淡入
        Field(s, field, Build(_pageAt, 0.08f, 0.7f));
        Inspector(s, inspector);
        Transport(s, new Rect(Margin, whole.height - 124, whole.width - (Margin * 2), 108), Build(_pageAt, 0.3f, 0.6f));
        _ui.Interactive = saved && !_drawer;
        var ph = Build(_pageAt, 0, 0.5f);
        Shifted(0, 0, ph, () => Header(s, header));
        if (_refMenu)
        {
            RefMenu(s);
        }

        _ui.Interactive = saved;
        Drawer(s, whole);
    }

    /// <summary>键盘换选中、点概览条时判定线平滑滚过去（播放中跟着音乐，不滚）。</summary>
    private void SmoothView(EditSession s)
    {
        if (double.IsNaN(_viewTarget) || _player.Playing || !Repaint)
        {
            return;
        }

        var k = Motion.Reduced ? 1 : 1 - Math.Exp(-Time.unscaledDeltaTime * 14);
        s.ViewTime += (_viewTarget - s.ViewTime) * k;
        if (Math.Abs(_viewTarget - s.ViewTime) < 0.0005)
        {
            s.ViewTime = _viewTarget;
            _viewTarget = double.NaN;
        }
    }

    private static Color EaseColor(string id, Color target) =>
        new(Motion.Ease(id + "r", target.r, 0.5f), Motion.Ease(id + "g", target.g, 0.5f), Motion.Ease(id + "b", target.b, 0.5f), 1);

    // ---------- 顶栏 ----------

    private void Header(EditSession s, Rect r)
    {
        var tab = s.Tab;
        var doc = tab.Doc;
        var back = new Rect(r.x, r.y + 6, 40, 40);
        var hover = _ui.Hover("back", back);
        Fill(back, With(Color.white, 0.05f + (0.06f * hover)), 20);
        Icon(back.center, 18, "prev", Mix(Text2, Text, hover));
        if (_ui.Click(back))
        {
            ShowLibrary(fromEdit: true);
            return;
        }

        // 小封面：曲库的大封面飞到这里（飞的时候先不画）
        if (!(Flight >= 0 && _flightToEdit))
        {
            var lib = _library.Find(s.LevelPath);
            CoverArt(EditThumb, lib?.Cover, lib?.Hue ?? LevelLibrary.NameHue(doc.Song + doc.Artist), null, 10);
        }

        var titleX = EditThumb.xMax + 14;
        var title = doc.Song.Length > 0 ? doc.Song : Lang.T("未命名");
        var titleW = Mathf.Min(Measure(title, 25, Face.Display).x, 420);
        Wipe(new Rect(titleX, r.y + 2, titleW + 4, 32), Ellipsize(title, 25, titleW, Face.Display), 25, Text, Face.Display, Build(_pageAt, 0.12f, 0.6f));
        var sub = doc.Author.Length > 0 ? Lang.T("{0}　{1} 的手序", doc.Artist, doc.Author) : doc.Artist;
        Label(new Rect(titleX, r.y + 32, 460, 20), Ellipsize(sub, 13, 460), 13, Text3);

        // 键数
        var keyLabels = new[] { "4K", "6K", "8K" };
        var segX = titleX + Mathf.Max(titleW, Mathf.Min(Measure(sub, 13).x, 460)) + 28;
        var seg = new Rect(segX, r.y + 8, Ui.SegmentedWidth(keyLabels), 36);
        var current = Array.IndexOf(KeyLayout.Modes, doc.Keys);
        var picked = _ui.Segmented("keys", seg, keyLabels, current);
        if (picked != current && picked >= 0)
        {
            SwitchKeys(s, KeyLayout.Modes[picked]);
            return;
        }

        // 右边从右往左排：手序信息、保存、从此处试玩、待检查、重做、撤销、未保存
        var x = r.xMax;
        var info = new Rect(x - 40, r.y + 6, 40, 40);
        if (_ui.Button("info", info, string.Empty, "sliders", ButtonKind.Ghost))
        {
            _drawer = !_drawer;
        }

        x = info.x - 12;
        var saveLabel = Lang.T("保存");
        var saveW = Ui.ButtonWidth(saveLabel, "save", true) + 46;
        var saveRect = new Rect(x - saveW, r.y + 4, saveW, 44);
        if (_ui.Button("save", saveRect, saveLabel, "save", ButtonKind.Primary, true))
        {
            Save(s);
        }

        KeyHint(new Rect(saveRect.xMax - 50, saveRect.y + 12, 40, 20), "Ctrl S", Ink);
        x = saveRect.x - 12;

        var trialLabel = Lang.T("从此处试玩");
        var trialW = Ui.ButtonWidth(trialLabel, "flag") + 30;
        var trialRect = new Rect(x - trialW, r.y + 6, trialW, 40);
        if (_ui.Button("trial", trialRect, trialLabel, "flag"))
        {
            StartTrial(s);
        }

        KeyHint(new Rect(trialRect.xMax - 28, trialRect.y + 10, 20, 20), "T", Text3);
        x = trialRect.x - 12;

        var reviews = doc.ReviewList();
        if (reviews.Count > 0)
        {
            var label = Lang.T("待检查 {0}", reviews.Count);
            var w = Measure(label, 14, Face.Body, true).x + 58;
            var rr = new Rect(x - w, r.y + 6, w, 40);
            var h = _ui.Hover("review", rr);
            Fill(rr, With(Warn, 0.13f + (0.06f * h)), 12);
            Stroke(rr, With(Warn, 0.35f), 1, 12);
            Label(new Rect(rr.x + 14, rr.y, w, rr.height), label, 14, Warn, bold: true);
            KeyHint(new Rect(rr.xMax - 30, rr.y + 10, 20, 20), "N", Warn);
            if (_ui.Click(rr))
            {
                NextReview(s);
            }

            x = rr.x - 14;
        }

        var redo = new Rect(x - 38, r.y + 7, 38, 38);
        if (IconButton("redo", redo, "roll", tab.History.CanRedo))
        {
            Redo(s);
        }

        var undo = new Rect(redo.x - 42, r.y + 7, 38, 38);
        if (IconButton("undo", undo, "reset", tab.History.CanUndo))
        {
            Undo(s);
        }

        x = undo.x - 18;
        var changed = doc.Stats().Changed;
        var dirty = tab.History.Dirty || doc.MetaDirty;
        var status = dirty ? Lang.T("{0} 处修改未保存", changed) : changed > 0 ? Lang.T("已保存") : Lang.T("与原手序一致");
        var sw = Measure(status, 13).x;
        Circle(new Vector2(x - sw - 12, r.center.y), 4, dirty ? Warn : Ok);
        Label(new Rect(x - sw, r.y, sw + 4, r.height), status, 13, Text3);
    }

    /// <summary>键名小块（按钮里提示快捷键）。</summary>
    private static void KeyHint(Rect r, string key, Color color)
    {
        var w = Measure(key, 12, Face.Mono, true).x + 10;
        var box = new Rect(r.xMax - w, r.y, w, r.height);
        Fill(box, With(color, 0.12f), 5);
        Label(box, key, 12, With(color, 0.85f), Face.Mono, true, TextAnchor.MiddleCenter);
    }

    private bool IconButton(string id, Rect r, string icon, bool enabled)
    {
        var clicked = _ui.Click(r);
        var hover = enabled ? _ui.Hover(id, r) : 0;
        Fill(r, With(Color.white, 0.04f + (0.07f * hover)), 10);
        Icon(r.center, 18, icon, enabled ? Mix(Text2, Text, hover) : With(Text3, 0.45f));
        return clicked && enabled;
    }

    // ---------- 右栏：选中的音符、对照 ----------

    private void Inspector(EditSession s, Rect r)
    {
        var tab = s.Tab;
        var y = r.y;
        var card = new Rect(r.x, y, r.width, 318);
        var p1 = Build(_pageAt, 0.16f, 0.6f);
        Shifted(48 * (1 - p1), 0, p1, () =>
        {
            Card(card);
            SelectionCard(s, tab, new Rect(card.x + 24, card.y + 20, card.width - 48, card.height - 36));
        });
        y = card.yMax + 16;

        var refs = s.Doc.References.Keys.ToList();
        var refH = 58 + (Mathf.Max(1, refs.Count) * 48);
        var refCard = new Rect(r.x, y, r.width, Mathf.Min(refH, r.yMax - y - 120));
        if (refCard.height > 80)
        {
            var p2 = Build(_pageAt, 0.23f, 0.6f);
            Shifted(48 * (1 - p2), 0, p2, () =>
            {
                Card(refCard);
                RefCard(s, tab, refs, new Rect(refCard.x + 24, refCard.y + 18, refCard.width - 48, refCard.height - 30));
            });
            y = refCard.yMax + 16;
        }

        if (r.yMax - y > 90)
        {
            var p3 = Build(_pageAt, 0.3f, 0.6f);
            var top = y;
            Shifted(48 * (1 - p3), 0, p3, () => Shortcuts(s, new Rect(r.x + 8, top + 4, r.width - 16, r.yMax - top - 4)));
        }
    }

    private static void Card(Rect r)
    {
        Fill(r, CardFill, Ui.CardRadius);
        Stroke(r, CardEdge, 1, Ui.CardRadius);
    }

    private void SelectionCard(EditSession s, EditTab tab, Rect r)
    {
        var doc = tab.Doc;
        Label(new Rect(r.x, r.y, r.width, 20), tab.Selected.Count > 1 ? Lang.T("选中的音符（{0} 个）", tab.Selected.Count) : Lang.T("选中的音符"), 13, Text3);
        if (tab.Selected.Count == 0)
        {
            Label(new Rect(r.x, r.y + 40, r.width, 60), Lang.T("点击音符即可选中，也可按 ↑ ↓ 逐个选择；在空白处拖动可框选一段。"), 14, Text2, wrap: true, anchor: TextAnchor.UpperLeft);
            return;
        }

        var notes = tab.SelectedNotes();
        var first = notes[0];
        var single = tab.Single;
        var beats = s.Snapshot.Beats;
        if (single != null)
        {
            Label(new Rect(r.x - 2, r.y + 22, r.width, 50), EditTimeline.Clock(single.HintTime), 40, Text, Face.Display);
            var (measure, beat) = EditTimeline.Position(beats, single.HintTime);
            var where = measure > 0 ? Lang.T("第 {0} 块　第 {1} 小节第 {2} 拍", single.Tile, measure, beat) : Lang.T("第 {0} 块", single.Tile);
            Label(new Rect(r.x, r.y + 74, r.width, 20), where, 13, Text2);
            var prev = single.Id > 0 ? doc.Notes[single.Id - 1] : null;
            var next = single.Id + 1 < doc.Notes.Count ? doc.Notes[single.Id + 1] : null;
            var cw = r.width / 3;
            Stat(new Rect(r.x, r.y + 106, cw, 44), Lang.T("与前一个"), prev != null ? Gap(single.HintTime - prev.HintTime, beats, single.HintTime) : "—");
            Stat(new Rect(r.x + cw, r.y + 106, cw, 44), Lang.T("与后一个"), next != null ? Gap(next.HintTime - single.HintTime, beats, single.HintTime) : "—");
            Stat(new Rect(r.x + (cw * 2), r.y + 106, cw, 44), Lang.T("来源"), Source(single));
        }
        else
        {
            var last = notes[notes.Count - 1];
            Label(new Rect(r.x - 2, r.y + 22, r.width, 50), EditTimeline.Clock(first.HintTime), 25, Text, Face.Display);
            Label(new Rect(r.x, r.y + 56, r.width, 24), Lang.T("至 {0}", EditTimeline.Clock(last.HintTime)), 14, Text2);
            var chords = notes.Count(n => n.IsChord);
            Label(new Rect(r.x, r.y + 86, r.width, 40), Lang.T("单押 {0} 个，多押 {1} 个。按轨道键时仅修改单押。", notes.Count - chords, chords), 13, Text3, wrap: true,
                anchor: TextAnchor.UpperLeft);
        }

        // 键帽：单选时亮出这个音符按的键（多押点选新的键），多选时按下去改所有单押
        var keys = doc.Keys;
        var gap = 8f;
        var capW = Mathf.Min(72, (r.width - (gap * (keys - 1))) / keys);
        var capH = keys > 6 ? 54 : 64;
        var capX = r.x + ((r.width - ((capW * keys) + (gap * (keys - 1)))) / 2);
        var capY = r.y + 164;
        var savedHue = _ui.Hue;
        _ui.Hue = single != null ? NoteColor(single) : Accent;
        for (var lane = 0; lane < keys; lane++)
        {
            var on = tab.Pick.Count > 0 ? tab.Pick.Contains(lane) : single != null && single.Lanes.Any(l => l.Lane == lane);
            var state = on ? KeyState.Selected : tab.Pick.Count == 0 && single == null && notes.Any(n => n.Lanes.Any(l => l.Lane == lane)) ? KeyState.InUse : KeyState.Normal;
            var label = lane < doc.KeyLabels.Count ? KeyBindings.Display(doc.KeyLabels[lane]) : (lane + 1).ToString();
            if (_ui.Keycap("cap" + lane, new Rect(capX + (lane * (capW + gap)), capY, capW, capH), label, state, keys > 6 ? 14 : 18))
            {
                CapClicked(s, lane);
            }
        }

        _ui.Hue = savedHue;
        if (single != null && single.IsChord)
        {
            var hint = tab.Pick.Count > 0 ? Lang.T("已选择 {0} / {1} 个键", tab.Pick.Count, single.Lanes.Count) : Lang.T("多押：依次选择 {0} 个键，即可更改为所选的键。", single.Lanes.Count);
            Label(new Rect(r.x, capY + capH + 6, r.width, 18), hint, 12, Text3, anchor: TextAnchor.MiddleCenter);
        }

        // 操作：镜像、还原、确认（待检查的）、下一处待检查
        var by = r.yMax - 32;
        var bx = r.x;
        bx += ActionButton("mirror", bx, by, Lang.T("镜像"), "swap", "M", () => Mirror(s)) + 6;
        bx += ActionButton("revert", bx, by, Lang.T("还原"), "reset", "⌫", () => Revert(s)) + 6;
        if (notes.Any(n => n.NeedsReview))
        {
            ActionButton("confirm", bx, by, Lang.T("确认"), "check", "Enter", () => ConfirmSelection(s, advance: true));
        }
    }

    /// <summary>检查器底部的小按钮（图标、字、快捷键），返回宽度。</summary>
    private float ActionButton(string id, float x, float y, string label, string icon, string key, Action run)
    {
        var kw = Measure(key, 12, Face.Mono, true).x + 10;
        var w = Measure(label, 13).x + 26 + 10 + kw + 14;
        var r = new Rect(x, y, w, 32);
        var hover = _ui.Hover("act" + id, r);
        Fill(r, With(Color.white, 0.04f + (0.06f * hover)), 9);
        Icon(new Vector2(r.x + 16, r.center.y), 15, icon, Mix(Text2, Text, hover));
        Label(new Rect(r.x + 30, r.y, w, r.height), label, 13, Mix(Text2, Text, hover));
        var kr = new Rect(r.xMax - kw - 8, r.y + 7, kw, 18);
        Fill(kr, With(Color.white, 0.07f), 5);
        Label(kr, key, 12, Text3, Face.Mono, true, TextAnchor.MiddleCenter);
        if (_ui.Click(r))
        {
            run();
        }

        return w;
    }

    private static void Stat(Rect r, string label, string value)
    {
        Label(new Rect(r.x, r.y, r.width, 18), label, 12, Text3);
        Label(new Rect(r.x, r.y + 20, r.width, 24), value, 15, Text, Face.Mono, true);
    }

    private static string Gap(double gap, IReadOnlyList<BeatLine> beats, double at)
    {
        var ms = Mathf.RoundToInt((float)(gap * 1000));
        var fraction = EditTimeline.Fraction(gap, EditTimeline.BeatLength(beats, at));
        return fraction.Length > 0 ? ms + " ms " + fraction : ms + " ms";
    }

    private static string Source(EditNote n) =>
        n.Changed ? Lang.T("已修改") : n.NeedsReview ? Lang.T("待检查") : n.Filled ? Lang.T("自动补齐") : Lang.T("原有");

    /// <summary>音符颜色同提示面板：单押橙、双押蓝、三押及以上紫。</summary>
    private static Color NoteColor(EditNote n) => n.Lanes.Count > 2 ? Purple : n.Lanes.Count > 1 ? Blue : Accent;

    private void RefCard(EditSession s, EditTab tab, List<string> refs, Rect r)
    {
        Label(new Rect(r.x, r.y, r.width, 20), Lang.T("对照"), 13, Text3);
        if (refs.Count == 0)
        {
            Label(new Rect(r.x, r.y + 30, r.width, 40), Lang.T("本关没有可对照的排法或手序。"), 13, Text3, wrap: true, anchor: TextAnchor.UpperLeft);
            return;
        }

        var y = r.y + 32;
        foreach (var key in refs)
        {
            if (y + 40 > r.yMax + 4)
            {
                break;
            }

            var row = new Rect(r.x, y, r.width, 40);
            var shown = !s.HiddenRefs.Contains(key);
            var eye = new Rect(row.x, row.y + 9, 22, 22);
            if (_ui.Click(eye))
            {
                if (!s.HiddenRefs.Remove(key))
                {
                    s.HiddenRefs.Add(key);
                }
            }

            Fill(eye, shown ? With(Accent, 0.85f) : With(Color.white, 0.08f), 6);
            if (shown)
            {
                Icon(eye.center, 14, "check", Ink);
            }

            var name = EditSession.RefName(key);
            var diff = tab.RefDiff(key);
            Label(new Rect(row.x + 34, row.y, row.width - 190, 22), Ellipsize(name, 14, row.width - 190), 14, shown ? Text : Text3);
            Label(new Rect(row.x + 34, row.y + 20, row.width - 190, 18), diff > 0 ? Lang.T("{0} 处不同", diff) : Lang.T("与当前一致"), 12, Text3);
            var apply = Lang.T("套用到选中");
            var aw = Ui.ButtonWidth(apply, null);
            if (tab.Selected.Count > 0 && _ui.Button("ref" + key, new Rect(row.xMax - aw - 58, row.y + 4, aw, 32), apply, null, ButtonKind.Ghost))
            {
                ApplyReference(s, key, whole: false);
            }

            if (_ui.Button("refall" + key, new Rect(row.xMax - 52, row.y + 4, 52, 32), Lang.T("整首"), null, ButtonKind.Ghost))
            {
                ApplyReference(s, key, whole: true);
            }

            y += 48;
        }
    }

    private void RefMenu(EditSession s)
    {
        // 预留：对照多时的下拉菜单（现在对照卡片里已经列全，菜单只在点空白处时关掉）
        if (Event.current.type == EventType.MouseDown)
        {
            _refMenu = false;
        }
    }

    private static void Shortcuts(EditSession s, Rect r)
    {
        var labels = string.Join(" ", s.Doc.KeyLabels.Select(KeyBindings.Display));
        var lines = new (string Key, string What)[]
        {
            (labels, Lang.T("更改到此轨道")),
            ("↑ ↓", Lang.T("上一个、下一个音符")),
            ("Shift ← →", Lang.T("左右移动")),
            ("M", Lang.T("镜像")),
            ("Ctrl Z / Y", Lang.T("撤销、重做")),
            (Lang.T("空格"), Lang.T("播放、暂停")),
            ("N", Lang.T("下一处待检查")),
        };
        var y = r.y;
        foreach (var (key, what) in lines)
        {
            if (y + 22 > r.yMax)
            {
                break;
            }

            Label(new Rect(r.x, y, 130, 22), Ellipsize(key, 12, 126, Face.Mono), 12, Text3, Face.Mono);
            Label(new Rect(r.x + 136, y, r.width - 136, 22), what, 12, Text3);
            y += 24;
        }
    }

    // ---------- 操作 ----------

    /// <summary>落下一次编辑；不合法时说明原因，没变化时不进撤销记录。</summary>
    private bool Apply(EditSession s, EditChange? change, string failure)
    {
        if (change == null)
        {
            Toast(failure, false);
            return false;
        }

        RememberLanes(s.Doc, change); // 换了键的音符从原来的轨道滑过去
        if (!s.History.Apply(change))
        {
            return false;
        }

        s.Tab.Pick.Clear();
        s.Touched(s.Tab);
        return true;
    }

    /// <summary>按了第 lane 条轨道的键（或点了检查器的键帽，选了不止一个时）：选中的单押改到这条轨道，本来就在这条的算看过；单选时跳到下一个。</summary>
    private void LaneKey(EditSession s, int lane)
    {
        var tab = s.Tab;
        if (tab.Selected.Count == 0)
        {
            Toast(Lang.T("请先选中音符。"), false);
            return;
        }

        var notes = tab.SelectedNotes();
        if (notes.All(n => n.IsChord))
        {
            Toast(Lang.T("所选音符均为多押：请在右侧依次选择要按的键，或将键拖到其他轨道。"), false);
            return;
        }

        var change = EditOps.PressLane(s.Doc, notes, lane, out var kept);
        if (kept.Count > 0 && s.Doc.Confirm(kept) > 0)
        {
            s.Touched(tab);
        }

        Apply(s, change, Lang.T("无法更改到此轨道。"));
        if (_autoAdvance && tab.Selected.Count == 1)
        {
            Step(s, 1, extend: false);
        }
    }

    private void CapClicked(EditSession s, int lane)
    {
        var tab = s.Tab;
        var single = tab.Single;
        if (single == null || !single.IsChord)
        {
            if (single != null && single.Lanes[0].Lane == lane)
            {
                if (s.Doc.Confirm(new[] { single }) > 0)
                {
                    s.Touched(tab);
                }

                return;
            }

            LaneKey(s, lane);
            return;
        }

        if (!tab.Pick.Remove(lane))
        {
            tab.Pick.Add(lane);
        }

        if (tab.Pick.Count == single.Lanes.Count)
        {
            var targets = tab.Pick.ToArray();
            tab.Pick.Clear();
            if (Apply(s, EditOps.Set(s.Doc, single, targets), Lang.T("无法更改为所选的键。")))
            {
                return;
            }

            // 点的正好是原来那几个键：当作看过
            if (s.Doc.Confirm(new[] { single }) > 0)
            {
                s.Touched(tab);
            }
        }
    }

    private void Mirror(EditSession s)
    {
        if (s.Tab.Selected.Count == 0)
        {
            Toast(Lang.T("请先选中音符。"), false);
            return;
        }

        Apply(s, EditOps.Mirror(s.Doc, s.Tab.SelectedNotes()), Lang.T("无法镜像选中的音符。"));
    }

    private void ShiftLanes(EditSession s, int delta)
    {
        if (s.Tab.Selected.Count == 0)
        {
            return;
        }

        Apply(s, EditOps.Shift(s.Doc, s.Tab.SelectedNotes(), delta), delta < 0 ? Lang.T("已位于最左侧的轨道。") : Lang.T("已位于最右侧的轨道。"));
    }

    private void Revert(EditSession s)
    {
        if (s.Tab.Selected.Count == 0)
        {
            return;
        }

        Apply(s, EditOps.Revert(s.Tab.SelectedNotes()), Lang.T("无法还原。"));
    }

    /// <summary>选中的待检查音符记成看过（Enter），然后跳到下一处待检查。</summary>
    private void ConfirmSelection(EditSession s, bool advance)
    {
        if (s.Doc.Confirm(s.Tab.SelectedNotes()) > 0)
        {
            s.Touched(s.Tab);
        }

        if (advance)
        {
            NextReview(s);
        }
    }

    private void NextReview(EditSession s)
    {
        var list = s.Doc.ReviewList();
        var from = s.Tab.Selected.Count > 0 ? s.Tab.Selected.Max : -1;
        var next = EditDocument.NextReview(list, from);
        if (next < 0)
        {
            Toast(Lang.T("已没有待检查的音符。"), true);
            return;
        }

        // 连着的一段一起选上
        var tab = s.Tab;
        tab.Select(next);
        for (var i = next + 1; i < s.Doc.Notes.Count && s.Doc.Notes[i].NeedsReview; i++)
        {
            tab.Selected.Add(i);
        }

        Reveal(s, s.Doc.Notes[next].HintTime);
    }

    private void Undo(EditSession s)
    {
        RememberStep(s, s.History.NextUndo);
        var ids = s.History.Undo();
        AfterHistory(s, ids);
    }

    private void Redo(EditSession s)
    {
        RememberStep(s, s.History.NextRedo);
        var ids = s.History.Redo();
        AfterHistory(s, ids);
    }

    /// <summary>撤销、重做前记下要变的音符现在的键（之后从这里滑过去）。</summary>
    private void RememberStep(EditSession s, EditStep? step)
    {
        if (step == null)
        {
            return;
        }

        foreach (var c in step.Changes)
        {
            _laneMoves[c.Note] = (s.Doc.Notes[c.Note].Lanes, Now);
        }
    }

    private void AfterHistory(EditSession s, IReadOnlyList<int>? ids)
    {
        if (ids == null || ids.Count == 0)
        {
            return;
        }

        var tab = s.Tab;
        tab.ClearSelection();
        foreach (var id in ids)
        {
            tab.Selected.Add(id);
        }

        tab.Anchor = ids.Min();
        s.Touched(tab);
        Reveal(s, s.Doc.Notes[ids.Min()].HintTime);
    }

    private void ApplyReference(EditSession s, string key, bool whole)
    {
        var name = EditSession.RefName(key);
        if (!whole)
        {
            var change = EditOps.Reference(s.Doc, s.Tab.SelectedNotes(), key);
            if (change != null && change.Count == 0)
            {
                Toast(Lang.T("所选音符与「{0}」相同，或分组不同，无法套用。", name), false);
                return;
            }

            Apply(s, change, Lang.T("无法套用「{0}」。", name));
            return;
        }

        _modal = new Modal(Lang.T("套用到整首"), Lang.T("将「{0}」套用到整首：分组相同的音符将全部更改为其键位。此操作可撤销。", name),
            (Lang.T("套用"), ButtonKind.Primary, () =>
            {
                _modal = null;
                var change = EditOps.Reference(s.Doc, s.Doc.Notes, key);
                if (Apply(s, change, Lang.T("无法套用「{0}」。", name)))
                {
                    Toast(Lang.T("已套用「{0}」，共更改 {1} 个音符。", name, change!.Count), true);
                }
                else if (change != null)
                {
                    Toast(Lang.T("当前手序已与「{0}」一致。", name), true);
                }
            }
        ),
            (Lang.T("取消"), ButtonKind.Normal, () => _modal = null));
    }

    private void SwitchKeys(EditSession s, int keys)
    {
        var at = s.Tab.Selected.Count > 0 ? s.Doc.Notes[s.Tab.Selected.Min].HintTime : s.ViewTime;
        try
        {
            AfterSwitch(s.Switch(keys));
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            Main.Mod.Logger.LogException(ex);
            Toast(Lang.T("无法切换到 {0} 键：{1}", keys, ex.Message), false);
            return;
        }

        if (s.Tab.Selected.Count == 0)
        {
            var near = s.FirstAtOrAfter(at - 0.001);
            if (near < s.Doc.Notes.Count)
            {
                s.Tab.Select(near);
            }
        }
    }

    private void Save(EditSession s)
    {
        var tab = s.Tab;
        try
        {
            var name = EditSaver.Save(tab.Doc, tab.History, FingeringSource.Folder, DateTimeOffset.Now);
            tab.Restored = null;
            s.Touched(tab);
            s.WriteDrafts(force: true);
            Toast(Lang.T("已保存为 {0}", name), true);
            Main.Mod.Logger.Log($"手序编辑器：已保存 {name}（{tab.Doc.Keys} 键，{tab.Doc.Stats().Changed} 处修改）");
            UseSaved(s, name);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Toast(Lang.T("保存失败：{0}", ex.Message), false);
            Main.Mod.Logger.Warning($"手序编辑器：保存失败：{ex.Message}");
        }
    }

    /// <summary>玩家在 F8 里给这一关选过别的文件时，改成刚存的这份（否则存了也用不上）。没选过时游戏照常自动认出新文件。</summary>
    private static void UseSaved(EditSession s, string name)
    {
        var settings = Main.Settings;
        var chosen = FingeringSource.ChosenFor(settings, s.Chart);
        if (chosen == null || string.Equals(chosen, name, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        FingeringSource.Remember(settings, s.Chart, name);
        settings.Save(Main.Mod);
    }

    /// <summary>选中前一个、后一个音符（↑ 是往后，时间往上走）；extend 时连选。</summary>
    private void Step(EditSession s, int delta, bool extend)
    {
        var tab = s.Tab;
        var count = s.Doc.Notes.Count;
        if (count == 0)
        {
            return;
        }

        int target;
        if (tab.Selected.Count == 0)
        {
            target = Mathf.Clamp(s.FirstAtOrAfter(s.ViewTime - 0.001), 0, count - 1);
        }
        else if (extend && tab.Anchor >= 0)
        {
            // 连选：动的是离起点远的那一头
            var end = tab.Selected.Max == tab.Anchor ? tab.Selected.Min : tab.Selected.Max;
            target = Mathf.Clamp(end + delta, 0, count - 1);
        }
        else
        {
            target = Mathf.Clamp((delta > 0 ? tab.Selected.Max : tab.Selected.Min) + delta, 0, count - 1);
        }

        tab.Select(target, extend);
        Reveal(s, s.Doc.Notes[target].HintTime);
    }

    /// <summary>让这个时间出现在音符区里（已经看得见就不动），平滑滚过去。</summary>
    private void Reveal(EditSession s, double time)
    {
        var (below, above) = _fieldSpan;
        var view = double.IsNaN(_viewTarget) ? s.ViewTime : _viewTarget;
        if (time >= view - (below * 0.4) && time <= view + (above * 0.75))
        {
            return;
        }

        _viewTarget = Math.Max(0, time - (above * 0.25));
        if (_player.Playing)
        {
            _player.Seek(_viewTarget);
        }
    }

    // ---------- 快捷键 ----------

    private void EditKeys(EditSession s)
    {
        var doc = s.Doc;
        if (Ctrl)
        {
            if (Pressed(KeyCode.Z))
            {
                if (Shift)
                {
                    Redo(s);
                }
                else
                {
                    Undo(s);
                }
            }
            else if (Pressed(KeyCode.Y))
            {
                Redo(s);
            }
            else if (Pressed(KeyCode.S))
            {
                Save(s);
            }
            else if (Pressed(KeyCode.A))
            {
                s.Tab.ClearSelection();
                for (var i = 0; i < doc.Notes.Count; i++)
                {
                    s.Tab.Selected.Add(i);
                }

                s.Tab.Anchor = 0;
            }

            return;
        }

        // 轨道键最先认（玩家可能把 M、N、T、空格设成了轨道键）
        for (var lane = 0; lane < doc.Keys && lane < doc.KeyLabels.Count; lane++)
        {
            var key = KeyCodes.Parse(doc.KeyLabels[lane]);
            if ((key != KeyCode.None && Pressed(key)) || (lane < 9 && Pressed(KeyCode.Alpha1 + lane) && !LaneLabelUses(doc, KeyCode.Alpha1 + lane)))
            {
                LaneKey(s, lane);
                return;
            }
        }

        if (Pressed(KeyCode.Space))
        {
            TogglePlay(s);
        }
        else if (Pressed(KeyCode.UpArrow))
        {
            Step(s, 1, Shift);
        }
        else if (Pressed(KeyCode.DownArrow))
        {
            Step(s, -1, Shift);
        }
        else if (Pressed(KeyCode.LeftArrow) && Shift)
        {
            ShiftLanes(s, -1);
        }
        else if (Pressed(KeyCode.RightArrow) && Shift)
        {
            ShiftLanes(s, 1);
        }
        else if (Pressed(KeyCode.M))
        {
            Mirror(s);
        }
        else if (Pressed(KeyCode.N))
        {
            NextReview(s);
        }
        else if (Pressed(KeyCode.Return) || Pressed(KeyCode.KeypadEnter))
        {
            ConfirmSelection(s, advance: true);
        }
        else if (Pressed(KeyCode.Backspace) || Pressed(KeyCode.Delete))
        {
            Revert(s);
        }
        else if (Pressed(KeyCode.T))
        {
            StartTrial(s);
        }
        else if (Pressed(KeyCode.PageUp) || Pressed(KeyCode.PageDown))
        {
            var span = _fieldSpan.Above * 0.8;
            SeekView(s, s.ViewTime + (Pressed(KeyCode.PageUp) ? span : -span));
        }
        else if (Pressed(KeyCode.Home))
        {
            SeekView(s, FirstTime(s) - 1);
        }
        else if (Pressed(KeyCode.End))
        {
            SeekView(s, s.End);
        }
    }

    private static bool LaneLabelUses(EditDocument doc, KeyCode key) => doc.KeyLabels.Any(l => KeyCodes.Parse(l) == key);

    /// <summary>判定线跳到 time（播放中音乐跟着跳）。</summary>
    private void SeekView(EditSession s, double time)
    {
        time = Math.Max(Math.Min(0, FirstTime(s) - 2), Math.Min(time, s.End + 1));
        if (_player.Playing)
        {
            _player.Seek(time);
            s.ViewTime = time;
            _viewTarget = double.NaN;
        }
        else
        {
            _viewTarget = time;
        }
    }

    private void TogglePlay(EditSession s)
    {
        if (_player.Playing)
        {
            _player.Pause();
            s.ViewTime = _player.Position;
            return;
        }

        _viewTarget = double.NaN;
        _player.Play(s.ViewTime);
        if (!_player.HasMusic)
        {
            Toast(Lang.T("本关的音乐尚未载入，仅播放打拍声。"), false);
        }
    }
}
