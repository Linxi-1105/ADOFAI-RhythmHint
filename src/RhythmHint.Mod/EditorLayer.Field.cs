using System;
using System.Collections.Generic;
using System.Linq;
using RhythmHint.Core;
using UnityEngine;
using static RhythmHint.WindowSkin;

namespace RhythmHint;

/// <summary>
/// 编辑页的音符区（示意页 v2：音符区是主角，占满左边大半屏）：时间往上走，判定线在下面，判定线对着 <see cref="EditSession.ViewTime"/>。
/// 从左到右：小节号和时间、当前手序（最宽最亮）、和前一个音符的间隔、各对照（窄、压暗，只有和当前不同的地方亮起来）。
/// 点音符选中（Shift 连选、Ctrl 加选），在空白处拖动框选一段时间，把音符的某个键拖到别的轨道就是改那个键；滚轮前后滚，Ctrl + 滚轮缩放。
/// </summary>
internal sealed partial class EditorLayer
{
    private const float RulerWidth = 76;
    private const float HeadHeight = 34;
    private const float JudgeFromBottom = 70;

    /// <summary>音符区判定线以下、以上各能看到多少秒（键盘换选中时判断要不要滚）。</summary>
    private (double Below, double Above) _fieldSpan = (0.4, 2);

    // 拖动：按下的音符和键、拖到的轨道；在空白处按下时是框选（起止时间）
    private int _dragNote = -1;
    private int _dragFrom = -1;
    private int _dragTo = -1;
    private bool _boxing;
    private double _boxStart;
    private double _boxEnd;
    private Vector2 _pressAt;

    private readonly struct FieldLayout
    {
        public FieldLayout(Rect area, int keys, int refCount, float pps, double view)
        {
            Area = area;
            Keys = keys;
            JudgeY = area.height - JudgeFromBottom;
            LaneW = keys switch { 4 => 84f, 6 => 64f, _ => 52f };
            LanesX = RulerWidth;
            GapX = LanesX + (LaneW * keys) + 12;
            RefLaneW = keys switch { 4 => 24f, 6 => 17f, _ => 13f };
            RefsX = GapX + 92;
            RefGap = 22;
            var room = area.width - RefsX;
            RefCount = Math.Max(0, Math.Min(refCount, (int)((room + RefGap) / ((RefLaneW * keys) + RefGap))));
            Pps = pps;
            View = view;
        }

        public Rect Area { get; }

        public int Keys { get; }

        public float JudgeY { get; }

        public float LaneW { get; }

        public float LanesX { get; }

        public float LanesW => LaneW * Keys;

        public float GapX { get; }

        public float RefLaneW { get; }

        public float RefsX { get; }

        public float RefGap { get; }

        public int RefCount { get; }

        public float Pps { get; }

        public double View { get; }

        public float RefX(int i) => RefsX + (i * ((RefLaneW * Keys) + RefGap));

        public float Y(double t) => JudgeY - (float)((t - View) * Pps);

        public double TimeAt(float y) => View + ((JudgeY - y) / Pps);

        public Rect LaneBox(float lane, float y) => new(LanesX + (lane * LaneW) + 6, y - 8, LaneW - 12, 16);

        /// <summary>x 落在当前手序的哪条轨道；不在轨道上为 -1。</summary>
        public int LaneAt(float x) => x < LanesX || x >= LanesX + LanesW ? -1 : (int)((x - LanesX) / LaneW);
    }

