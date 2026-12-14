using System;
using System.Linq;
using RhythmHint.Core;
using UnityEngine;

namespace RhythmHint;

/// <summary>
/// 回放控制：每帧看游戏状态，开始、结束录制，处理回放的快捷键。
/// 游戏不把 F1–F12 当作游戏按键（RDInputType_Keyboard 的忽略列表），死亡画面按 F7 不会触发重开。
/// </summary>
internal sealed class ReplayController : MonoBehaviour
{
    private static string _hotkeyText = string.Empty;

    private static KeyCode _hotkey = KeyCode.None;

    /// <summary>载入别的关卡时最多等多久（秒）；超时放弃这次回放。</summary>
    private const float PendingTimeout = 30f;

    private static Core.ReplayRecording? _pending;

    private static float _pendingSince;

    /// <summary>为播 <see cref="_pending"/> 载入关卡之前玩家所在的地方（退出回放时回到这里）。</summary>
    private static ReplayOrigin? _pendingOrigin;

    private bool _disabled;

    /// <summary>游戏现在的状态（scrController 状态机的名字）；不在自制关卡里时空字符串。</summary>
    internal static string State { get; private set; } = string.Empty;

    /// <summary>现在这一关的关卡文件（进关卡时读一次）。</summary>
    internal static string LevelPath { get; private set; } = string.Empty;

    /// <summary>观看刚才这一局的按键（设置里的 ReplayHotkey，写错了就当没有）。</summary>
    internal static KeyCode Hotkey
    {
        get
        {
            if (Main.Settings.ReplayHotkey != _hotkeyText)
            {
                _hotkeyText = Main.Settings.ReplayHotkey;
                _hotkey = KeyCodes.Parse(_hotkeyText.Trim());
            }

            return _hotkey;
        }
    }

    /// <summary>启动时在后台预热回放库和读回放用的 JSON（见 ReplayLibrary.Warm），第一次打开 F8 回放页、点观看时不卡。</summary>
    private void Start()
    {
        var folder = ReplayRecorder.ReplayFolder;
        System.Threading.Tasks.Task.Run(() => Warm(folder));
    }

