using System;
using System.Collections.Generic;
using RhythmHint.Core;
using UnityEngine;
using static RhythmHint.WindowSkin;

namespace RhythmHint;

/// <summary>
/// 轨道预览（示意页 v2 右栏；2026-12-14 用户：「这个手序编辑器界面目前不能实时看到谱面」）：
/// 这一关的砖按游戏排好的位置画出来（<see cref="EditSession.Floors"/>），红星球停在选中的音符那块砖上，播放时跟着播放头在两块砖之间走，
/// 蓝星球在下一块要按的砖上；有音符的砖点上音符的颜色（单押橙、双押蓝、三押及以上紫），选中的那块描白边。镜头缓缓跟过去。
/// 砖块的移动、旋转这类事件不重放：画的是游戏载入关卡时排好的位置。
/// </summary>
internal sealed partial class EditorLayer
{
    private const float TrackSpacing = 38;          // 相邻两块砖在预览里隔多少像素

    private static readonly Color TileColor = new(0.93f, 0.89f, 0.81f);

    private Vector2 _trackCamera;
    private EditSession? _trackFor;
    private int[] _tileNote = Array.Empty<int>();   // 砖号 → 音符序号（没有音符为 -1）
    private EditTab? _tileNoteFor;

    private void TrackPreview(EditSession s, Rect r)
    {
        Card(r);
        Label(new Rect(r.x + 22, r.y + 14, r.width - 44, 20), Lang.T("轨道预览"), 13, Text3);
        var floors = s.Floors;
        var inner = new Rect(r.x + 10, r.y + 40, r.width - 20, r.height - 50);
        if (floors.Count < 2 || s.Snapshot.Hits.Count == 0)
        {
            Label(inner, Lang.T("未读取到砖块位置。"), 13, Text3, anchor: TextAnchor.MiddleCenter);
            return;
        }

        var (from, to, frac) = TrackPosition(s);
        var at = Vector2.Lerp(floors[from], floors[to], frac);
        if (_trackFor != s || Motion.Reduced)
        {
            _trackFor = s;
            _trackCamera = at;
        }
        else if (Event.current.type == EventType.Repaint)
        {
            // 一帧里 OnGUI 会跑好几遍（布局、重画），只在重画时往前追，速度才和帧率无关
            _trackCamera = Vector2.Lerp(_trackCamera, at, 1 - Mathf.Exp(-8 * Time.unscaledDeltaTime));
        }

        var k = TrackSpacing / Mathf.Max(0.05f, s.FloorStep);
        var c = new Vector2(inner.width / 2, inner.height / 2);
        Vector2 P(Vector2 w) => new(c.x + ((w.x - _trackCamera.x) * k), c.y - ((w.y - _trackCamera.y) * k));
        bool Inside(Vector2 p) => p.x > -24 && p.x < inner.width + 24 && p.y > -24 && p.y < inner.height + 24;

        var tileNote = TileNotes(s);
        var selectedTile = s.Tab.Single?.Tile ?? -1;
        var first = Math.Max(0, from - 60);
        var last = Math.Min(floors.Count - 1, from + 90);
        var size = TrackSpacing * 0.62f;
        GUI.BeginGroup(inner);
        try
        {
            // 先画砖和砖之间的连接，再画砖：看起来是一条连着的路
            for (var i = first; i < last; i++)
            {
                var a = P(floors[i]);
                var b = P(floors[i + 1]);
                if (Inside(a) || Inside(b))
                {
                    var m = (a + b) / 2;
                    Fill(new Rect(m.x - (size * 0.36f), m.y - (size * 0.36f), size * 0.72f, size * 0.72f), With(TileColor, i < from ? 0.18f : 0.55f), 4);
                }
            }

            for (var i = first; i <= last; i++)
            {
                var p = P(floors[i]);
                if (!Inside(p))
                {
                    continue;
                }

                var past = i < from;
                Fill(new Rect(p.x - (size / 2), p.y - (size / 2), size, size), With(TileColor, past ? 0.25f : 0.85f), 6);
                var note = i < tileNote.Length ? tileNote[i] : -1;
                if (note >= 0)
                {
                    Circle(p, 5, With(NoteColor(s.Doc.Notes[note]), past ? 0.4f : 1));
                }

                if (i == selectedTile)
                {
                    Stroke(new Rect(p.x - (size / 2) - 3, p.y - (size / 2) - 3, size + 6, size + 6), Color.white, 2, 8);
                }
            }

            // 星球：红的在当前位置，蓝的在下一块要按的砖
            var red = P(at);
            var blue = P(floors[to]);
            Glow(new Rect(red.x - 26, red.y - 26, 52, 52), With(Danger, 0.45f));
            Circle(red, 9, Danger);
            Circle(blue, 8, Blue);
        }
        finally
        {
            GUI.EndGroup();
        }
    }

    /// <summary>现在在哪两块要按的砖之间、走了多少（播放时按播放头，不播放时按选中的音符，都没有时按判定线）。</summary>
    private (int From, int To, float Frac) TrackPosition(EditSession s)
    {
        var hits = s.Snapshot.Hits;
        var t = _player.Playing || s.Tab.Single == null ? s.ViewTime : s.Tab.Single.HintTime;
        var lo = 0;
        var hi = hits.Count - 1;
        if (t <= hits[0].Time)
        {
            return (hits[0].TileIndex, hits[0].TileIndex, 0);
        }

        while (lo < hi)
        {
            var mid = (lo + hi + 1) / 2;
            if (hits[mid].Time <= t)
            {
                lo = mid;
            }
            else
            {
                hi = mid - 1;
            }
        }

        if (lo >= hits.Count - 1)
        {
            return (hits[lo].TileIndex, hits[lo].TileIndex, 0);
        }

        var span = hits[lo + 1].Time - hits[lo].Time;
        var frac = span > 0 ? (float)((t - hits[lo].Time) / span) : 0;
        var count = s.Floors.Count;
        return (Math.Min(hits[lo].TileIndex, count - 1), Math.Min(hits[lo + 1].TileIndex, count - 1), Mathf.Clamp01(frac));
    }

    /// <summary>砖号 → 音符序号（换键数后音符分组不同，按当前这份重算）。</summary>
    private int[] TileNotes(EditSession s)
    {
        if (_tileNoteFor == s.Tab && _tileNote.Length == s.Floors.Count)
        {
            return _tileNote;
        }

        _tileNoteFor = s.Tab;
        _tileNote = new int[s.Floors.Count];
        for (var i = 0; i < _tileNote.Length; i++)
        {
            _tileNote[i] = -1;
        }

        var notes = s.Doc.Notes;
        for (var i = 0; i < notes.Count; i++)
        {
            if (notes[i].Tile >= 0 && notes[i].Tile < _tileNote.Length)
            {
                _tileNote[notes[i].Tile] = i;
            }
        }

        return _tileNote;
    }

    /// <summary>右栏各块的高度：选中的音符固定，轨道预览占剩下的大部分，对照按行数，快捷键放得下才放。</summary>
    private static (float Track, float Refs) InspectorHeights(float room, int refRows)
    {
        var refs = Mathf.Min(58 + (Mathf.Max(1, refRows) * 48), 250);
        var track = Mathf.Clamp(room - refs - 16, 0, 300);
        return (track >= 160 ? track : 0, refs);
    }
}
