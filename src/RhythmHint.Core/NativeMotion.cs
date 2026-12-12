using System;

namespace RhythmHint.Core;

/// <summary>IMGUI 可以把目标矩形取整。把小数部分留给纹理坐标，中心仍落在原来的位置。</summary>
public readonly record struct SpriteAxis(int Start, double Shift)
{
    public static SpriteAxis Place(double center, int pixels)
    {
        var origin = center - pixels * .5;
        var start = (int)Math.Floor(origin + .5);
        return new SpriteAxis(start, origin - start);
    }
}

/// <summary>让 Unity 画完提示的时刻尽量落在两次刷新之间。给提交和显示留出约半帧。
/// 不改变谱面时间。已经迟到、负载过高或需要等太久时立即开帧。</summary>
public static class FrameCadence
{
    /// <summary>
    /// 这一帧要不要对齐屏幕刷新：开关开着、下落面板或太鼓条至少开一个、音符在动（关卡里没暂停，或设置页的演示在播）。
    /// 设置窗口开没开不管（2026-12-08 用户：F8 里有时出帧不稳，原来开着设置窗口就不对齐）。
    /// </summary>
    public static bool Wanted(bool enabled, bool anyPanel, bool levelShown, bool paused, bool demoRunning) =>
        enabled && anyPanel && ((levelShown && !paused) || demoRunning);

    /// <summary>
    /// 这一帧开头要等多少秒：不等的话画完提示的时刻赶得上哪次刷新，就只在那次刷新之前约 0.45 个周期还有空余时等到那里；
    /// 已经画得比这晚（但仍赶得上这次刷新）就不等。原来会等 1.8–2.5 ms 把它挪到下一次刷新去对齐，
    /// 每帧本来就很满时（2026-12-09 帧记录：300 Hz 下开帧到画完约 2.7 ms）这样等过的帧大多错过一次刷新，面板反而卡一下。
    /// </summary>
    public static double Delay(double now, double anchor, double period, double drawCost)
    {
        if (!(period > 0 && drawCost > 0 && drawCost < period) || Math.Abs(now - anchor) > .6) { return 0; }
        var finish = now - anchor + drawCost; // 不等的话画完提示的时刻（相对最近一次刷新的时间点）
        var refresh = Math.Ceiling(finish / period) * period; // 赶得上的那次刷新
        var delay = refresh - (.45 * period) - finish;
        return delay > 0 && delay <= Math.Min(.0025, .8 * period) ? delay : 0;
    }
}
