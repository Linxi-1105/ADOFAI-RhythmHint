using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using RhythmHint.Core;

namespace RhythmHint;

/// <summary>
/// 录制一局：按键（ProcessKeyInputs 补丁）、判定（SwitchChosen、AddHit 补丁）、死亡。
/// 平时录进新的回放；回放中录进 Replayed，播完和录制的逐下比对（验证版写进日志）。
/// </summary>
internal static class ReplayRecorder
{
    private static readonly List<(int Key, string Label, bool Down)> KeyBuffer = new();

    private static ReplayHit? _pending;

    private static int _pendingFloorBefore;

    private static int _lastDownIndex = -1;

    private static long _lastDownTick;

    /// <summary>正在录的这一局（平时）；回放中是 null。</summary>
    public static ReplayRecording? Current { get; private set; }

    /// <summary>回放中重演出来的判定。</summary>
    public static List<ReplayHit> Replayed { get; } = new();

    private static List<ReplayKey> ReplayedKeys { get; } = new();

    /// <summary>录到的最后一局（F7 播放它）。</summary>
    public static ReplayRecording? Last { get; private set; }

    // 开始录的局数、正在录的是第几局、Last 是第几局（见 LastIsLatestRun）
    private static int _runs;
    private static int _run;
    private static int _lastRun = -1;

    /// <summary>
    /// <see cref="Last"/> 就是最近开始的那一局。一下都没按就结束的一局不存，这时 Last 是更早的一局：
    /// 死亡画面的「观看这一局」不显示（2026-12-09 用户：死了，按钮上写的却是上一局的「已通关」）。
    /// </summary>
    public static bool LastIsLatestRun => Last != null && _lastRun == _runs;

    /// <summary>回放中算毫秒数用录制时的 pitch，才能和录制的直接比。</summary>
    private static double MsPitch => ReplayPlayer.Active && ReplayPlayer.Recording != null ? ReplayPlayer.Recording.Pitch : Current?.Pitch ?? 1;

    private static bool Recording => Current != null || ReplayPlayer.Active;

    public static void Begin(ReplayRecording recording)
    {
        _run = ++_runs;
        Current = recording;
        _pending = null;
        _lastDownIndex = -1;
    }

    public static void BeginReplaySegment()
    {
        Current = null;
        Replayed.Clear();
        ReplayedKeys.Clear();
        _pending = null;
        _lastDownIndex = -1;
    }

    public static void OnKeyInputs(long eventTick)
    {
        if (!Recording || ReplayApi.Paused())
        {
            return;
        }

        KeyBuffer.Clear();
        ReplayApi.ReadKeyMasks(KeyBuffer);
        if (KeyBuffer.Count == 0)
        {
            return;
        }

        var tick = eventTick != 0 ? eventTick : ReplayApi.FrameTick();
        var (offset, zero, calibration, pitch) = ReplayApi.Clock();
        var t = ReplayTiming.SongTime(tick, offset, zero, calibration, pitch);
        var keys = Current?.Keys ?? ReplayedKeys;
        foreach (var (key, label, down) in KeyBuffer)
        {
            if (down)
            {
                _lastDownIndex = keys.Count;
                _lastDownTick = tick;
            }

            keys.Add(new ReplayKey { T = t, Down = down, Key = key, Label = label });
        }
    }

    public static void BeginHit(scrPlanet planet, long? hitTick)
    {
        if (!Recording)
        {
            return;
        }

        var floor = planet.currfloor;
        if (floor == null)
        {
            return;
        }

        var (offset, zero, calibration, pitch) = ReplayApi.Clock();
        var t = hitTick is long tick ? ReplayTiming.SongTime(tick, offset, zero, calibration, pitch) : ReplayApi.SongPosition();
        var next = floor.nextfloor;
        var ms = next != null ? ReplayTiming.OffsetMs(t, next.entryTime, MsPitch) : 0;
        _pendingFloorBefore = floor.seqID;
        ReplayPlayer.BeginJudging(hitTick, floor.seqID + 1, ms);
        _pending = new ReplayHit
        {
            Floor = floor.seqID + 1,
            T = t,
            Ms = ms,
            KeyIndex = hitTick is long ht && ht == _lastDownTick ? _lastDownIndex : -1,
        };
    }

