using UnityEngine;

namespace RhythmHint;

/// <summary>
/// 进游戏时右上角的加载提示（2026-12-09 用户：开局在右上角弹一个小提示说 Mod 正在加载，进游戏就预加载，
/// 加载完成后提示加载已完成，然后收回）。起因：面板第一次绘制要做的一次性工作（字体资源、纹理）原来落在第一次进关卡的开头，
/// 帧记录里那一帧画面板用了 1.5 秒，画面卡住、音乐照放。预加载做什么见 <see cref="Overlay"/> 的 WarmPanel。
/// 加载中左边一个转圈的图标，完成后换成对勾，停 <see cref="Hold"/> 秒再滑出屏幕。
/// </summary>
internal static class StartupToast
{
    private const float Hold = 1.5f;
    private const float Slide = 0.25f;

    private static float _shownAt = -1;
    private static float _doneAt = -1;

    /// <summary>提示已经滑进来停稳（出现 0.3 秒后）：预加载里卡一下的那步等它，先让玩家看到「正在加载」。</summary>
    public static bool Settled => _shownAt >= 0 && Time.unscaledTime - _shownAt > 0.3f;

    /// <summary>提示已经收回，之后不再画。</summary>
    public static bool Finished => _doneAt >= 0 && Time.unscaledTime - _doneAt > Hold + Slide;

    /// <summary>预加载做完了：换成「加载完成」，停一会儿后收回。</summary>
    public static void Done()
    {
        if (_doneAt < 0)
        {
            _doneAt = Time.unscaledTime;
        }
    }

    /// <summary>在 OnGUI 里每次调用，只在 Repaint 时画。</summary>
    public static void Draw()
    {
        if (!WindowSkin.Repaint || Finished)
        {
            return;
        }

        var now = Time.unscaledTime;
        if (_shownAt < 0)
        {
            _shownAt = now;
        }

        var done = _doneAt >= 0;
        var enter = Mathf.Clamp01((now - _shownAt) / Slide);
        var leave = done ? Mathf.Clamp01((now - _doneAt - Hold) / Slide) : 0;
        var shown = Ease(enter) * (1 - Ease(leave));
        if (shown <= 0)
        {
            return;
        }

        var k = Mathf.Max(0.75f, Screen.height / 1080f);
        var size = Mathf.RoundToInt(16 * k);
        var text = done ? Lang.T("全节奏提示加载完成") : Lang.T("全节奏提示正在加载");
        var icon = 20 * k;
        var padX = 14 * k;
        var gap = 10 * k;
        var w = padX + icon + gap + WindowSkin.Measure(text, size).x + padX;
        var h = 44 * k;
        var margin = 16 * k;
        // 从右边滑进来，收回时滑回右边
        var x = Screen.width - margin - w + ((1 - shown) * (w + margin));
        var r = new Rect(x, margin, w, h);

        var alpha = WindowSkin.Alpha;
        WindowSkin.Alpha = shown;
        try
        {
            WindowSkin.Shadow(r, 10 * k, 0.35f, 3 * k);
            WindowSkin.Fill(r, WindowSkin.Surface2, 10 * k);
            var center = new Vector2(r.x + padX + (icon / 2), r.center.y);
            if (done)
            {
                WindowSkin.Icon(center, icon, "check", WindowSkin.Ok);
            }
            else
            {
                WindowSkin.Icon(center, icon, "refresh", WindowSkin.Text2, -(now - _shownAt) * 360f); // 每秒转一圈
            }

            var label = new Rect(r.x + padX + icon + gap, r.y, w - padX - icon - gap - padX, h);
            WindowSkin.Label(label, text, size, WindowSkin.Text);
        }
        finally
        {
            WindowSkin.Alpha = alpha;
        }
    }

    private static float Ease(float t) => 1 - ((1 - t) * (1 - t) * (1 - t));
}
