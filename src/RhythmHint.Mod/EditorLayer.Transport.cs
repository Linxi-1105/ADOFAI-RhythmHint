using System;
using RhythmHint.Core;
using UnityEngine;
using static RhythmHint.WindowSkin;

namespace RhythmHint;

/// <summary>
/// 编辑页底部（示意页 v2）：一条全曲概览（音符疏密，黄点待检查、绿点改过，框出音符区正看着的一段，点或拖动跳过去），
/// 下面居中一条浮动的播放胶囊：播放、时间、速度、打拍声、音量、缩放。
/// </summary>
internal sealed partial class EditorLayer
{
    private const int DensityBuckets = 360;

    /// <param name="build">打开编辑页时的进度：概览条从左往右画出来，胶囊从中间往两边展开。</param>
    private void Transport(EditSession s, Rect r, float build)
    {
        if (build <= 0.001f)
        {
            return;
        }

        var over = new Rect(r.x, r.y, r.width, 30);
        GUI.BeginGroup(new Rect(over.x, over.y - 6, over.width * build, over.height + 12));
        GUI.BeginGroup(new Rect(-over.x, -(over.y - 6), _width, _height));
        Overview(s, over);
        GUI.EndGroup();
        GUI.EndGroup();

        var w = Mathf.Min(r.width, 1080);
        var capsule = new Rect(r.center.x - (w / 2), r.y + 44, w, 60);
        var saved = GUI.matrix;
        if (build < 1 && !Motion.Reduced)
        {
            GUIUtility.ScaleAroundPivot(new Vector2(Mathf.Lerp(0.72f, 1, build), 1), capsule.center);
        }

        Shifted(0, 0, build, () => Capsule(s, capsule));
        GUI.matrix = saved;
    }

    private void Overview(EditSession s, Rect r)
    {
        var doc = s.Doc;
        var start = Math.Min(0, FirstTime(s) - 1);
        var length = Math.Max(1, s.End + 1 - start);
        float X(double t) => r.x + (float)((t - start) / length * r.width);

        if (Repaint)
        {
            var density = s.Density(DensityBuckets);
            var bw = r.width / DensityBuckets;
            for (var i = 0; i < DensityBuckets; i++)
            {
                if (density[i] <= 0)
                {
                    continue;
                }

                var h = Mathf.Max(2, density[i] * (r.height - 10));
                Fill(new Rect(r.x + (i * bw), r.yMax - 4 - h, Mathf.Max(1, bw - 1), h), With(Color.white, 0.18f));
            }

            foreach (var n in doc.Notes)
            {
                if (n.Changed)
                {
                    Fill(new Rect(X(n.HintTime) - 1, r.yMax - 3, 2, 3), Ok);
                }
            }

            foreach (var id in doc.ReviewList())
            {
                Circle(new Vector2(X(doc.Notes[id].HintTime), r.y + 3), 3, Warn);
            }

            foreach (var id in s.Tab.Selected)
            {
                Fill(new Rect(X(doc.Notes[id].HintTime) - 0.5f, r.y + 6, 1, r.height - 10), With(Color.white, 0.6f));
            }

            var (below, above) = _fieldSpan;
            var x0 = X(s.ViewTime - below);
            var x1 = X(s.ViewTime + above);
            var view = new Rect(Mathf.Max(r.x, x0), r.y, Mathf.Min(r.xMax, x1) - Mathf.Max(r.x, x0), r.height);
            Fill(view, With(Accent, 0.1f), 4);
            Stroke(view, With(Accent, 0.55f), 1, 4);
            Fill(new Rect(X(s.ViewTime) - 1, r.y - 2, 2, r.height + 4), Accent);
        }

        var e = Event.current;
        var id2 = GUIUtility.GetControlID(FocusType.Passive);
        switch (e.GetTypeForControl(id2))
        {
            case EventType.MouseDown when e.button == 0 && _ui.Interactive && r.Contains(e.mousePosition):
                GUIUtility.hotControl = id2;
                Scrub(s, r, start, length, e.mousePosition.x, smooth: true);
                e.Use();
                break;
            case EventType.MouseDrag when GUIUtility.hotControl == id2:
                Scrub(s, r, start, length, e.mousePosition.x, smooth: false);
                e.Use();
                break;
            case EventType.MouseUp when GUIUtility.hotControl == id2:
                GUIUtility.hotControl = 0;
                e.Use();
                break;
        }
    }

