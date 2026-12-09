using System;
using System.Diagnostics;
using RhythmHint.Core;

namespace RhythmHint;

/// <summary>
/// 重演：让游戏重开这一关，每帧在游戏取按键之前，扔掉玩家的真实按键、把到点的录制按键放进异步输入队列。
/// 星球、长按、死亡由游戏自己算；判定按录制结果钉住（倍速不是 1× 时游戏的判定窗口会变）。
/// 跳转和换倍速都是「从附近的砖重开」：游戏不支持在一关中途换位置或换速度。
/// </summary>
internal static class ReplayPlayer
{
    /// <summary>控制栏上的倍速档位（第四版原型）。</summary>
    public static readonly float[] Speeds = { 0.25f, 0.5f, 0.75f, 1f, 1.5f, 2f };

    private static readonly Stopwatch RestartWatch = new();

    private static ReplayExpectations? _expectations;

    private static int _cursor;

    private static int _firstKey;

    private static int _fromFloor;

    private static int _savedCheckpoint;

    private static float _savedNextSpeed;

    private static bool _waitingForStart;

    private static bool _startPressed;

    private static string _state = string.Empty;

    /// <summary>
    /// 重开后游戏停在「按任意键开始」（scrController.WaitForStartCo 一直等 AnyValidInputWasTriggered）。回放里玩家的按键都被扔掉、
    /// 这个方法也被补丁压成 false，所以由回放替玩家按这一下（每次重开一次），游戏才会接着倒计时、开始重演（2026-12-09 实测卡在这里）。
    /// </summary>
    public static bool StartPressDue => Active && _waitingForStart && !_startPressed && _state == "Start";

    public static void ConsumeStartPress() => _startPressed = true;

    private static int _forcedCount;

    private static int _forcedChanged;

    public static bool Active { get; private set; }

    public static ReplayRecording? Recording { get; private set; }

    public static ReplayAnalysis? Analysis { get; private set; }

    public static float Speed { get; private set; } = 1f;

    /// <summary>正在重开（跳转、换倍速），画面在擦黑。</summary>
    public static bool Busy => Active && _waitingForStart;

    /// <summary>播到录制的结尾（死亡、通关、退出的地方）了。</summary>
    public static bool Ended { get; private set; }

    /// <summary>回放中暂停时不弹游戏的暂停菜单。</summary>
    public static bool SuppressPauseMenu => Active;

    /// <summary>回放中倍速不是录制时的速度时，过载条不涨。</summary>
    public static bool SuppressOverload => Active && Recording != null && Math.Abs(Speed - Recording.Speed) > 1e-3;

    /// <summary>游戏正在判定注入的这一下时，录制里这一下的判定名字；其余时候 null。</summary>
    public static string? ForcedMargin { get; private set; }

    /// <summary>倍速不能用时（倍速相关补丁没装上）只能原速。</summary>
    public static bool SpeedAvailable => ReplayPatches.ForceReady;

    /// <summary>这次重开是为了换倍速（顶部显示「正在切换到 0.5×」，否则显示「正在跳转到 1:23.4」）。</summary>
    public static bool PendingSpeedChange { get; private set; }

    /// <summary>跳转、重开前的歌曲时间（画面擦黑时进度条停在这里）。</summary>
    public static double PendingTime { get; private set; }

    public static void Start(ReplayRecording recording)
    {
        if (!Active)
        {
            (_savedCheckpoint, _savedNextSpeed, _) = ReplayApi.SpeedState();
        }

        Recording = recording;
        Analysis = new ReplayAnalysis(recording);
        Active = true;
        Speed = (float)recording.Speed;
        Main.Mod.Logger.Log($"回放：开始（{recording.Title}，{recording.Hits.Count} 次判定，第 {recording.StartFloor}–{recording.EndFloor} 块，{recording.Result}）");
        RestartAt(recording.StartFloor, recording.Hits.Count > 0 ? recording.Hits[0].T : 0, RestartReason.Start);
    }