    /// <param name="reveal">打开编辑页时音符区从判定线往上展开到哪（0–1）。</param>
    private void Field(EditSession s, Rect area, float reveal)
    {
        if (reveal <= 0.001f)
        {
            return;
        }

        var doc = s.Doc;
        var tab = s.Tab;
        var refs = doc.References.Keys.Where(k => !s.HiddenRefs.Contains(k)).ToList();

        // 展开：外层组只露出判定线往上的一截，里层组把坐标挪回整块音符区
        var top = area.y + (area.height * (1 - reveal));
        GUI.BeginGroup(new Rect(area.x, top, area.width, area.yMax - top));
        GUI.BeginGroup(new Rect(0, area.y - top, area.width, area.height));
        var savedAlpha = Alpha;
        Alpha = savedAlpha * Mathf.Clamp01(reveal * 1.6f);
        var savedClip = _ui.Clip;
        _ui.Clip = new Rect(0, 0, area.width, area.height);
        try
        {
            var l = new FieldLayout(area, doc.Keys, refs.Count, s.PixelsPerSecond, s.ViewTime);
            _fieldSpan = ((area.height - l.JudgeY) / l.Pps, (l.JudgeY - HeadHeight) / l.Pps);
            var t0 = l.TimeAt(area.height + 20);
            var t1 = l.TimeAt(HeadHeight - 20);

            // 轨道底
            Fill(new Rect(l.LanesX - 4, 0, l.LanesW + 8, area.height), With(Color.black, 0.28f), 14);
            for (var lane = 1; lane < l.Keys; lane++)
            {
                Fill(new Rect(l.LanesX + (lane * l.LaneW), HeadHeight, 1, l.JudgeY - HeadHeight), With(Color.white, l.Keys > 4 && lane * 2 == l.Keys ? 0.1f : 0.035f));
            }

            for (var i = 0; i < l.RefCount; i++)
            {
                Fill(new Rect(l.RefX(i) - 3, 0, (l.RefLaneW * l.Keys) + 6, area.height), With(Color.black, 0.18f), 10);
            }

            BeatLines(s, l, t0, t1);
            Watermark(s, l);
            Notes(s, l, refs, t0, t1);
            Judge(s, l);
            if (_boxing)
            {
                var y0 = l.Y(Math.Max(_boxStart, _boxEnd));
                var y1 = l.Y(Math.Min(_boxStart, _boxEnd));
                var box = new Rect(l.LanesX - 4, y0, (l.RefCount > 0 ? l.RefX(l.RefCount - 1) + (l.RefLaneW * l.Keys) : l.GapX + 80) - l.LanesX + 8, y1 - y0);
                Fill(box, With(Accent, 0.08f), 6);
                Stroke(box, With(Accent, 0.45f), 1, 6);
            }

            Heads(s, tab, l, refs);
            FieldInput(s, l, refs);
        }
        finally
        {
            _ui.Clip = savedClip;
            Alpha = savedAlpha;
            GUI.EndGroup();
            GUI.EndGroup();
        }

        if (reveal < 1 && !Motion.Reduced)
        {
            // 展开的前沿一道淡光
            Glow(new Rect(area.x - 40, top - 18, area.width * 0.6f, 36), With(Ok, 0.25f * (1 - reveal)));
        }
    }

    /// <summary>节拍线：小节线亮一点，左边写小节号。</summary>
    private static void BeatLines(EditSession s, in FieldLayout l, double t0, double t1)
    {
        var beats = s.Snapshot.Beats;
        var numbers = s.MeasureNumbers;
        var right = l.RefCount > 0 ? l.RefX(l.RefCount - 1) + (l.RefLaneW * l.Keys) : l.GapX + 80;
        for (var i = Math.Max(0, EditTimeline.LastAtOrBefore(beats, t0)); i < beats.Count && beats[i].Time <= t1; i++)
        {
            var y = l.Y(beats[i].Time);
            if (y < HeadHeight || y > l.JudgeY + 2)
            {
                continue;
            }

            if (beats[i].IsMeasure)
            {
                Fill(new Rect(l.LanesX, y, right - l.LanesX, 1), With(Color.white, 0.1f));
                Label(new Rect(0, y - 9, RulerWidth - 14, 18), numbers[i].ToString(), 12, Text3, Face.Mono, anchor: TextAnchor.MiddleRight);
            }
            else
            {
                Fill(new Rect(l.LanesX, y, l.LanesW, 1), With(Color.white, 0.035f));
            }
        }
    }

    /// <summary>判定线这里是第几小节：大号淡色数字垫在轨道后面（示意页 v2 的「83」）。</summary>
    private static void Watermark(EditSession s, in FieldLayout l)
    {
        var i = EditTimeline.LastAtOrBefore(s.Snapshot.Beats, l.View + 0.0001);
        if (i < 0)
        {
            return;
        }

        Label(new Rect(l.LanesX + 8, l.JudgeY - 150, l.LanesW, 70), s.MeasureNumbers[i].ToString(), 52, With(Color.white, 0.05f), Face.Display);
    }

