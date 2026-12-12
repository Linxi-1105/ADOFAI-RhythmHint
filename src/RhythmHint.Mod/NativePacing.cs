using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using RhythmHint.Core;
using UnityEngine;
using UnityEngine.LowLevel;

namespace RhythmHint;

/// <summary>仅查询刷新时间，不创建窗口或图层。全部图形都在 Unity 原有的 Repaint 中绘制。
/// 在 Unity 更新帧时间、读取输入前安排新帧，不在按键处理和绘制之间等待。</summary>
internal static class NativePacing
{
    // Windows SDK dwmapi.h，DWM_TIMING_INFO 按 1 字节对齐。只读前几个字段。
    [StructLayout(LayoutKind.Explicit, Size = 292)]
    private struct Timing
    {
        [FieldOffset(0)] public int Size;
        [FieldOffset(12)] public long RefreshPeriod;
        [FieldOffset(28)] public long VBlank;
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmGetCompositionTimingInfo(IntPtr hwnd, ref Timing timing);
    [DllImport("kernel32.dll")]
    private static extern bool QueryPerformanceCounter(out long tick);
    [DllImport("kernel32.dll")]
    private static extern bool QueryPerformanceFrequency(out long frequency);

    private static bool _installed, _active, _failed;
    private static long _frequency, _start, _nextQuery;
    private static double _period, _anchor, _drawCost;

    /// <summary>这一帧开头为对齐刷新等了多少秒（帧记录用）。</summary>
    internal static double LastWait { get; private set; }

    /// <summary>估算的「开帧到画完提示」要多少秒（帧记录用）。</summary>
    internal static double DrawCostEstimate => _drawCost;

    /// <summary>屏幕刷新周期（秒）；0 表示这一帧不对齐（帧记录用）。</summary>
    internal static double Period => _active ? _period : 0;

    public static void Update(bool active)
    {
        _active = active && !_failed && Application.platform == RuntimePlatform.WindowsPlayer &&
            Application.isFocused && QualitySettings.vSyncCount == 0 &&
            Screen.fullScreenMode != FullScreenMode.ExclusiveFullScreen;
        if (!_active)
        {
            _start = _nextQuery = 0;
            _drawCost = _period = 0;
            return;
        }

        if (_installed) { return; }
        try
        {
            if (!QueryPerformanceFrequency(out _frequency) || _frequency <= 0) { throw new NotSupportedException(); }
            var loop = PlayerLoop.GetCurrentPlayerLoop();
            var list = new List<PlayerLoopSystem>(loop.subSystemList);
            list.RemoveAll(x => x.type == typeof(NativePacing));
            list.Insert(0, new PlayerLoopSystem { type = typeof(NativePacing), updateDelegate = BeginFrame });
            loop.subSystemList = list.ToArray();
            PlayerLoop.SetPlayerLoop(loop);
            _installed = true;
        }
        catch (Exception ex) { Disable(ex); }
    }

    private static void Disable(Exception ex)
    {
        _failed = true;
        _active = false;
        Main.Mod.Logger.Log("无法读取刷新时刻，沿用游戏的帧间隔。" + ex.Message);
    }

    private static void ReadTiming(long now)
    {
        _nextQuery = now + _frequency / 4;
        _period = 0;
        var timing = new Timing { Size = Marshal.SizeOf<Timing>() };
        if (DwmGetCompositionTimingInfo(IntPtr.Zero, ref timing) != 0 || timing.RefreshPeriod <= 0) { return; }
        var hz = (double)_frequency / timing.RefreshPeriod;
        var screen = Screen.currentResolution.refreshRateRatio.value;
        if (hz < 119 || Math.Abs(hz - screen) > .01 * hz ||
            (Application.targetFrameRate > 0 && Application.targetFrameRate + 1 < hz)) { return; }
        _anchor = (double)timing.VBlank / _frequency;
        _period = 1 / hz;
    }

    private static void BeginFrame()
    {
        LastWait = 0;
        if (!_active) { return; }
        try
        {
            if (!QueryPerformanceCounter(out var now)) { return; }
            if (now >= _nextQuery)
            {
                ReadTiming(now);
                QueryPerformanceCounter(out now);
            }

            var delay = FrameCadence.Delay((double)now / _frequency, _anchor, _period, _drawCost);
            LastWait = delay;
            var end = now + (long)(delay * _frequency);
            while (now < end)
            {
                System.Threading.Thread.SpinWait(16);
                if (!QueryPerformanceCounter(out now)) { return; }
            }

            _start = now;
        }
        catch (Exception ex) { Disable(ex); }
    }

    public static void Drawn()
    {
        if (!_active || _start == 0 || !QueryPerformanceCounter(out var end)) { return; }
        var cost = (double)(end - _start) / _frequency;
        _start = 0;
        if (cost <= 0 || cost > .05) { _drawCost = 0; return; }
        _drawCost += (_drawCost == 0 ? 1 : .04) * (cost - _drawCost);
    }

    public static void Stop()
    {
        Update(false);
        if (!_installed) { return; }
        var loop = PlayerLoop.GetCurrentPlayerLoop();
        loop.subSystemList = Array.FindAll(loop.subSystemList, x => x.type != typeof(NativePacing));
        PlayerLoop.SetPlayerLoop(loop);
        _installed = false;
    }
}