    /// <summary>跳到某个歌曲时间：从它之前最后一块被打到的砖重开（游戏会先放几拍预备）。</summary>
    public static void SeekTo(double songTime)
    {
        if (!Active || Recording == null)
        {
            return;
        }

        var target = Math.Max(0, Math.Min(songTime, Recording.EndT));
        RestartAt(ReplayPlan.SeekFloor(Recording, target), target, RestartReason.Seek);
    }

    public static void SetSpeed(float speed)
    {
        if (!Active || Recording == null || Math.Abs(speed - Speed) < 1e-3 || (!SpeedAvailable && Math.Abs(speed - Recording.Speed) > 1e-3))
        {
            return;
        }

        Speed = speed;
        var now = Now;
        RestartAt(ReplayPlan.SeekFloor(Recording, now), now, RestartReason.Speed);
    }

    /// <summary>
    /// 回放现在播到的歌曲时间。正在重开（擦黑、等开始）时游戏的歌曲进度还是旧的或乱的，用要跳去的时间
    /// （2026-12-09 日志：卡在开始前时点倍速，按游戏的进度从第 1132 块重开了）；播完时是这一局结束的时间。
    /// </summary>
    public static double Now => !Active || Recording == null ? ReplayApi.SongPosition() : Busy ? PendingTime : Ended ? Recording.EndT : ReplayApi.SongPosition();

    /// <summary>游戏暂停着（回放中暂停复用游戏自己的暂停；玩家按 Esc 暂停也算）。</summary>
    public static bool Paused => Active && ReplayApi.Paused();

    public static void TogglePause()
    {
        if (!Active || _waitingForStart || Ended)
        {
            return;
        }

        if (ReplayApi.State() != "PlayerControl" && !ReplayApi.Paused())
        {
            return;
        }

        ReplayApi.TogglePause();
    }

    /// <summary>暂停时逐下：往后是接着播到下一下再停住（不用重开）；往前要从附近的砖重开，停在上一下。</summary>
    public static void Step(int direction)
    {
        if (!Active || Analysis == null || _waitingForStart)
        {
            return;
        }

        var now = Now;
        var current = Analysis.LastAt(now);
        if (direction > 0)
        {
            var next = current + 1;
            if (next >= Analysis.Presses.Count || Ended)
            {
                return;
            }

            _stepTarget = Analysis.Presses[next].T;
            if (ReplayApi.Paused())
            {
                ReplayApi.TogglePause();
            }
        }
        else if (current > 0)
        {
            var target = Analysis.Presses[current - 1].T;
            SeekTo(target);
            _stepTarget = target; // 重开后播到上一下停住（RestartAt 会清掉之前的停点）
        }
    }

    private static double? _stepTarget;

    /// <summary>退出回放：还原倍速和检查点，从原来的位置重开这一关，可以接着打。</summary>
    public static void Exit()
    {
        if (!Active)
        {
            return;
        }

        var checkpoint = _savedCheckpoint;
        var speed = _savedNextSpeed;
        Stop();
        ReplayApi.Restart(checkpoint, speed);
    }

    private static void RestartAt(int floor, double songTime, RestartReason reason)
    {
        if (ReplayApi.Paused())
        {
            ReplayApi.TogglePause();
        }

        _fromFloor = floor;
        _firstKey = ReplayPlan.FirstKeyFrom(Recording!, floor);
        _cursor = _firstKey;
        _expectations = new ReplayExpectations(Recording!);
        _waitingForStart = true;
        _startPressed = false;
        Ended = false;
        PendingTime = songTime;
        PendingSpeedChange = reason == RestartReason.Speed;
        _forcedCount = _forcedChanged = 0;
        _stepTarget = null;

        ReplayRecorder.BeginReplaySegment();
        RestartWatch.Restart();
        Main.Mod.Logger.Log($"回放：{(reason == RestartReason.Start ? "从头重演" : reason == RestartReason.Speed ? $"倍速改为 {Speed}×" : "跳转")}，从第 {floor} 块、{Speed}× 重开，从第 {_firstKey} 个按键事件注入");
        ReplayApi.Restart(floor, Speed);
    }

