using System;

namespace RhythmHint.Core;

/// <summary>
/// 回放的时间换算。游戏开着异步输入时，每次按键带一个系统时间戳（100 纳秒一格），判定用的偏差秒数是
/// (tick − offsetTick) / 1e7 − (下一块砖 entryTime / pitch + dspTimeSongPosZero + 输入偏移)
/// （反编译 scrPlanet.SwitchChosen 核实）。录制时把时间戳换成「歌曲时间」（和砖块 entryTime 同一时间轴、不随倍速变），
/// 回放时再按当时的 offsetTick、起点、输入偏移和 pitch 换回时间戳，这样回放和玩家现在的输入偏移、倍速无关。
/// </summary>
public static class ReplayTiming
{
    public const long TicksPerSecond = 10_000_000;

    /// <summary>按键时间戳 → 歌曲时间（秒）。</summary>
    public static double SongTime(long tick, long offsetTick, double songPosZero, double calibration, double pitch) =>
        ((tick - offsetTick) / (double)TicksPerSecond - songPosZero - calibration) * pitch;

    /// <summary>歌曲时间（秒）→ 当前时间轴上的按键时间戳。</summary>
    public static long Tick(double songTime, long offsetTick, double songPosZero, double calibration, double pitch) =>
        offsetTick + (long)Math.Round((songTime / pitch + songPosZero + calibration) * TicksPerSecond);

    /// <summary>按下时刻相对砖块时刻的偏差（毫秒，真实时间，正值偏慢）。pitch 是录制时的歌曲速度。</summary>
    public static double OffsetMs(double songTime, double entryTime, double pitch) => (songTime - entryTime) / pitch * 1000.0;
}
