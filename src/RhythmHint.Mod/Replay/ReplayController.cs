using System;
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

    private void Update()
    {
        if (_disabled || !ReplayPatches.RecordReady)
        {
            return;
        }

        try
        {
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
        if (!ReplayApi.InCustomGame())
        {
            if (State.Length > 0)
            {
                ReplayRecorder.Finish("quit", -1);
                ReplayPlayer.Stop();
                State = string.Empty;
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
        HandleKeys();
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
            var (checkpoint, _, speed) = ReplayApi.SpeedState();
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
            });
            Main.Mod.Logger.Log($"回放：开始录制（第 {checkpoint} 块起，{speed}×，pitch {pitch}，异步输入{(ReplayApi.AsyncInputActive() ? "开" : "关")}）");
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
            // 正在打（含打到一半按 Esc 暂停）时不响应：免得误触打断这一局，暂停菜单开着时重开的表现也还没验证；死亡、通关画面和开始前可以
            if (Hotkey != KeyCode.None && Input.GetKeyDown(Hotkey) && State != "PlayerControl")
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
                ReplayPlayer.SeekTo(ReplayApi.SongPosition() + 5 * direction);
            }
        }
        else if ((Input.GetKeyDown(KeyCode.RightBracket) || Input.GetKeyDown(KeyCode.LeftBracket)) && analysis != null)
        {
            var target = analysis.NextMistake(ReplayApi.SongPosition() + (Input.GetKeyDown(KeyCode.LeftBracket) ? -1.2 : 1.2), Input.GetKeyDown(KeyCode.RightBracket) ? 1 : -1);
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

    /// <summary>
    /// 看这一关刚才这一局（F7）：先找这次运行里录的，没有时从回放库找这一关最近一局（重启游戏后也能看）。
    /// </summary>
    internal static void StartLast()
    {
        if (!CanPlay())
        {
            return;
        }

        ReplayRecorder.Finish("quit", ReplayApi.CurrentFloor());
        var level = ReplayApi.Level().Path;
        var recording = ReplayRecorder.Last is { } last && string.Equals(last.LevelPath, level, StringComparison.OrdinalIgnoreCase) ? last : Saved(level);
        Play(recording);
    }

    /// <summary>
    /// 设置窗口回放库里点「观看」：播回放库里的某一局。只能播现在所在的这一关（回放靠游戏重演，要在那一关里）。
    /// </summary>
    internal static void StartFile(string path)
    {
        if (!CanPlay())
        {
            return;
        }

        // 先读文件、核对关卡，都没问题才结束这一局的录制（不然点错、读失败也会把正在录的这一局截断）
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

        if (!string.Equals(recording.LevelPath, ReplayApi.Level().Path, StringComparison.OrdinalIgnoreCase))
        {
            ReplayHud.Notice(Lang.M("只能观看当前所在关卡的回放。"));
            return;
        }

        ReplayRecorder.Finish("quit", ReplayApi.CurrentFloor());
        Play(recording);
    }

    private static bool CanPlay()
    {
        if (!ReplayPatches.PlayReady)
        {
            ReplayHud.Notice(Lang.M("回放所需的游戏接口缺失，无法播放。"));
            return false;
        }

        if (!ReplayApi.AsyncInputActive())
        {
            ReplayHud.Notice(Lang.M("回放须开启游戏的异步输入。"));
            return false;
        }

        return true;
    }

    private static void Play(Core.ReplayRecording? recording)
    {
        if (recording == null)
        {
            ReplayHud.Notice(Lang.M("这一关尚无可回放的记录。"));
        }
        else if (!recording.AsyncInput)
        {
            ReplayHud.Notice(Lang.M("这一局录制时未开启异步输入，无法回放。"));
        }
        else
        {
            ReplayPlayer.Start(recording);
        }
    }

    /// <summary>回放库里这一关最近一局；读不了时记日志、当作没有。</summary>
    private static Core.ReplayRecording? Saved(string level)
    {
        var summary = Core.ReplayLibrary.Latest(ReplayRecorder.ReplayFolder, level);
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