    private void Notes(EditSession s, in FieldLayout l, List<string> refs, double t0, double t1)
    {
        var doc = s.Doc;
        var tab = s.Tab;
        var notes = doc.Notes;
        var mouse = Event.current.mousePosition;
        var hoverNote = _ui.Interactive && _ui.Clip.Contains(mouse) ? NoteAt(s, l, mouse, refs.Count) : (-1, -1);
        var lastGapY = float.MaxValue;
        var beats = s.Snapshot.Beats;
        for (var i = s.FirstAtOrAfter(t0 - 4); i < notes.Count && notes[i].HintTime <= t1; i++)
        {
            var n = notes[i];
            var y = l.Y(n.HintTime);
            var selected = tab.Selected.Contains(i);
            var color = NoteColor(n);

            // 长按尾巴（往上画到松开的时间）
            for (var j = 0; j < n.Lanes.Count; j++)
            {
                var press = n.Lanes[j];
                if (press.Hold > 0)
                {
                    var box = l.LaneBox(LaneOf(n, j, press.Lane), y);
                    var top = l.Y(n.HintTime + press.Hold);
                    Fill(new Rect(box.center.x - (box.width * 0.18f), top, box.width * 0.36f, y - top), With(color, selected ? 0.6f : 0.4f), 4);
                }
            }

            if (y < HeadHeight - 12 || y > l.Area.height + 12)
            {
                continue;
            }

            // 待检查：黄色虚线框住这一行；改过的：左边一道绿
            if (n.NeedsReview)
            {
                var row = new Rect(l.LanesX - 2, y - 13, l.LanesW + 4, 26);
                Dashed(row, With(Warn, 0.85f));
            }

            if (n.Changed)
            {
                Fill(new Rect(l.LanesX - 14, y - 7, 4, 14), With(Ok, 0.9f), 2);
            }

            if (selected)
            {
                Fill(new Rect(0, y - 14, l.LanesX - 18, 28), With(Color.white, 0.04f), 6);
            }

            // 键（多押之间连一道细线）
            if (n.Lanes.Count > 1)
            {
                var a = l.LaneBox(LaneOf(n, 0, n.Lanes[0].Lane), y);
                var b = l.LaneBox(LaneOf(n, n.Lanes.Count - 1, n.Lanes[n.Lanes.Count - 1].Lane), y);
                Fill(new Rect(a.center.x, y - 1, b.center.x - a.center.x, 2), With(color, 0.35f));
            }

            var ripple = selected ? RippleFor(i) : null;
            for (var j = 0; j < n.Lanes.Count; j++)
            {
                var press = n.Lanes[j];
                var box = l.LaneBox(LaneOf(n, j, press.Lane), y);
                if (ripple is { } rp)
                {
                    Stroke(new Rect(box.x - 3 - rp.Grow, box.y - 3 - rp.Grow, box.width + 6 + (rp.Grow * 2), box.height + 6 + (rp.Grow * 2)), With(Color.white, rp.Alpha), 1.5f,
                        7 + rp.Grow);
                }

                var dragging = _dragNote == i && _dragFrom == press.Lane && _dragTo >= 0 && _dragTo != _dragFrom;
                var hover = hoverNote.Item1 == i && hoverNote.Item2 == press.Lane;
                if (selected)
                {
                    Glow(new Rect(box.x - 12, box.y - 10, box.width + 24, box.height + 20), With(color, 0.45f));
                }

                Fill(box, dragging ? With(color, 0.35f) : hover ? Color.Lerp(color, Color.white, 0.25f) : color, 5);
                Fill(new Rect(box.x + 3, box.y + 2, box.width - 6, 2), With(Color.white, 0.3f), 1);
                if (selected)
                {
                    Stroke(new Rect(box.x - 3, box.y - 3, box.width + 6, box.height + 6), Color.white, 2, 7);
                }

                if (dragging)
                {
                    var ghost = l.LaneBox(_dragTo, y);
                    Fill(ghost, With(color, 0.85f), 5);
                    Stroke(new Rect(ghost.x - 3, ghost.y - 3, ghost.width + 6, ghost.height + 6), With(Color.white, 0.8f), 2, 7);
                }
            }

            // 间隔（和前一个音符；挤在一起时跳过，免得字叠在一起）
            if (i > 0 && lastGapY - y >= 18)
            {
                var gap = n.HintTime - notes[i - 1].HintTime;
                var ms = Mathf.RoundToInt((float)(gap * 1000));
                var fraction = EditTimeline.Fraction(gap, EditTimeline.BeatLength(beats, n.HintTime));
                Label(new Rect(l.GapX, y - 9, 40, 18), ms.ToString(), 12, Text3, Face.Mono);
                if (fraction.Length > 0)
                {
                    Label(new Rect(l.GapX + 40, y - 9, 48, 18), fraction, 12, With(Text3, 0.7f), Face.Mono);
                }

                lastGapY = y;
            }

            // 对照：和当前一样的压暗，不一样的亮起来、底下垫一道
            for (var k = 0; k < l.RefCount; k++)
            {
                var r = doc.ReferenceLanes(n, refs[k]);
                if (r == null)
                {
                    continue;
                }

                var x = l.RefX(k);
                var same = EditTab.SameLanes(r, n.Lanes);
                if (!same)
                {
                    Fill(new Rect(x - 3, y - 9, (l.RefLaneW * l.Keys) + 6, 18), With(Color.white, 0.05f), 4);
                }

                foreach (var press in r)
                {
                    Fill(new Rect(x + (press.Lane * l.RefLaneW) + 2, y - 4, l.RefLaneW - 4, 8), With(color, same ? 0.25f : 0.95f), 3);
                }
            }
        }
    }

