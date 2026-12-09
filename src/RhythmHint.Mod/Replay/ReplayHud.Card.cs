using System;
using System.Collections.Generic;
using System.Globalization;
using RhythmHint.Core;
using UnityEngine;

namespace RhythmHint;

/// <summary>
/// 右侧常驻卡片（这一下、整局偏差分布、统计）和播完时的本局总结。
/// 「这一下」播放中停在最近一处不完美上（6 秒内全部完美时写「这一段全部完美」），暂停后才切换成当前这一下：播放时不能飞速变化（2026-12-09 定的第四版）。
/// 只列这一下用到的键，每个键一格、最多 4 格，按几个键都一样（2026-12-09 用户：玩家可能按很多键）。
/// </summary>
internal sealed partial class ReplayHud
{
    private const int HistogramBins = 31;

    private const double HistogramRange = 60;

    private Rect CardRect(Rect area, ReplayAnalysis analysis)
    {
        var width = S(304);
        var cells = Math.Max(1, CurrentGroup(analysis).Count);
        var hitsHeight = cells <= 1 ? S(74) : cells <= 2 ? S(74) : S(156);
        var height = S(14) + S(26) + hitsHeight + S(14) + S(26) + S(72) + S(20) + S(12) + (S(22) * 4) + S(12);
        return new Rect(area.xMax - S(20) - width, area.y + S(20), width, height);
    }

    /// <summary>卡片上「这一下」的那几下：暂停时是当前这一下，播放时是最近一处不完美。</summary>
    private static IReadOnlyList<ReplayPress> CurrentGroup(ReplayAnalysis analysis)
    {
        var now = ReplayApi.SongPosition();
        var index = ReplayPlayer.Paused || ReplayPlayer.Ended ? analysis.LastAt(now) : analysis.LatestImperfect(now);
        return analysis.GroupAt(index);
    }

