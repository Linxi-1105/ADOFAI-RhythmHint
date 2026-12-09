using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using SkyHook;

namespace RhythmHint;

/// <summary>
/// 回放读写游戏用到的接口（2.0.0 起新用的，旧版游戏、游戏更新后可能缺）。照判定提示的规矩：游戏的类型只写在方法体里，
/// 每个方法不内联，缺了第一次调用时抛 TypeLoadException / MissingMemberException，由调用处接住、只关掉回放。
/// </summary>
internal static class ReplayApi
{
    private static readonly long EpochTicks = new DateTime(1970, 1, 1).Ticks;

    private static FieldInfo[]? _eventFields;

    /// <summary>自制关卡在正式游玩（不是关卡编辑器、不是选关）。验证版只支持这种。</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static bool InCustomGame() => ADOBase.isScnGame && ADOBase.customLevel != null && !ADOBase.isLevelEditor && scrController.instance != null;

    /// <summary>状态机的当前状态名（PlayerControl、Fail、Won 等）。</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static string State()
    {
        var controller = scrController.instance;
        var state = controller.stateMachine.GetState() is States s ? s : controller.currentState;
        return state.ToString();
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    public static bool Paused() => scrController.instance.paused;

    [MethodImpl(MethodImplOptions.NoInlining)]
    public static bool AsyncInputActive() => AsyncInputManager.isActive && Persistence.GetChosenAsynchronousInput();

    /// <summary>游戏设置里选了异步输入（不在关卡里时只能看设置，异步输入要进关卡后才真正开着）。</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static bool AsyncInputChosen() => Persistence.GetChosenAsynchronousInput();

    /// <summary>正在关卡编辑器里（这时换场景会丢掉没保存的改动，不从这里载入别的关卡）。</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static bool InLevelEditor() => ADOBase.isLevelEditor;

    /// <summary>
    /// 载入一个自制关卡（播回放库里别的关卡的回放用）：同自制关卡选关界面开始一关的做法（scrController.LoadCustomLevel，
    /// 擦黑后进 scnGame），先把速度试炼、练习模式、检查点清回原速从头。没有 scrController 的场景直接让 scrLoader 换场景。
    /// </summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static void LoadCustomLevel(string levelPath)
    {
        GCS.speedTrialMode = false;
        GCS.practiceMode = false;
        GCS.nextSpeedRun = 1f;
        GCS.checkpointNum = 0;
        GCS.customLevelIndex = 0;
        if (ADOBase.audioManager != null)
        {
            ADOBase.audioManager.StopLoadingMP3File();
        }

        var controller = scrController.instance;
        if (controller != null)
        {
            controller.LoadCustomLevel(levelPath);
            return;
        }

        GCS.sceneToLoad = "scnGame";
        GCS.customLevelPaths = new[] { levelPath };
        ADOBase.loader.LoadSceneWithTransition(WipeDirection.StartsFromRight);
    }

    /// <summary>这一关的砖块都已生成（刚载入的关卡可以开始重演了）。</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static bool LevelReady() => ADOBase.lm != null && ADOBase.lm.listFloors != null && ADOBase.lm.listFloors.Count > 1;

    /// <summary>换算时间戳要用的四个量：offsetTick、dspTimeSongPosZero、输入偏移（秒）、歌曲 pitch。</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static (long Offset, double Zero, double Calibration, double Pitch) Clock()
    {
        var conductor = scrConductor.instance;
        return (AsyncInputManager.offsetTick, conductor.dspTimeSongPosZero, scrConductor.calibration_i, conductor.song.pitch);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    public static long FrameTick() => AsyncInputManager.currFrameTick;

    /// <summary>歌曲进度（和砖块 entryTime 同一时间轴，已扣输入偏移）。</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static double SongPosition() => scrConductor.instance.songposition_minusi;

    /// <summary>这一时刻按下、松开的键（ProcessKeyInputs 开头读）。</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static void ReadKeyMasks(List<(int Key, string Label, bool Down)> into)
    {
        foreach (var key in AsyncInputManager.keyDownMask)
        {
            into.Add((key.key, key.label.ToString(), true));
        }

        foreach (var key in AsyncInputManager.keyUpMask)
        {
            into.Add((key.key, key.label.ToString(), false));
        }
    }

    /// <summary>扔掉玩家这一帧的真实按键（回放中）。</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static int DrainKeyQueue()
    {
        var count = 0;
        while (AsyncInputManager.keyQueue.TryDequeue(out _))
        {
            count++;
        }

        return count;
    }

    /// <summary>把一个录下的按键按指定时间戳放进游戏的异步输入队列，游戏照常处理。</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static void EnqueueKey(long tick, bool down, int key, string label)
    {
        // SkyHookEvent 是只读结构体、没有公开构造函数：装箱后用反射写字段再拆箱
        var fields = _eventFields ??= new[]
        {
            typeof(SkyHookEvent).GetField("TimeSec"),
            typeof(SkyHookEvent).GetField("TimeSubsecNano"),
            typeof(SkyHookEvent).GetField("Type"),
            typeof(SkyHookEvent).GetField("Label"),
            typeof(SkyHookEvent).GetField("Key"),
        };
        var relative = tick - EpochTicks;
        object boxed = default(SkyHookEvent);
        fields[0].SetValue(boxed, relative / ReplayTimingTicks);
        fields[1].SetValue(boxed, (uint)(relative % ReplayTimingTicks * 100));
        fields[2].SetValue(boxed, down ? SkyHook.EventType.KeyPressed : SkyHook.EventType.KeyReleased);
        fields[3].SetValue(boxed, Enum.TryParse<KeyLabel>(label, out var parsed) ? parsed : KeyLabel.Unknown);
        fields[4].SetValue(boxed, (ushort)key);
        AsyncInputManager.keyQueue.Enqueue((SkyHookEvent)boxed);
    }

    private const long ReplayTimingTicks = 10_000_000;

    /// <summary>从第 floor 块砖、按 speed 倍速重开这一关（游戏死后按键重开走的同一条路：擦黑、重置场景、从检查点开始）。</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static void Restart(int floor, float speed)
    {
        GCS.checkpointNum = floor;
        GCS.nextSpeedRun = speed;
        var controller = scrController.instance;
        controller.StartCoroutine(controller.ResetCustomLevel());
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    public static (int Checkpoint, float NextSpeed, float CurrentSpeed) SpeedState() => (GCS.checkpointNum, GCS.nextSpeedRun, GCS.currentSpeedTrial);

    [MethodImpl(MethodImplOptions.NoInlining)]
    public static void RestoreSpeedState(int checkpoint, float nextSpeed)
    {
        GCS.checkpointNum = checkpoint;
        GCS.nextSpeedRun = nextSpeed;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    public static bool TogglePause() => scrController.instance.TogglePauseGame();

    /// <summary>当前关卡的路径、游戏的关卡标识、显示用的名字。</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static (string Path, string Hash, string Title) Level()
    {
        var level = ADOBase.customLevel;
        var data = level.levelData;
        return (level.levelPath ?? string.Empty, data.Hash ?? string.Empty, $"{data.artist} - {data.song}");
    }

    /// <summary>一局结束时：歌曲时间、这一关几块砖、游戏算的准确率（0–1）、最后一块砖的时间（进度条总长）。</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static (double EndT, int FloorCount, double Accuracy, double SongLength) EndInfo()
    {
        var floors = ADOBase.lm != null ? ADOBase.lm.listFloors : null;
        var count = floors?.Count ?? 0;
        var length = count > 0 && floors![count - 1] != null ? floors[count - 1].entryTime : 0;
        var manager = scrController.instance.mistakesManager;
        return (scrConductor.instance.songposition_minusi, count, manager != null ? manager.percentAcc : 0, length);
    }

    /// <summary>第 floor 块砖现在在世界里的位置（移动轨道的事件会动它）；没有这块砖时 null。</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static UnityEngine.Vector3? FloorPosition(int floor)
    {
        var floors = ADOBase.lm != null ? ADOBase.lm.listFloors : null;
        if (floors == null || floor < 0 || floor >= floors.Count || floors[floor] == null)
        {
            return null;
        }

        return floors[floor].transform.position;
    }

    /// <summary>星球现在站的砖。</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static int CurrentFloor()
    {
        var floor = scrController.instance.currFloor;
        return floor != null ? floor.seqID : -1;
    }
}
