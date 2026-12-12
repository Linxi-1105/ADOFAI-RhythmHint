using System;

namespace RhythmHint.Core;

/// <summary>
/// 下落面板里判定线（音符到点、该按的位置）离面板底边多高，单位是屏幕像素、从面板底边往上量。
/// 横条：判定线在按键框上方，默认离底边 80 像素（按键框 64 加下面留的 16）。
/// 圆形、箭头：判定圈圆心、接收器中心，默认离底边一个判定圈半径（29，6K、8K 跟着轨道宽缩）再加 18。
/// 这几个数都是 1080p、缩放 1 时的像素，乘 scale（面板缩放）、unit（轨道里的东西跟着轨道宽缩）用。
/// <para>
/// 设置里的判定线位置（<see cref="Settings.JudgeLineRaise"/>，2.0.0 起，GitHub Issue #2 玩家：判定位置不能调）把判定线连同按键框、判定圈、
/// 接收器从默认位置往上抬面板高度的这么多比例；0 就是原来的位置，老设置文件读进来不变。
/// 存比例不存像素：换分辨率、换面板缩放、开关太鼓条后判定线还在面板里差不多的位置，最高也不会抬出面板。
/// </para>
/// </summary>
public static class JudgeLinePosition
{
    /// <summary>最多往上抬面板高度的一半：再高时音符从出现到判定的时间太短（抬满一半时，默认速度下只剩原来的一半左右）。</summary>
    public const float MaxRaise = 0.5f;

    /// <summary>横条：判定线到面板底边（按键框 64 加下面留的 16）。</summary>
    public const float BarGap = 80f;

    /// <summary>圆形、箭头：判定圈半径（接收器里的箭头和判定圈一样宽）。</summary>
    public const float CircleRadius = 29f;

    /// <summary>圆形、箭头：判定圈下沿到面板底边。</summary>
    public const float CircleGap = 18f;

    /// <summary>
    /// 夹到 0 到 <see cref="MaxRaise"/>；不是有限数时当 0（同 <see cref="Settings.Normalize"/> 换回默认值）。
    /// 设置读进来时已经修正过，这里再夹一次只是保证判定线怎么都不会画出面板。
    /// </summary>
    public static float ClampRaise(float raise) => float.IsNaN(raise) || float.IsInfinity(raise) ? 0 : Math.Max(0, Math.Min(MaxRaise, raise));

    /// <summary>横条的判定线离面板底边多高。</summary>
    /// <param name="panelHeight">下落面板高（像素）。</param>
    /// <param name="scale">1080p 时为 1，再乘面板缩放。</param>
    /// <param name="raise">设置里的 <see cref="Settings.JudgeLineRaise"/>。</param>
    public static float Bars(float panelHeight, float scale, float raise) => (BarGap * scale) + (ClampRaise(raise) * panelHeight);

    /// <summary>圆形的判定圈圆心、箭头的接收器中心离面板底边多高。</summary>
    /// <param name="unit">轨道里的东西的缩放：4K 时等于 scale，6K、8K 轨道窄、跟着缩。</param>
    public static float Round(float panelHeight, float scale, float unit, float raise) =>
        (CircleRadius * unit) + (CircleGap * scale) + (ClampRaise(raise) * panelHeight);
}
