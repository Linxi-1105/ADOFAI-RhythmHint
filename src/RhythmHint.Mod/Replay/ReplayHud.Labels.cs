using System;
using RhythmHint.Core;
using UnityEngine;

namespace RhythmHint;

/// <summary>
/// 不开下落面板的玩家：每打一下，在被打的砖旁标毫秒数（深色小圆角标签，左边一粒判定色圆点），播放时约 1.5 秒淡出，
/// 暂停时最近 6 下一直留着、下面多一行键名，当前这一下加白色描边。标在砖的下方，避开游戏写在星球上方的判定字；
/// 伪双押的第二块往下再错开一格。没打中砖的按键标在星球旁，写「未命中」。
/// 开着下落面板时不画（面板判定线旁已经标了，见 <see cref="ReplayLaneMarks"/>）。
/// </summary>
internal sealed partial class ReplayHud
{
    private bool _labelsBroken;

    private void DrawTileLabels(ReplayAnalysis analysis, double now)
    {
        if (_labelsBroken || Main.Settings.ShowLanes || ReplayPlayer.Busy)
        {
            return;
        }

        try
        {
            if (!TileProjector.TryCreate(out var projector))
            {
                return;
            }

            var paused = ReplayPlayer.Paused || ReplayPlayer.Ended;
            var last = analysis.LastAt(now);
            var shown = 0;
            var ghostSlot = 0;
            for (var i = last; i >= 0 && shown < 6; i--)
            {
                var press = analysis.Presses[i];
                var age = now - press.T;
                if (age > (paused ? 6 : 1.5))
                {
                    break;
                }

                var floor = press.Ghost ? ReplayApi.CurrentFloor() : press.Floor;
                if (ReplayApi.FloorPosition(floor) is not Vector3 world || !projector.TryProject(world, out var gui, out var unit))
                {
                    continue;
                }

                var alpha = paused ? Mathf.Max(0.35f, 1 - (shown * 0.1f)) : Mathf.Clamp01(age < 0.06 ? (float)age / 0.06f : age > 1 ? 1 - ((float)age - 1) / 0.5f : 1);
                var stack = press.Ghost ? ghostSlot++ : 0;
                var position = press.Ghost
                    ? new Vector2(gui.x + (unit * 1.3f), gui.y - (unit * 0.2f) + (stack * S(40)))
                    : new Vector2(gui.x, gui.y + (unit * 0.85f) + (IsSecondOfChord(analysis, i) ? S(24) : 0));
                DrawLabel(position, press, alpha, paused, paused && i == last);
                shown++;
            }
        }
        catch (Exception ex) when (ex is TypeLoadException or MissingMemberException)
        {
            _labelsBroken = true;
            Main.Mod.Logger.Warning($"回放：读游戏摄像机的接口缺失（{ex.Message}），这次运行不在砖旁标毫秒数");
        }
    }

    /// <summary>伪双押的第二块砖（和前一下几乎同时、打的是下一块砖）：标签往下错开一格。</summary>
    private static bool IsSecondOfChord(ReplayAnalysis analysis, int index) =>
        index > 0 && analysis.Presses[index].Advanced && analysis.Presses[index - 1].Advanced
        && analysis.Presses[index].T - analysis.Presses[index - 1].T < 0.045
        && analysis.Presses[index].Floor == analysis.Presses[index - 1].Floor + 1;

    private void DrawLabel(Vector2 center, ReplayPress press, float alpha, bool withKey, bool selected)
    {
        var color = GameJudgments.Color(press.Judgment);
        var value = press.Judgment == Judgment.Miss ? GameJudgments.Text(press.Judgment) : Signed(press.Ms, 0);
        var size = Font(13);
        var valueWidth = WindowSkin.Measure(value, size, WindowSkin.Face.Display, true).x;
        var sub = press.Ghost ? Lang.T("未命中 {0}", press.Key) : press.Key;
        var subSize = Font(10.5f);
        var subWidth = withKey ? WindowSkin.Measure(sub, subSize).x : 0;
        var w = Mathf.Max(valueWidth + S(24), subWidth + S(16));
        var h = withKey ? S(36) : S(22);
        var r = new Rect(center.x - (w / 2), center.y - S(11), w, h);
        var saved = WindowSkin.Alpha;
        WindowSkin.Alpha = alpha;
        WindowSkin.Shadow(r, S(8), 0.45f, S(2));
        WindowSkin.Fill(r, new Color(14 / 255f, 15 / 255f, 18 / 255f, 0.86f), S(7));
        if (selected)
        {
            WindowSkin.Stroke(new Rect(r.x - S(1), r.y - S(1), r.width + S(2), r.height + S(2)), new Color(1, 1, 1, 0.9f), S(1.5f), S(8));
        }

        WindowSkin.Circle(new Vector2(r.x + S(9.5f), r.y + S(11)), S(2.6f), color);
        WindowSkin.Label(new Rect(r.x + S(16), r.y, valueWidth + S(4), S(22)), value, size, color, WindowSkin.Face.Display, true);
        if (withKey && sub.Length > 0)
        {
            WindowSkin.Label(new Rect(r.x, r.y + S(18), r.width, S(16)), sub, subSize, new Color(1, 1, 1, 0.62f), anchor: TextAnchor.MiddleCenter);
        }

        WindowSkin.Alpha = saved;
    }
}