    /// <summary>虚线框（待检查）：四条边分段画。</summary>
    private static void Dashed(Rect r, Color c)
    {
        const float dash = 6;
        const float gap = 4;
        for (var x = r.x; x < r.xMax; x += dash + gap)
        {
            var w = Mathf.Min(dash, r.xMax - x);
            Fill(new Rect(x, r.y, w, 1.5f), c);
            Fill(new Rect(x, r.yMax - 1.5f, w, 1.5f), c);
        }

        for (var y = r.y; y < r.yMax; y += dash + gap)
        {
            var h = Mathf.Min(dash, r.yMax - y);
            Fill(new Rect(r.x, y, 1.5f, h), c);
            Fill(new Rect(r.xMax - 1.5f, y, 1.5f, h), c);
        }
    }

    /// <summary>判定线、判定线这里的时间、判定线下面的键名（点它等于按这条轨道的键）。</summary>
    private void Judge(EditSession s, in FieldLayout l)
    {
        var tab = s.Tab;
        var right = l.RefCount > 0 ? l.RefX(l.RefCount - 1) + (l.RefLaneW * l.Keys) : l.GapX + 80;
        Fill(new Rect(l.LanesX - 4, l.JudgeY + 1, l.Area.width - l.LanesX, l.Area.height - l.JudgeY), With(Base, 0.55f));
        Glow(new Rect(l.LanesX - 30, l.JudgeY - 14, l.LanesW + 60, 28), With(Ok, 0.25f));
        Fill(new Rect(l.LanesX - 4, l.JudgeY - 1, l.LanesW + 8, 2), With(Ok, 0.9f));
        Fill(new Rect(l.LanesX + l.LanesW + 4, l.JudgeY, right - l.LanesX - l.LanesW, 1), With(Color.white, 0.1f));
        Label(new Rect(0, l.JudgeY - 10, RulerWidth - 8, 20), EditTimeline.Clock(s.ViewTime).Substring(0, 8), 12, With(Ok, 0.9f), Face.Mono, true,
            TextAnchor.MiddleRight);

        var single = tab.Single;
        if (single != null)
        {
            Ripple(single.Id);
        }

        for (var lane = 0; lane < l.Keys; lane++)
        {
            var r = new Rect(l.LanesX + (lane * l.LaneW) + 6, l.JudgeY + 14, l.LaneW - 12, 40);
            var on = single != null && single.Lanes.Any(p => p.Lane == lane);
            var hover = _ui.Hover("lane" + lane, r);
            Fill(r, on ? With(NoteColor(single!), 0.9f) : With(Color.white, 0.05f + (0.05f * hover)), 9);
            var label = lane < s.Doc.KeyLabels.Count ? KeyBindings.Display(s.Doc.KeyLabels[lane]) : (lane + 1).ToString();
            Label(r, Ellipsize(label, 14, r.width - 6, Face.Mono, true), 14, on ? Ink : Text2, Face.Mono, true, TextAnchor.MiddleCenter);
            if (_ui.Click(r))
            {
                LaneKey(s, lane);
            }
        }
    }