    public static void OnMargin(string margin)
    {
        if (_pending != null && _pending.Margin.Length == 0)
        {
            _pending.Margin = margin;
        }
    }

    public static void EndHit(scrPlanet moved)
    {
        ReplayPlayer.EndJudging();
        var hit = _pending;
        _pending = null;
        if (hit == null)
        {
            return;
        }

        hit.Advanced = moved != null && moved.currfloor != null && moved.currfloor.seqID > _pendingFloorBefore;
        (Current?.Hits ?? Replayed).Add(hit);
    }

    public static void OnDied(bool overload, bool multipress)
    {
        if (Current != null)
        {
            Current.Result = overload ? "died-overload" : multipress ? "died-multipress" : "died";
        }
    }

    /// <summary>这一局结束（死亡、通关、重开、离开关卡）：有判定就存文件，记为最后一局。</summary>
    public static void Finish(string result, int endFloor)
    {
        var recording = Current;
        Current = null;
        if (recording == null || recording.Hits.Count == 0)
        {
            return;
        }

        if (recording.Result.Length == 0 || result != "died")
        {
            recording.Result = result;
        }

        recording.EndFloor = endFloor;
        var (endT, floorCount, accuracy, songLength) = ReplayApi.EndInfo();
        recording.EndT = endT;
        recording.FloorCount = floorCount;
        recording.Accuracy = result == "quit" ? 0 : accuracy;
        recording.SongLength = songLength;
        Last = recording;
        _lastRun = _run;
        if (!Main.Settings.AutoSaveReplays)
        {
            Main.Mod.Logger.Log($"回放：自动保存已关闭，这一局只留在内存里（{recording.Result}，第 {recording.StartFloor}–{endFloor} 块）");
            return;
        }

        // 写文件、清理旧回放放到后台（2026-12-13 用户：打完歌时卡一下）。这一局已经记成 Last，
        // 结算画面的「观看这一局」和快捷键直接用内存里的，不等文件写完；结束后没人再改它，后台读是安全的
        var folder = ReplayFolder;
        var path = Path.Combine(folder, ReplayLibrary.FileName(recording));
        var keepPerLevel = Main.Settings.ReplaysPerLevel;
        BackgroundWork.Run(() => Save(recording, folder, path, keepPerLevel));
    }

    /// <summary>在后台队列上保存一局并清理这一关更早的回放。</summary>
    private static void Save(ReplayRecording recording, string folder, string path, int keepPerLevel)
    {
        try
        {
            recording.Save(path);
            BackgroundWork.Log($"回放：已保存 {path}（{recording.Keys.Count} 个按键事件，{recording.Hits.Count} 次判定，{recording.Result}，第 {recording.StartFloor}–{recording.EndFloor} 块）");
            var pruned = ReplayLibrary.Prune(folder, recording.LevelPath, keepPerLevel);
            if (pruned > 0)
            {
                BackgroundWork.Log($"回放：这一关只留最近 {keepPerLevel} 局（保留的另算），删掉了 {pruned} 个更早的回放");
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            BackgroundWork.Warn($"回放：保存失败（{ex.Message}），这一局只留在内存里");
        }
    }

    public static string ReplayFolder => ReplayLibrary.DefaultFolder;

    /// <summary>打开回放文件夹（没有就先建）。</summary>
    public static void OpenFolder()
    {
        var folder = Path.GetFullPath(ReplayFolder);
        try
        {
            Directory.CreateDirectory(folder);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Main.Mod.Logger.Warning($"回放：建不了回放文件夹 {folder}（{ex.Message}）");
            return;
        }

        Browser.Shell(folder, new Uri(folder).AbsoluteUri);
    }

    /// <summary>重演的按键时间和录制的差多少（验证用：同一个按键换算两次，理论上只差时间戳的取整）。</summary>
    public static double MaxKeyTimeError(ReplayRecording recording, int firstKey)
    {
        var max = 0.0;
        var n = Math.Min(ReplayedKeys.Count, recording.Keys.Count - firstKey);
        for (var i = 0; i < n; i++)
        {
            max = Math.Max(max, Math.Abs(ReplayedKeys[i].T - recording.Keys[firstKey + i].T));
        }

        return max * 1000.0;
    }

    public static int ReplayedKeyCount => ReplayedKeys.Count;

    public static int AdvancedCount(IEnumerable<ReplayHit> hits) => hits.Count(h => h.Advanced);
}
