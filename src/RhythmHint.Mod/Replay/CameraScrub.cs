using System;
using System.Reflection;
using DG.Tweening;
using UnityEngine;

namespace RhythmHint;

/// <summary>
/// 回放从中途重开时，把开局前的镜头事件快进到开局时刻（替代游戏的 <c>ffxCameraPlus.ScrubToTime</c>，补丁见 <see cref="ReplayPatches"/>）。
/// 游戏的镜头移动 X、移动 Y、旋转、缩放各只有一个所有镜头事件共用的动画；快进一个已经结束的事件时，游戏把四个共用动画都直接走完，
/// 快进一个还没结束的事件时，把四个都拨到这个事件的进度上。别的事件还没走完的长移动就跟着跳到终点或拨错位置
/// （2026-12-14 用户：linear ring - deleted 从第 346 块重开，第 317 块起 92、96 拍的镜头移动被第 319 块 4 拍的缩放走完，镜头停在三十多个单位外，轨道看不见）。
/// 这里只快进这个事件自己开的动画：和正常游玩时一个事件只打断自己用到的那几项一致。其余（视觉效果档位、跟随星球时最后对准星球）照游戏原样。
/// </summary>
internal static class CameraScrub
{
    private static readonly FieldInfo?[] Shared = new FieldInfo?[4];

    /// <summary>找共用动画的四个字段；缺了（游戏改名）就不装补丁，从中途开局时镜头照游戏原样。</summary>
    public static MethodBase Target()
    {
        var names = new[] { "moveXTween", "moveYTween", "rotationTween", "zoomTween" };
        for (var i = 0; i < names.Length; i++)
        {
            var field = typeof(ffxCameraPlus).GetField(names[i], BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
            Shared[i] = field != null && field.FieldType == typeof(Tween) ? field : throw new MissingFieldException("ffxCameraPlus", names[i]);
        }

        return typeof(ffxCameraPlus).GetMethod("ScrubToTime", new[] { typeof(float) }) ?? throw new MissingMethodException("ffxCameraPlus.ScrubToTime");
    }

    /// <summary>回放中自己快进、跳过游戏的（返回 false）；不在回放里时照游戏原样。</summary>
    public static bool Run(ffxCameraPlus fx, float t)
    {
        if (!ReplayPlayer.Active)
        {
            return true;
        }

        var effects = ADOBase.controller.visualEffects;
        if ((!fx.dontDisable && effects == VisualEffects.Minimum) || (fx.disableIfMaxFx && effects == VisualEffects.Full))
        {
            fx.triggered = true;
            return false;
        }

        if (t < fx.startTime)
        {
            return false;
        }

        var follow = fx.movementTypeUsed ? fx.movementType == CamMovementType.Player : fx.cam.lastUsedMovementType == CamMovementType.Player;
        var end = fx.startTime + fx.duration;
        var before = Read();
        fx.StartEffect();
        fx.triggered = true;
        var after = Read();
        var done = t >= end || Mathf.Approximately(t, (float)end) || ADOBase.currentLevel == "XO-X";
        var elapsed = ((t - (float)fx.startTime) / fx.cond.song.pitch) - scrConductor.calibration_i;
        for (var i = 0; i < after.Length; i++)
        {
            var tween = after[i];
            if (tween == null || ReferenceEquals(tween, before[i]))
            {
                continue; // 不是这个事件开的：别的事件的移动、旋转、缩放不碰
            }

            if (done)
            {
                tween.Kill(complete: true);
                continue;
            }

            if (tween.active)
            {
                tween.Goto(elapsed, andPlay: true);
            }

            if (!Mathf.Approximately(elapsed, 0f))
            {
                fx.vfx.pausedTweens.Add(tween); // 同游戏：开局倒计时期间停着，开始时一起放
            }
        }

        if (t > end && follow)
        {
            fx.cam.ViewObjectInstant(fx.cam.furthestPlanet.transform);
        }

        return false;
    }

    private static Tween?[] Read()
    {
        var tweens = new Tween?[Shared.Length];
        for (var i = 0; i < Shared.Length; i++)
        {
            tweens[i] = Shared[i]?.GetValue(null) as Tween;
        }

        return tweens;
    }
}