    /// <summary>每一列的标题（盖在音符上面，下面一段渐隐）：当前手序和作者、间隔、对照名和不同的数量（点标题把对照套用到选中的音符）。</summary>
    private void Heads(EditSession s, EditTab tab, in FieldLayout l, List<string> refs)
    {
        for (var i = 0; i < 6; i++)
        {
            Fill(new Rect(0, HeadHeight + (i * 4), l.Area.width, 4), With(Base, 0.5f - (i * 0.08f)));
        }

        Fill(new Rect(0, 0, l.Area.width, HeadHeight), With(Base, 0.72f));
        var author = s.Doc.Author.Length > 0 ? s.Doc.Author : Lang.T("未署名");
        Label(new Rect(l.LanesX, 6, 120, 22), Lang.T("当前手序"), 14, Text, bold: true);
        Label(new Rect(l.LanesX + Measure(Lang.T("当前手序"), 14, Face.Body, true).x + 10, 6, l.LanesW, 22),
            Ellipsize(author + " " + s.Doc.Keys + "K", 12, l.LanesW - 90), 12, Text3);
        Label(new Rect(l.GapX, 6, 80, 22), Lang.T("间隔"), 12, Text3);
        for (var k = 0; k < l.RefCount; k++)
        {
            var x = l.RefX(k);
            var w = l.RefLaneW * l.Keys;
            var head = new Rect(x - 4, 2, w + 8, 30);
            var hover = tab.Selected.Count > 0 ? _ui.Hover("rh" + refs[k], head) : 0;
            if (hover > 0.01f)
            {
                Fill(head, With(Color.white, 0.06f * hover), 6);
            }

            var diff = tab.RefDiff(refs[k]);
            var name = Ellipsize(EditSession.RefName(refs[k]), 12, w - 22);
            Label(new Rect(x, 6, w, 22), name, 12, Mix(Text3, Text, hover));
            Label(new Rect(x, 6, w, 22), diff.ToString(), 12, diff > 0 ? Gold : Text3, Face.Mono, true, TextAnchor.MiddleRight);
            if (tab.Selected.Count > 0 && _ui.Click(head))
            {
                ApplyReference(s, refs[k], whole: false);
            }
        }
    }

    /// <summary>鼠标下的音符和键：在当前手序里按轨道和时间认（音符上下 9 像素内）；在对照列和间隔列里只按时间认，键为 -1。</summary>
    private static (int Note, int Lane) NoteAt(EditSession s, in FieldLayout l, Vector2 p, int refCount)
    {
        var right = refCount > 0 ? l.RefX(Math.Min(refCount, l.RefCount) - 1) + (l.RefLaneW * l.Keys) : l.GapX + 80;
        if (p.y < HeadHeight || p.y > l.JudgeY + 10 || p.x < l.LanesX - 18 || p.x > right)
        {
            return (-1, -1);
        }

        var lane = l.LaneAt(p.x);
        var notes = s.Doc.Notes;
        var t = l.TimeAt(p.y);
        var best = -1;
        var bestD = 10f;
        for (var i = Math.Max(0, s.FirstAtOrAfter(t - (12 / l.Pps)) - 1); i < notes.Count && notes[i].HintTime <= t + (12 / l.Pps); i++)
        {
            var d = Mathf.Abs(l.Y(notes[i].HintTime) - p.y);
            if (d >= bestD)
            {
                continue;
            }

            if (lane >= 0 && !notes[i].Lanes.Any(x => x.Lane == lane))
            {
                continue; // 在轨道上点：只认这条轨道上有键的音符
            }

            best = i;
            bestD = d;
        }

        return (best, best >= 0 && lane >= 0 ? lane : -1);
    }