    private void DrawCard(Rect card, ReplayAnalysis analysis, double now)
    {
        WindowSkin.Shadow(card, S(24), 0.5f, S(6));
        WindowSkin.Fill(card, Surface, S(18));
        WindowSkin.Fill(new Rect(card.x + S(18), card.y, card.width - S(36), 1), new Color(1, 1, 1, 0.06f));
        var x = card.x + S(14);
        var w = card.width - S(28);
        var y = card.y + S(14);

        // 这一下
        var paused = ReplayPlayer.Paused;
        var group = CurrentGroup(analysis);
        WindowSkin.Label(new Rect(x, y, w, S(20)), paused ? Lang.T("这一下") : Lang.T("最近一处不完美"), Font(13), Text1, WindowSkin.Face.Display, true);
        if (group.Count > 0)
        {
            var floors = new List<int>();
            foreach (var press in group)
            {
                if (press.Advanced && !floors.Contains(press.Floor))
                {
                    floors.Add(press.Floor);
                }
            }

            var where = floors.Count == 0 ? Lang.T("未打中砖") : floors.Count == 1 ? Lang.T("第 {0} 块", floors[0]) : Lang.T("第 {0}–{1} 块", floors[0], floors[floors.Count - 1]);
            WindowSkin.Label(new Rect(x, y, w, S(20)), where + Gap + Clock(group[0].T), Font(11.5f), Text3, anchor: TextAnchor.MiddleRight);
        }

        y += S(26);
        var hitsHeight = group.Count <= 2 ? S(74) : S(156);
        if (group.Count == 0)
        {
            WindowSkin.Label(new Rect(x, y, w, S(30)), paused ? Lang.T("尚未开始") : Lang.T("此段全部完美"), Font(12), Text3);
        }
        else
        {
            var cellW = group.Count == 1 ? w : (w - S(8)) / 2;
            for (var i = 0; i < group.Count; i++)
            {
                var cell = new Rect(x + ((i % 2) * (cellW + S(8))), y + ((i / 2) * S(82)), cellW, S(74));
                DrawHitCell(cell, group[i]);
            }
        }

        y += hitsHeight + S(14);

        // 整局偏差分布
        WindowSkin.Label(new Rect(x, y, w, S(18)), Lang.T("整局偏差分布"), Font(11.5f), Text3);
        var accuracy = ReplayPlayer.Recording!.Accuracy;
        var summary = accuracy > 0
            ? Lang.T("{0} 下　准确率 {1}", analysis.StatCount, (accuracy * 100).ToString("0.00", CultureInfo.InvariantCulture) + "%")
            : Lang.T("{0} 下", analysis.StatCount);
        WindowSkin.Label(new Rect(x, y, w, S(18)), summary, Font(11.5f), Text3, anchor: TextAnchor.MiddleRight);
        y += S(26);
        DrawHistogram(new Rect(x, y, w, S(64)), analysis);
        y += S(72);
        WindowSkin.Label(new Rect(x, y, w, S(14)), Lang.T("偏快 {0}", HistogramRange), Font(9.5f), Text3);
        WindowSkin.Label(new Rect(x, y, w, S(14)), "0", Font(9.5f), Text3, anchor: TextAnchor.MiddleCenter);
        WindowSkin.Label(new Rect(x, y, w, S(14)), Lang.T("偏慢 {0}", HistogramRange), Font(9.5f), Text3, anchor: TextAnchor.MiddleRight);
        y += S(20) + S(12);

        // 统计
        StatRow(ref y, x, w, Lang.T("平均偏差"), Lang.T("{0} 毫秒", Signed(analysis.Mean, 1)), Math.Abs(analysis.Mean) >= 3 ? new Color(1, 0.61f, 0.45f) : Text1);
        StatRow(ref y, x, w, Lang.T("稳定度"), Lang.T("±{0} 毫秒", analysis.Spread.ToString("0.0", CultureInfo.InvariantCulture)), Text1);
        var offset = analysis.SuggestedOffset;
        StatRow(ref y, x, w, Lang.T("建议输入偏移"), offset > 0 ? Lang.T("增加 {0} 毫秒", offset) : offset < 0 ? Lang.T("减少 {0} 毫秒", -offset) : Lang.T("无需调整"), offset != 0 ? Accent2 : Text2);
        var worst = analysis.WorstKey;
        StatRow(ref y, x, w, Lang.T("最需要注意的键"), worst == null || Math.Abs(worst.Mean) < 3 ? Lang.T("无") :
            worst.Mean > 0 ? Lang.T("{0} 键，平均偏慢 {1} 毫秒", worst.Key, Math.Abs(worst.Mean).ToString("0.0", CultureInfo.InvariantCulture))
                : Lang.T("{0} 键，平均偏快 {1} 毫秒", worst.Key, Math.Abs(worst.Mean).ToString("0.0", CultureInfo.InvariantCulture)), Text1);
    }

    private void DrawHitCell(Rect cell, ReplayPress press)
    {
        var color = GameJudgments.Color(press.Judgment);
        WindowSkin.Fill(cell, Tint, S(12));
        if (press.Severity >= 2 || press.Ghost)
        {
            WindowSkin.Stroke(cell, new Color(color.r, color.g, color.b, 0.45f), S(1), S(12));
        }

        var x = cell.x + S(11);
        var w = cell.width - S(22);
        WindowSkin.Label(new Rect(x, cell.y + S(8), w, S(16)), Lang.T("键 {0}", press.Key.Length > 0 ? press.Key : "?"), Font(11.5f), Text2);
        if (press.Ghost)
        {
            WindowSkin.Label(new Rect(x, cell.y + S(8), w, S(16)), Lang.T("未命中砖"), Font(11), Text3, anchor: TextAnchor.MiddleRight);
        }

        var value = Signed(press.Ms, 0);
        var valueSize = Font(21);
        var valueWidth = WindowSkin.Measure(value, valueSize, WindowSkin.Face.Display, true).x;
        WindowSkin.Label(new Rect(x, cell.y + S(26), valueWidth + S(4), S(26)), value, valueSize, color, WindowSkin.Face.Display, true);
        WindowSkin.Label(new Rect(x + valueWidth + S(4), cell.y + S(31), S(40), S(20)), Lang.T("毫秒"), Font(11), color);
        WindowSkin.Label(new Rect(x, cell.y + S(52), w, S(16)), GameJudgments.Text(press.Judgment), Font(11.5f), color);
    }

