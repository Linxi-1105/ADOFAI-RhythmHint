using UnityEngine;

namespace RhythmHint;

/// <summary>
/// 下落面板的柔光（试验，2026-12-14 外观升级第三批）。用户定：打歌时的提示维持 2.0.0 的样子，只试柔光，
/// 「进游戏后看一下，如果不合适就改成 2.0.0 的样式」。所以柔光全在这一处：判定线上下一道很淡的光带，命中的按键框周围一团这一下颜色的光，
/// 快到判定线（0.12 秒以内）的音符底下一团渐亮的光。三种音符样式都画，画在判定线、按键框和音符底下。
/// 撤掉：把 <see cref="Enabled"/> 改成 false（LaneView 里只有一行调用），面板就回到 2.0.0 的样子。
/// </summary>
internal static class HintGlow
{
    /// <summary>柔光开关：不合适时改成 false 撤掉。</summary>
    public const bool Enabled = true;

    private const float FlashSeconds = 0.22f;
    private const float NearSeconds = 0.12f;

    public static void Draw(OverlayFrame f, OverlayLayout l, float hitY, float speed)
    {
        if (!Enabled || !WindowSkin.Repaint)
        {
            return;
        }

        // 判定线上下的光带：中间最亮、往两边淡出
        var band = 16 * l.Scale;
        var line = new Rect(l.Padding, hitY - band, l.LaneWidth * l.Keys, band);
        Painter.FadeUp(line, Color.white.WithAlpha(0.06f));
        Painter.FadeDown(new Rect(line.x, hitY, line.width, band), Color.white.WithAlpha(0.06f));

        // 命中：按键框周围一团这一下颜色的光，0.22 秒淡完
        foreach (var kv in f.Flash)
        {
            var a = 1f - ((Time.unscaledTime - kv.Value.Time) / FlashSeconds);
            if (a > 0 && kv.Key < l.Keys)
            {
                Painter.Glow(new Vector2(l.LaneX(kv.Key) + (l.LaneWidth / 2), hitY), l.LaneWidth * 0.95f, kv.Value.Color.WithAlpha(0.5f * a));
            }
        }

        // 快到判定线的音符：底下一团光，越近越亮
        for (var i = f.NextNote; i < f.Notes.Count; i++)
        {
            var dt = ReplayLaneGhosts.TimeTo(f, i);
            if (dt > NearSeconds)
            {
                break;
            }

            if (dt < 0)
            {
                continue;
            }

            var note = f.Notes[i];
            var a = 1f - (float)(dt / NearSeconds);
            foreach (var kv in note.Lanes)
            {
                if (kv.Key >= l.Keys)
                {
                    continue;
                }

                var y = hitY - (float)(ReplayLaneGhosts.TimeTo(f, i, kv.Key) * speed);
                Painter.Glow(new Vector2(l.LaneX(kv.Key) + (l.LaneWidth / 2), y), l.LaneWidth * 0.6f, Painter.NoteColor(note).WithAlpha(0.3f * a));
            }
        }
    }
}