    private void FieldInput(EditSession s, in FieldLayout l, List<string> refs)
    {
        var e = Event.current;
        var id = GUIUtility.GetControlID(FocusType.Passive);
        var tab = s.Tab;
        switch (e.GetTypeForControl(id))
        {
            case EventType.MouseDown when e.button == 0 && _ui.Interactive && _ui.Clip.Contains(e.mousePosition)
                && e.mousePosition.y > HeadHeight && e.mousePosition.y < l.JudgeY + 10:
                {
                    var (note, lane) = NoteAt(s, l, e.mousePosition, refs.Count);
                    _pressAt = e.mousePosition;
                    if (note >= 0)
                    {
                        if (Ctrl)
                        {
                            tab.Toggle(note);
                        }
                        else if (Shift)
                        {
                            tab.Select(note, extend: true);
                        }
                        else if (!tab.Selected.Contains(note))
                        {
                            tab.Select(note);
                        }

                        _dragNote = lane >= 0 ? note : -1;
                        _dragFrom = lane;
                        _dragTo = lane;
                    }
                    else if (e.mousePosition.x >= l.LanesX - 18)
                    {
                        _boxing = true;
                        _boxStart = _boxEnd = l.TimeAt(e.mousePosition.y);
                    }

                    GUIUtility.hotControl = id;
                    e.Use();
                    break;
                }

            case EventType.MouseDrag when GUIUtility.hotControl == id:
                if (_dragNote >= 0)
                {
                    var lane = l.LaneAt(e.mousePosition.x);
                    _dragTo = lane >= 0 ? lane : _dragTo;
                }
                else if (_boxing)
                {
                    _boxEnd = l.TimeAt(Mathf.Clamp(e.mousePosition.y, HeadHeight, l.JudgeY));
                    // 拖到边上时往那边滚
                    if (e.mousePosition.y < HeadHeight + 30)
                    {
                        s.ViewTime += 0.02 * (1 + ((HeadHeight + 30 - e.mousePosition.y) / 20));
                    }
                    else if (e.mousePosition.y > l.JudgeY - 20)
                    {
                        s.ViewTime -= 0.02 * (1 + ((e.mousePosition.y - l.JudgeY + 20) / 20));
                    }
                }

                e.Use();
                break;
            case EventType.MouseUp when GUIUtility.hotControl == id:
                GUIUtility.hotControl = 0;
                if (_dragNote >= 0 && _dragTo >= 0 && _dragTo != _dragFrom)
                {
                    var n = s.Doc.Notes[_dragNote];
                    var change = n.IsChord ? EditOps.MoveKey(s.Doc, n, _dragFrom, _dragTo) : EditOps.ToLane(s.Doc, new[] { n }, _dragTo);
                    Apply(s, change, Lang.T("该轨道已有此音符的键。"));
                }
                else if (_boxing)
                {
                    if ((e.mousePosition - _pressAt).magnitude > 5)
                    {
                        tab.SelectRange(Math.Min(_boxStart, _boxEnd), Math.Max(_boxStart, _boxEnd), add: Shift || Ctrl);
                    }
                    else if (!Shift && !Ctrl)
                    {
                        tab.ClearSelection();
                    }
                }
                else if (_dragNote >= 0 && !Shift && !Ctrl && (e.mousePosition - _pressAt).magnitude <= 5)
                {
                    tab.Select(_dragNote); // 点的是多选里的一个：只留它
                }

                _dragNote = _dragFrom = _dragTo = -1;
                _boxing = false;
                e.Use();
                break;
            case EventType.ScrollWheel when _ui.Interactive && _ui.Clip.Contains(e.mousePosition):
                if (Ctrl)
                {
                    s.PixelsPerSecond = Mathf.Clamp(s.PixelsPerSecond * (e.delta.y > 0 ? 0.88f : 1.14f), 90, 1400);
                }
                else
                {
                    // 往下滚看更早的（时间往上走）
                    SeekView(s, (double.IsNaN(_viewTarget) ? s.ViewTime : _viewTarget) - (e.delta.y * 30 / s.PixelsPerSecond));
                }

                e.Use();
                break;
        }
    }
}