    /// <summary>每帧由 ReplayController 调：等重开完成；播到录制结尾时停住。</summary>
    public static void Tick(string state)
    {
        _state = state;
        if (!Active || Recording == null)
        {
            return;
        }

        if (_waitingForStart && state == "PlayerControl")
        {
            _waitingForStart = false;
            Main.Mod.Logger.Log($"回放：重开到可以操作用了 {RestartWatch.ElapsedMilliseconds} 毫秒（含擦黑和预备拍）");
        }

        if (_waitingForStart || Ended)
        {
            return;
        }

        if (_stepTarget is double stop && state == "PlayerControl" && !ReplayApi.Paused() && ReplayApi.SongPosition() >= stop)
        {
            _stepTarget = null;
            ReplayApi.TogglePause();
            return;
        }

        if (state is "Fail" or "Fail2" or "Won")
        {
            Finish(state);
        }
        else if (state == "PlayerControl" && !ReplayApi.Paused() && Recording.EndT > 0 && ReplayApi.SongPosition() > Recording.EndT + 0.3)
        {
            // 录制在这里结束（中途退出；或倍速下没死在原处）：停住，显示本局总结
            ReplayApi.TogglePause();
            Finish("end");
        }
    }

    private static void Finish(string state)
    {
        Ended = true;
        var recording = Recording!;
        var comparison = ReplayPlan.Compare(recording.Hits, ReplayRecorder.Replayed, _fromFloor);
        Main.Mod.Logger.Log($"回放：播到结尾（游戏 {state}；录制 {recording.Result}，第 {recording.EndFloor} 块；重演停在第 {ReplayApi.CurrentFloor()} 块），{Speed}×，"
            + $"注入 {_cursor - _firstKey} 个按键事件、游戏收到 {ReplayRecorder.ReplayedKeyCount} 个，按键时间最大差 {ReplayRecorder.MaxKeyTimeError(recording, _firstKey):0.####} 毫秒；"
            + $"按录制结果判定 {_forcedCount} 下，其中游戏自己会判得不同的 {_forcedChanged} 下；" + comparison.Describe());
    }

    /// <summary>补丁 UpdateInput 前置：回放中替换掉这一帧的按键。</summary>
    public static void Inject()
    {
        if (!Active || Recording == null)
        {
            return;
        }

        ReplayApi.DrainKeyQueue();
        if (_waitingForStart || Ended || ReplayApi.Paused() || ReplayApi.State() != "PlayerControl")
        {
            return;
        }

        var keys = Recording.Keys;
        var (offset, zero, calibration, pitch) = ReplayApi.Clock();
        var frame = ReplayApi.FrameTick();
        while (_cursor < keys.Count)
        {
            var key = keys[_cursor];
            var tick = ReplayTiming.Tick(key.T, offset, zero, calibration, pitch);
            if (tick > frame)
            {
                break;
            }

            ReplayApi.EnqueueKey(tick, key.Down, key.Key, key.Label);
            if (key.Down)
            {
                _expectations?.Injected(tick, _cursor);
            }

            _cursor++;
        }
    }

    /// <summary>SwitchChosen 开始时（回放中）：找出录制里这一下的判定，接下来游戏算判定时换成它。</summary>
    public static void BeginJudging(long? hitTick, int floor)
    {
        ForcedMargin = null;
        if (!Active || !SpeedAvailable || hitTick is not long tick || _expectations == null)
        {
            return;
        }

        ForcedMargin = _expectations.Take(tick, floor)?.Margin;
    }

    public static void EndJudging() => ForcedMargin = null;

    public static void NoteForced(bool changed)
    {
        _forcedCount++;
        if (changed)
        {
            _forcedChanged++;
        }
    }

    public static void Stop()
    {
        if (!Active)
        {
            return;
        }

        if (ReplayApi.Paused())
        {
            ReplayApi.TogglePause();
        }

        Active = false;
        Ended = false;
        ForcedMargin = null;
        _expectations = null;
        ReplayApi.RestoreSpeedState(_savedCheckpoint, _savedNextSpeed);
        Main.Mod.Logger.Log("回放：结束，倍速和检查点已还原");
    }
}

/// <summary>回放为什么重开：开始播放、跳转（拖进度条、逐下后退、跳到失误）、换倍速。</summary>
internal enum RestartReason
{
    Start,
    Seek,
    Speed,
}