    private static void Warm(string folder)
    {
        try
        {
            Core.ReplayLibrary.Warm(folder);
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
        {
            // 只是预热：读不了就算了，第一次真正用到时会再读一遍（那时读不了会提示），只是慢一点
        }
    }

    // 临时：测试版里超过 50 毫秒记日志（FrameLog.Slow）
    private void Update()
    {
        var slow = FrameLog.Start();
        try
        {
            UpdateBody();
        }
        finally
        {
            FrameLog.Slow("ReplayController.Update", slow);
        }
    }

    private void UpdateBody()
    {
        if (_disabled || !ReplayPatches.RecordReady)
        {
            return;
        }

        try
        {
            ReplayPlayer.ReportAfterLeave();
            Step();
        }
        catch (Exception ex) when (ex is TypeLoadException or MissingMemberException)
        {
            _disabled = true;
            ReplayPlayer.Stop();
            Main.Mod.Logger.Warning($"回放：读游戏的接口缺失（{ex.Message}），这次运行关闭回放");
        }
    }

    private void Step()
    {
        if (_pending != null)
        {
            TryStartPending();
        }

        // 关卡里：正式游玩，或关卡编辑器里在试玩（2026-12-14 用户：回放要支持关卡编辑器里的关卡）。编辑器里回放刚重开的那几帧也算，
        // 免得重开途中游戏短暂停着时被当成回到了编辑
        var inLevel = ReplayApi.InCustomGame() || ReplayApi.InEditorPlaytest() || (ReplayPlayer.Active && ReplayPlayer.Busy && ReplayApi.InLevelEditor());
        if (!inLevel)
        {
            if (State.Length > 0)
            {
                ReplayRecorder.Finish("quit", -1);
                ReplayPlayer.Stop();
                State = string.Empty;
            }

            // 菜单、选关界面里也能按快捷键看最近一局（会先载入那一关）；关卡编辑器里看这一关的最近一局，在编辑器里当场重演、不换场景
            if (HotkeyDown())
            {
                StartLast();
            }

            return;
        }

        var state = ReplayApi.State();
        if (state != State)
        {
            var before = State;
            State = state;
            if (before.Length == 0)
            {
                LevelPath = ReplayApi.Level().Path;
            }

            OnStateChanged(before, state);
        }

        ReplayPlayer.Tick(state);
        if (!Application.isFocused)
        {
            ReplayPlayer.PauseForFocusLoss(); // 重开期间失焦的：重开完成后的第一帧暂停
        }

        HandleKeys();
    }

    /// <summary>窗口失去焦点时暂停回放（见 ReplayPlayer.PauseForFocusLoss）。失焦的那一帧先到这里，赶在游戏清空按键队列之前。</summary>
    private void OnApplicationFocus(bool focused)
    {
        if (!focused && !_disabled)
        {
            try
            {
                ReplayPlayer.PauseForFocusLoss();
            }
            catch (Exception ex) when (ex is TypeLoadException or MissingMemberException)
            {
                _disabled = true;
                Main.Mod.Logger.Warning($"回放：读游戏的接口缺失（{ex.Message}），这次运行关闭回放");
            }
        }
    }

    private static void OnStateChanged(string before, string state)
    {
        if (state == "PlayerControl" && before != "PlayerControl")
        {
            if (ReplayPlayer.Active)
            {
                return;
            }

            ReplayRecorder.Finish("quit", -1);
            var (path, hash, title) = ReplayApi.Level();
            LevelPath = path;
            if (ReplayApi.AutoPlay())
            {
                // 自动播放（编辑器里按 A）：星球自己走、没有按键，录下来也回放不了
                Main.Mod.Logger.Log("回放：自动播放开着，这一局不录制");
                return;
            }

            var (checkpoint, _, _) = ReplayApi.SpeedState();
            var speed = ReplayApi.PlaySpeed(); // 编辑器里是试玩速度（按住 Ctrl 试玩时不是 1）
            var pitch = ReplayApi.Clock().Pitch;
            ReplayRecorder.Begin(new Core.ReplayRecording
            {
                ModVersion = Main.Mod.Info.Version,
                LevelPath = path,
                LevelHash = hash,
                Title = title,
                RecordedAt = DateTime.Now,
                StartFloor = checkpoint,
                Speed = speed,
                Pitch = pitch,
                AsyncInput = ReplayApi.AsyncInputActive(),
                NoFail = ReplayApi.NoFail(),
            });
            Main.Mod.Logger.Log($"回放：开始录制（第 {checkpoint} 块起，{speed}×，pitch {pitch}，异步输入{(ReplayApi.AsyncInputActive() ? "开" : "关")}"
                + $"{(ReplayApi.NoFail() ? "，不死模式" : string.Empty)}）");
        }
        else if (state is "Fail" or "Fail2" && before is not ("Fail" or "Fail2"))
        {
            ReplayRecorder.Finish("died", ReplayApi.CurrentFloor());
        }
        else if (state == "Won")
        {
            ReplayRecorder.Finish("won", ReplayApi.CurrentFloor());
        }
        else if (state is "Countdown" or "Checkpoint" or "Start" && before == "PlayerControl")
        {
            ReplayRecorder.Finish("quit", ReplayApi.CurrentFloor());
        }
    }

    /// <summary>
    /// 回放的快捷键（第四版原型）：空格播放或暂停；播放时 ← → 前后 5 秒，暂停时逐下；[ ] 上一处或下一处失误；Tab 收起或展开右侧卡片。
    /// F7 在死亡或通关画面看刚才这一局。回放中游戏的按键已被扔掉，这些键不会打到砖上；死亡、通关画面的「按任意键」也已屏蔽。
    /// </summary>
    private static void HandleKeys()
    {
        if (!ReplayPlayer.Active)
        {
            // 正在打（含打到一半按 Esc 暂停）时不响应：免得误触打断这一局；死亡、通关画面和开始前可以（F8 回放页、死亡画面的按钮随时能点）
            if (HotkeyDown() && State != "PlayerControl")
            {
                StartLast();
            }

            return;
        }

        var analysis = ReplayPlayer.Analysis;
        if (Input.GetKeyDown(KeyCode.Space))
        {
            if (ReplayPlayer.Ended)
            {
                ReplayPlayer.SeekTo(0);
            }
            else
            {
                ReplayPlayer.TogglePause();
            }
        }
        else if (Input.GetKeyDown(KeyCode.RightArrow) || Input.GetKeyDown(KeyCode.LeftArrow))
        {
            var direction = Input.GetKeyDown(KeyCode.RightArrow) ? 1 : -1;
            if (ReplayPlayer.Paused)
            {
                ReplayPlayer.Step(direction);
            }
            else
            {
                ReplayPlayer.SeekTo(ReplayPlayer.Now + (5 * direction));
            }
        }
        else if ((Input.GetKeyDown(KeyCode.RightBracket) || Input.GetKeyDown(KeyCode.LeftBracket)) && analysis != null)
        {
            var target = analysis.NextMistake(ReplayPlayer.Now + (Input.GetKeyDown(KeyCode.LeftBracket) ? -1.2 : 1.2), Input.GetKeyDown(KeyCode.RightBracket) ? 1 : -1);
            if (target is double t)
            {
                ReplayPlayer.SeekTo(t - 1.2);
            }
        }
        else if (Input.GetKeyDown(KeyCode.Tab))
        {
            ReplayHud.ToggleCard();
        }

    }

    private static bool HotkeyDown() => Hotkey != KeyCode.None && Input.GetKeyDown(Hotkey);

    /// <summary>从死亡前几秒开始（打开后暂停在起点）；seconds 为 0、通关和中途退出的局从头（同 <see cref="Core.ReplayPlan.StartNearEnd"/>）。</summary>
    private static double? StartPoint(Core.ReplayRecording recording, int seconds) =>
        seconds > 0 ? Core.ReplayPlan.StartNearEnd(recording, seconds) : null;

    /// <summary>载入关卡后要从哪里开始（同 <see cref="StartPoint"/>）。</summary>
    private static double? _pendingStart;

    /// <summary>
    /// 看刚才这一局（快捷键、死亡和通关画面的按钮、设置窗口）：在关卡里时先找这次运行里这一关录的，没有时从回放库找这一关最近一局；
    /// 不在关卡里时是最近录的那一局（任何关卡），先载入那一关再播。
    /// </summary>
    internal static void StartLast()
    {
        // 在关卡里或关卡编辑器里（编辑中也算）：只找这一关的
        if (State.Length > 0 || ReplayApi.InLevelEditor())
        {
            var level = ReplayApi.Level().Path;
            Begin(ReplayRecorder.Last is { } last && SameLevel(last.LevelPath, level) ? last : Saved(level), Lang.M("这一关尚无可回放的记录。"), Main.Settings.ReplayStartSeconds);
        }
        else
        {
            Begin(ReplayRecorder.Last ?? Saved(null), Lang.M("尚无回放。"), Main.Settings.ReplayStartSeconds);
        }
    }

    /// <summary>设置窗口回放库里没存成文件的那一局（自动保存关着时刚才这一局）：从死亡前 startSeconds 秒开始，0 从头。</summary>
    internal static void StartRecording(Core.ReplayRecording? recording, int startSeconds) =>
        Begin(recording, Lang.M("尚无回放。"), startSeconds);

    /// <summary>
    /// 设置窗口回放库里点「观看」：播回放库里的某一局，随时都能点；不在那一关时先载入那一关。
    /// startSeconds：从死亡前几秒开始（打开后暂停在起点），0 从头；播放键和 Enter 按设置，详情里的两个按钮各自指定。
    /// </summary>
    internal static void StartFile(string path, int startSeconds)
    {
        Core.ReplayRecording recording;
        try
        {
            recording = Core.ReplayLibrary.Load(path);
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException or System.IO.InvalidDataException or Newtonsoft.Json.JsonException)
        {
            Main.Mod.Logger.Warning($"回放：读不了 {path}（{ex.Message}）");
            ReplayHud.Notice(Lang.M("这一局的回放文件无法读取。"));
            return;
        }

        Begin(recording, Lang.M("这一局的回放文件无法读取。"), startSeconds);
    }

    /// <summary>
    /// 开始播一局。就在这一关里时直接重开重演；否则先载入那一关（同自制关卡选关界面开始一关），载入好了在 <see cref="TryStartPending"/> 里开始。
    /// 先把条件都核对完，再结束正在录的这一局（点错、读失败时不会把正在录的截断）。
    /// </summary>
    /// <param name="startSeconds">从死亡前几秒开始并暂停（<see cref="Core.ReplayPlan.StartNearEnd"/>）；0 从头。快捷键、结算画面按钮、回放库的播放键按设置 ReplayStartSeconds，回放库详情里的两个按钮各自指定。</param>
    private static void Begin(Core.ReplayRecording? recording, Message missing, int startSeconds)
    {
        if (!ReplayPatches.PlayReady)
        {
            ReplayHud.Notice(Lang.M("回放所需的游戏接口缺失，无法播放。"));
            return;
        }

        if (recording == null)
        {
            ReplayHud.Notice(missing);
            return;
        }

        if (!recording.AsyncInput)
        {
            ReplayHud.Notice(Lang.M("这一局录制时未开启异步输入，无法回放。"));
            return;
        }

        if (!ReplayApi.AsyncInputChosen())
        {
            ReplayHud.Notice(Lang.M("回放须开启游戏的异步输入。"));
            return;
        }

        // 游戏自带、DLC 的关卡：存的是关卡编号，不是文件；回放它要多几个补丁（官方关卡另写成绩、进度、尝试次数）
        var official = IsInternalLevel(recording.LevelPath);
        if (official && !ReplayPatches.OfficialReady)
        {
            ReplayHud.Notice(Lang.M("回放所需的游戏接口缺失，无法播放。"));
            return;
        }

        // 就在这一关里（关卡编辑器里编辑中也算：在编辑器里选中起点的砖开始试玩，不换场景）
        if ((State.Length > 0 || ReplayApi.InLevelEditor()) && SameLevel(recording.LevelPath, ReplayApi.Level().Path))
        {
            if (!ReplayApi.AsyncInputActive())
            {
                ReplayHud.Notice(Lang.M("回放须开启游戏的异步输入。"));
                return;
            }

            if (ReplayApi.InLevelEditor() && !ReplayApi.InEditorPlaytest() && !ReplayApi.EditorReady())
            {
                ReplayHud.Notice(Lang.M("关卡编辑器中的关卡尚未就绪，暂时无法回放。"));
                return;
            }

            _pending = null;
            ReplayRecorder.Finish("quit", ReplayApi.CurrentFloor());
            ReplayPlayer.Start(recording, null, StartPoint(recording, startSeconds));
            return;
        }

        if (ReplayApi.InLevelEditor())
        {
            ReplayHud.Notice(Lang.M("须先退出关卡编辑器，才能观看其他关卡的回放。"));
            return;
        }

        if (!official && !System.IO.File.Exists(recording.LevelPath))
        {
            ReplayHud.Notice(Lang.M("找不到这一局的关卡文件，可能已被移动或删除。"));
            return;
        }

        if (State.Length > 0)
        {
            ReplayRecorder.Finish("quit", ReplayApi.CurrentFloor());
        }

        // 回放里再从回放库换看别的关卡：仍回到最初进回放之前的地方
        _pendingOrigin = ReplayPlayer.Active && ReplayPlayer.Origin is { } before ? before : ReplayApi.CurrentPlace();
        ReplayPlayer.Stop();
        _pending = recording;
        _pendingStart = StartPoint(recording, startSeconds);
        _pendingSince = Time.unscaledTime;
        ReplayHud.Notice(Lang.M("正在载入关卡：{0}", ReplayShelf.TitleOf(recording.DisplayTitle, recording.LevelPath)));
        Main.Mod.Logger.Log($"回放：载入{(official ? "游戏自带关卡" : string.Empty)} {recording.LevelPath} 后播放 {recording.RecordedAt:yyyy-MM-dd HH:mm:ss} 那一局");
        if (official)
        {
            ReplayApi.LoadInternalLevel(recording.LevelPath);
        }
        else
        {
            ReplayApi.LoadCustomLevel(recording.LevelPath);
        }
    }

    /// <summary>
    /// 载入别的关卡后开始播：等到进了那一关、砖块都生成、游戏停在开始前（或已经开始）时再重开重演。超时（载入失败、玩家中途离开）放弃。
    /// </summary>
    private static void TryStartPending()
    {
        var recording = _pending!;
        if (Time.unscaledTime - _pendingSince > PendingTimeout)
        {
            _pending = null;
            ReplayHud.Notice(Lang.M("关卡未能载入，已取消回放。"));
            return;
        }

        if (ReplayPlayer.Active || !ReplayApi.InCustomGame() || !SameLevel(ReplayApi.Level().Path, recording.LevelPath) || !ReplayApi.LevelReady()
            || ReplayApi.State() is not ("Start" or "Countdown" or "Checkpoint" or "PlayerControl"))
        {
            return; // 还在擦黑、换场景，或还停在原来那一关
        }

        _pending = null;
        if (!ReplayApi.AsyncInputActive())
        {
            ReplayHud.Notice(Lang.M("回放须开启游戏的异步输入。"));
            return;
        }

        ReplayRecorder.Finish("quit", ReplayApi.CurrentFloor());
        ReplayPlayer.Start(recording, _pendingOrigin ?? ReplayApi.CurrentPlace(), _pendingStart);
    }

    /// <summary>
    /// 关卡编号还是文件（见 <see cref="ReplayApi.IsInternalLevel"/>）。设置窗口的回放库在它自己的 OnGUI 里调到这里，
    /// 读游戏关卡表的接口缺了也只当作自制关卡，不让异常落到设置窗口里。
    /// </summary>
    private static bool IsInternalLevel(string levelPath)
    {
        try
        {
            return ReplayApi.IsInternalLevel(levelPath);
        }
        catch (Exception ex) when (ex is TypeLoadException or MissingMemberException)
        {
            Main.Mod.Logger.Warning($"回放：读不了游戏的关卡表（{ex.Message}），{levelPath} 按自制关卡处理");
            return false;
        }
    }

    private static bool SameLevel(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    /// <summary>回放库里这一关最近一局（level 为 null 时是所有关卡里最近一局）；读不了时记日志、当作没有。</summary>
    private static Core.ReplayRecording? Saved(string? level)
    {
        var summary = level != null
            ? Core.ReplayLibrary.Latest(ReplayRecorder.ReplayFolder, level)
            : Core.ReplayLibrary.List(ReplayRecorder.ReplayFolder, 1).FirstOrDefault();
        if (summary == null)
        {
            return null;
        }

        try
        {
            return Core.ReplayLibrary.Load(summary.Path);
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException or System.IO.InvalidDataException or Newtonsoft.Json.JsonException)
        {
            Main.Mod.Logger.Warning($"回放：读不了 {summary.Path}（{ex.Message}）");
            return null;
        }
    }
}
