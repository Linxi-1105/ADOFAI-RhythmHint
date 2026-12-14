using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using RhythmHint.Core;
using UnityEngine;
using static RhythmHint.WindowSkin;

namespace RhythmHint;

/// <summary>
/// 编辑页右栏（示意页 v2）：选中的音符（时间、位置、前后间隔、来源、键帽、操作）、轨道预览、对照、快捷键。
/// </summary>
internal sealed partial class EditorLayer
{
    // ---------- 右栏：选中的音符、对照 ----------

    private void Inspector(EditSession s, Rect r)
    {
        var tab = s.Tab;
        var card = new Rect(r.x, r.y, r.width, 318);
        var p1 = Build(_pageAt, 0.16f, 0.6f);
        Shifted(48 * (1 - p1), 0, p1, () =>
        {
            Card(card);
            SelectionCard(s, tab, new Rect(card.x + 24, card.y + 20, card.width - 48, card.height - 36));
        });
        var y = card.yMax + 16;

        // 轨道预览占剩下的大部分，对照按行数，快捷键放得下才放；各块依次从右边滑进来
        var refs = s.Doc.References.Keys.ToList();
        var (trackH, refH) = InspectorHeights(r.yMax - y, refs.Count);
        if (trackH > 0)
        {
            var track = new Rect(r.x, y, r.width, trackH);
            var p2 = Build(_pageAt, 0.22f, 0.6f);
            Shifted(48 * (1 - p2), 0, p2, () => TrackPreview(s, track));
            y = track.yMax + 16;
        }

        var refCard = new Rect(r.x, y, r.width, Mathf.Min(refH, r.yMax - y));
        if (refCard.height > 80)
        {
            var p3 = Build(_pageAt, 0.28f, 0.6f);
            Shifted(48 * (1 - p3), 0, p3, () =>
            {
                Card(refCard);
                RefCard(s, tab, refs, new Rect(refCard.x + 24, refCard.y + 18, refCard.width - 48, refCard.height - 30));
            });
            y = refCard.yMax + 16;
        }

        if (r.yMax - y > 90)
        {
            var p4 = Build(_pageAt, 0.34f, 0.6f);
            var top = y;
            Shifted(48 * (1 - p4), 0, p4, () => Shortcuts(s, new Rect(r.x + 8, top + 4, r.width - 16, r.yMax - top - 4)));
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

        // 换了选中的音符：上面的时间、位置、间隔从下面淡入上来（不一下跳变）
        var seen = single != null ? single.Id : -2 - notes.Count;
        if (seen != _selSeen)
        {
            _selSeen = seen;
            _selAt = Now;
        }

        var pc = Build(_selAt, 0, 0.28f);
        Shifted(0, 8 * (1 - pc), Mathf.Lerp(0.2f, 1, pc), () => SelectionInfo(s, tab, r, notes, single, beats));

        // 键帽：单选时亮出这个音符按的键（多押点选新的键），多选时按下去改所有单押
        KeyCaps(s, tab, r, notes, single);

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

    private int _selSeen = -1;
    private float _selAt = -10;

    private static void SelectionInfo(EditSession s, EditTab tab, Rect r, IReadOnlyList<EditNote> notes, EditNote? single, IReadOnlyList<BeatLine> beats)
    {
        var doc = tab.Doc;
        var first = notes[0];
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
    }

    private void KeyCaps(EditSession s, EditTab tab, Rect r, IReadOnlyList<EditNote> notes, EditNote? single)
    {
        var doc = tab.Doc;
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
    }

    /// <summary>检查器底部的小按钮（图标、字、快捷键），返回宽度。</summary>
    private float ActionButton(string id, float x, float y, string label, string icon, string key, Action run)
    {
        var kw = Measure(key, 12, Face.Mono, true).x + 10;
        var w = Measure(label, 13).x + 26 + 10 + kw + 14;
        var box = new Rect(x, y, w, 32);
        var clicked = _ui.Click(box, out var pressed);
        var hover = _ui.Hover("act" + id, box);
        var r = pressed ? new Rect(box.x, box.y + 1, box.width, box.height) : box;
        Fill(r, With(Color.white, 0.04f + (0.06f * hover) + (pressed ? 0.06f : 0)), 9);
        Icon(new Vector2(r.x + 16, r.center.y), 15, icon, Mix(Text2, Text, hover));
        Label(new Rect(r.x + 30, r.y, w, r.height), label, 13, Mix(Text2, Text, hover));
        var kr = new Rect(r.xMax - kw - 8, r.y + 7, kw, 18);
        Fill(kr, With(Color.white, 0.07f), 5);
        Label(kr, key, 12, Text3, Face.Mono, true, TextAnchor.MiddleCenter);
        if (clicked)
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
    private static Color NoteColor(EditNote n) => n.Lanes.Count > 2 ? Painter.Purple : n.Lanes.Count > 1 ? Painter.Blue : Painter.Orange;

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

            // 勾选框：勾上、取消时颜色和勾缓过去
            var on = Motion.Ease("ed:eye:" + key, shown ? 1 : 0, 0.15f);
            Fill(eye, Color.Lerp(With(Color.white, 0.08f), With(Accent, 0.85f), on), 6);
            if (on > 0.02f)
            {
                var a0 = Alpha;
                Alpha = a0 * on;
                Icon(eye.center, 14, "check", Ink);
                Alpha = a0;
            }

            var name = EditSession.RefName(key);
            var diff = tab.RefDiff(key);
            Label(new Rect(row.x + 34, row.y, row.width - 190, 22), Ellipsize(name, 14, row.width - 190), 14, shown ? Text : Text3);
            Label(new Rect(row.x + 34, row.y + 20, row.width - 190, 18), diff > 0 ? Lang.T("{0} 处不同", diff) : Lang.T("与当前一致"), 12, Text3);
            var apply = Lang.T("套用到选中");
            var aw = Ui.ButtonWidth(apply, null);
            // 「套用到选中」「整首」平时就有底色和细边（2026-12-14 用户：这两个看起来不像能点；只改这两个）
            if (tab.Selected.Count > 0 && _ui.Button("ref" + key, new Rect(row.xMax - aw - 58, row.y + 4, aw, 32), apply, null, ButtonKind.Normal))
            {
                ApplyReference(s, key, whole: false);
            }

            if (_ui.Button("refall" + key, new Rect(row.xMax - 52, row.y + 4, 52, 32), Lang.T("整首"), null, ButtonKind.Normal))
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

    /// <summary>
    /// 快捷键：左边键帽（同宽，按最长的那个），右边说明紧跟着（2026-12-14 用户截图：原来两列之间空得很开、对不齐，看着像两张表）。
    /// </summary>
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
        var keyW = 0f;
        foreach (var (key, _) in lines)
        {
            keyW = Mathf.Max(keyW, Measure(key, 12, Face.Mono, true).x + 16);
        }

        keyW = Mathf.Min(keyW, r.width * 0.45f);
        var y = r.y;
        foreach (var (key, what) in lines)
        {
            if (y + 24 > r.yMax)
            {
                break;
            }

            var cap = new Rect(r.x, y + 2, keyW, 20);
            Fill(cap, With(Color.white, 0.06f), 5);
            Stroke(cap, With(Color.white, 0.08f), 1, 5);
            Label(cap, Ellipsize(key, 12, keyW - 8, Face.Mono, true), 12, Text2, Face.Mono, true, TextAnchor.MiddleCenter);
            Label(new Rect(cap.xMax + 12, y, r.width - keyW - 12, 24), Ellipsize(what, 12, r.width - keyW - 12), 12, Text3);
            y += 27;
        }
    }
}