    private void Scrub(EditSession s, Rect r, double start, double length, float x, bool smooth)
    {
        var t = start + (Mathf.Clamp01((x - r.x) / r.width) * length);
        if (smooth && !_player.Playing)
        {
            _viewTarget = t;
            return;
        }

        _viewTarget = double.NaN;
        s.ViewTime = t;
        if (_player.Playing)
        {
            _player.Seek(t);
        }
    }

    private void Capsule(EditSession s, Rect r)
    {
        Shadow(r, 22, 0.55f, 8);
        Fill(r, new Color(0.075f, 0.082f, 0.095f, 0.92f), r.height / 2);
        Stroke(r, With(Color.white, 0.07f), 1, r.height / 2);
        var x = r.x + 10;
        var cy = r.center.y;

        // 播放
        var play = new Rect(x, cy - 22, 44, 44);
        var hover = _ui.Hover("play", play);
        Glow(new Rect(play.x - 14, play.y - 10, play.width + 28, play.height + 26), With(Ok, 0.25f + (0.15f * hover)));
        Fill(play, Color.Lerp(Ok, Color.white, 0.15f * hover), 22);
        Icon(play.center, 20, _player.Playing ? "pause" : "play", Ink);
        if (_ui.Click(play))
        {
            TogglePlay(s);
        }

        x = play.xMax + 16;
        var now = EditTimeline.Clock(_player.Playing ? _player.Position : s.ViewTime);
        Label(new Rect(x, cy - 13, 120, 26), now, 18, Text, Face.Mono, true);
        Label(new Rect(x + 116, cy - 10, 100, 22), "/ " + EditTimeline.Clock(s.End), 12, Text3, Face.Mono);
        x += 222;
        Divider(x, cy);
        x += 18;

        // 速度
        Label(new Rect(x, cy - 11, 40, 22), Lang.T("速度"), 13, Text3);
        x += Measure(Lang.T("速度"), 13).x + 10;
        var speeds = new[] { "0.5×", "0.75×", "1×" };
        var values = new[] { 0.5f, 0.75f, 1f };
        var seg = new Rect(x, cy - 17, Ui.SegmentedWidth(speeds), 34);
        var current = Array.IndexOf(values, _player.Speed);
        var picked = _ui.Segmented("speed", seg, speeds, current < 0 ? 2 : current);
        if (picked != current && picked >= 0)
        {
            _player.SetSpeed(values[picked]);
        }

        x = seg.xMax + 16;
        Divider(x, cy);
        x += 18;

        // 打拍声
        var hits = Lang.T("打拍声");
        Label(new Rect(x, cy - 11, 80, 22), hits, 13, _player.HasHitSound ? Text3 : With(Text3, 0.5f));
        x += Measure(hits, 13).x + 10;
        var sw = new Rect(x, cy - 13, 46, 26);
        _player.HitSounds = _ui.SwitchControl("hits", sw, sw, _player.HitSounds);
        x = sw.xMax + 16;
        Divider(x, cy);
        x += 16;

        // 音量、缩放
        var rest = r.xMax - 20 - x;
        var each = (rest - 60) / 2;
        Icon(new Vector2(x + 10, cy), 17, "volume", Text3);
        _player.Volume = _ui.Slider("vol", new Rect(x + 26, cy - 16, each - 10, 32), _player.Volume, 0, 1, 0.05f, v => Mathf.RoundToInt(v * 100) + "%", compact: true);
        x += each + 30;
        Icon(new Vector2(x + 10, cy), 17, "search", Text3);
        s.PixelsPerSecond = _ui.Slider("zoom", new Rect(x + 26, cy - 16, each - 10, 32), s.PixelsPerSecond, 90, 1400, 10, v => Mathf.RoundToInt(v / 3.6f) + "%",
            compact: true);
    }

    private static void Divider(float x, float cy) => Fill(new Rect(x, cy - 14, 1, 28), With(Color.white, 0.08f));
}