    private void DrawHistogram(Rect r, ReplayAnalysis analysis)
    {
        var bins = analysis.Histogram(HistogramBins, HistogramRange);
        var max = 1;
        foreach (var n in bins)
        {
            max = Math.Max(max, n);
        }

        var bw = r.width / HistogramBins;
        for (var i = 0; i < HistogramBins; i++)
        {
            if (bins[i] == 0)
            {
                continue;
            }

            var center = -HistogramRange + ((i + 0.5) * (2 * HistogramRange / HistogramBins));
            var judgment = Math.Abs(center) <= 17 ? Judgment.Perfect : Math.Abs(center) <= 38 ? Judgment.EarlyPerfect : Math.Abs(center) <= 58 ? Judgment.VeryEarly : Judgment.TooEarly;
            var h = Mathf.Max(S(3), Mathf.Sqrt(bins[i] / (float)max) * r.height);
            WindowSkin.Fill(new Rect(r.x + (i * bw) + S(1.5f), r.yMax - h, bw - S(3), h), WindowSkin.With(GameJudgments.Color(judgment), 0.9f), S(2.5f));
        }

        WindowSkin.Fill(new Rect(r.center.x - S(0.5f), r.y, S(1), r.height), new Color(1, 1, 1, 0.3f));
    }

    private void StatRow(ref float y, float x, float w, string label, string value, Color color)
    {
        WindowSkin.Label(new Rect(x, y, w, S(18)), label, Font(12), Text2);
        WindowSkin.Label(new Rect(x, y, w, S(18)), value, Font(12), color, WindowSkin.Face.Display, true, TextAnchor.MiddleRight);
        y += S(22);
    }

    // ---------------- 本局总结 ----------------

    private void DrawSummary(Rect area, ReplayRecording recording, ReplayAnalysis analysis)
    {
        WindowSkin.Alpha = 1;
        WindowSkin.Fill(area, new Color(0, 0, 0, 0.45f));
        var w = S(580);
        var h = S(372);
        var r = new Rect(area.center.x - (w / 2), area.center.y - (h / 2) - S(20), w, h);
        WindowSkin.Shadow(r, S(40), 0.7f, S(10));
        WindowSkin.Fill(r, Surface2, S(20));
        var x = r.x + S(26);
        var cw = w - S(52);
        var y = r.y + S(24);

        var died = recording.Result.StartsWith("died", StringComparison.Ordinal);
        var title = died ? Lang.T("死亡于第 {0} 块", recording.EndFloor) : recording.Result == "won" ? Lang.T("已通关") : Lang.T("回放结束");
        WindowSkin.Label(new Rect(x, y, cw, S(30)), title, Font(23), Text1, WindowSkin.Face.Display, true);
        var progress = recording.FloorCount > 0 ? Math.Min(1, recording.EndFloor / (double)Math.Max(1, recording.FloorCount - 1)) : 0;
        var reason = recording.Result switch
        {
            "died-overload" => Lang.T("过载"),
            "died-multipress" => Lang.T("同时按下的键过多"),
            "died" => Lang.T("未在判定范围内按下"),
            _ => string.Empty,
        };
        var sub = Lang.T("进度 {0}%", (progress * 100).ToString("0.0", CultureInfo.InvariantCulture)) + Gap + Clock(recording.EndT) + (reason.Length > 0 ? Gap + reason : string.Empty);
        WindowSkin.Label(new Rect(x, y + S(34), cw, S(18)), sub, Font(12.5f), Text2);
        if (recording.Accuracy > 0)
        {
            WindowSkin.Label(new Rect(x, y - S(4), cw, S(44)), (recording.Accuracy * 100).ToString("0.00", CultureInfo.InvariantCulture) + "%", Font(40), Text1, WindowSkin.Face.Display, true, TextAnchor.MiddleRight);
            WindowSkin.Label(new Rect(x, y + S(38), cw, S(14)), Lang.T("准确率"), Font(11), Text3, anchor: TextAnchor.MiddleRight);
        }

        y += S(68);
        var track = new Rect(x, y, cw, S(4));
        WindowSkin.Fill(track, Tint2, S(2));
        WindowSkin.Fill(new Rect(track.x, track.y, track.width * (float)progress, track.height), new Color(1, 1, 1, 0.85f), S(2));
        if (died)
        {
            WindowSkin.Fill(new Rect(track.x + (track.width * (float)progress) - S(1.5f), track.y - S(5), S(3), S(14)), new Color(1, 0.16f, 0.16f), S(1.5f));
        }

        y += S(22);
        var left = new Rect(x, y, (cw * 0.56f) - S(10), S(140));
        WindowSkin.Label(new Rect(left.x, left.y, left.width, S(16)), Lang.T("偏差分布"), Font(11.5f), Text3);
        DrawHistogram(new Rect(left.x, left.y + S(24), left.width, S(108)), analysis);
        var cx = left.xMax + S(24);
        // 判定名同游戏里飘的字（GameJudgments.Text：太快、太慢各合并两档），没打中砖的单独一行
        var rows = new (Judgment Color, int Count)[]
        {
            (Judgment.VeryEarly, Count(analysis, Judgment.TooEarly) - analysis.GhostCount + Count(analysis, Judgment.VeryEarly)),
            (Judgment.EarlyPerfect, Count(analysis, Judgment.EarlyPerfect)),
            (Judgment.Perfect, Count(analysis, Judgment.Perfect)),
            (Judgment.LatePerfect, Count(analysis, Judgment.LatePerfect)),
            (Judgment.VeryLate, Count(analysis, Judgment.VeryLate) + Count(analysis, Judgment.TooLate)),
            (Judgment.Miss, Count(analysis, Judgment.Miss)),
        };
        var cy = y;
        foreach (var (judgment, n) in rows)
        {
            WindowSkin.Circle(new Vector2(cx + S(4), cy + S(8)), S(3.5f), GameJudgments.Color(judgment));
            WindowSkin.Label(new Rect(cx + S(14), cy, S(120), S(16)), GameJudgments.Text(judgment), Font(12), Text2);
            WindowSkin.Label(new Rect(cx, cy, r.xMax - S(26) - cx, S(16)), Math.Max(0, n).ToString(CultureInfo.InvariantCulture), Font(12), Text1, WindowSkin.Face.Display, true, TextAnchor.MiddleRight);
            cy += S(19);
        }

        WindowSkin.Stroke(new Rect(cx + S(0.5f), cy + S(4.5f), S(7), S(7)), Color.white, S(1.4f), S(3.5f));
        WindowSkin.Label(new Rect(cx + S(14), cy, S(120), S(16)), Lang.T("未命中砖"), Font(12), Text2);
        WindowSkin.Label(new Rect(cx, cy, r.xMax - S(26) - cx, S(16)), analysis.GhostCount.ToString(CultureInfo.InvariantCulture), Font(12), Text1, WindowSkin.Face.Display, true, TextAnchor.MiddleRight);

        // 按钮：退出回放、从死亡前 10 秒重看（死了才有）、从头重看
        var by = r.yMax - S(22) - S(38);
        var bx = r.xMax - S(26);
        bx = SummaryButton(bx, by, Lang.T("从头重看"), true, () => ReplayPlayer.SeekTo(0));
        if (died)
        {
            bx = SummaryButton(bx - S(8), by, Lang.T("从死亡前 10 秒重看"), false, () => ReplayPlayer.SeekTo(recording.EndT - 10));
        }

        SummaryButton(bx - S(8), by, Lang.T("退出回放"), false, ReplayPlayer.Exit);
        _cardShield?.Cover(r);
    }

    private static int Count(ReplayAnalysis analysis, Judgment judgment) => analysis.Counts.TryGetValue(judgment, out var n) ? n : 0;

    /// <summary>右对齐画一个按钮，返回它的左边缘。</summary>
    private float SummaryButton(float right, float y, string text, bool primary, Action action)
    {
        var w = WindowSkin.Measure(text, Font(13)).x + S(32);
        var r = new Rect(right - w, y, w, S(38));
        if (primary)
        {
            WindowSkin.Glow(new Rect(r.x - S(8), r.y - S(4), r.width + S(16), r.height + S(12)), new Color(Accent.r, Accent.g, Accent.b, 0.35f));
            WindowSkin.Fill(r, Hover(r) ? Accent2 : Accent, S(11));
        }
        else
        {
            WindowSkin.Fill(r, Hover(r) ? Tint2 : Tint, S(11));
        }

        WindowSkin.Label(r, text, Font(13), primary ? new Color(0.1f, 0.05f, 0.01f) : Text1, bold: primary, anchor: TextAnchor.MiddleCenter);
        if (Clicked(r))
        {
            action();
        }

        return r.x;
    }
}
