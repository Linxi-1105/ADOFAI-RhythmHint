using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using RhythmHint.Core;
using UnityEngine;
using static RhythmHint.WindowSkin;

namespace RhythmHint;

/// <summary>
/// 设置窗口：回放这一类（试验性，2.0.0 起；回放本身见 Mod 的 Replay/）。2026-12-14 用户：原来的回放页「用起来不方便」，照示意页「回放页重做示意」重做：
/// 回放库放到最上面、占满这一页，分三栏（左边关卡列表带搜索和估算难度，中间这一关的每一局，右边选中这一局的详情和按钮，见 SettingsWindow.ReplayLibrary.cs）；
/// 原来上面两张设置卡片收成一行「回放设置」，标题行写着当前值，点开才展开（展开后仍是保存、观看两张卡片），从搜索、遇到问题跳到里面的某一项时自动展开。
/// 打开回放文件夹和已存几局在页头右上角。首页另有「最近一局」拼板，「遇到问题」里有「查看刚才的失误」。
/// </summary>
internal sealed partial class SettingsWindow
{
    /// <summary>「每关保留最近的回放」的几档（0 = 不清理）。</summary>
    private static readonly int[] PerLevelChoices = { 0, 20, 50, 100 };

    /// <summary>「回放设置」里的几行（搜索、遇到问题跳到这些行时自动展开）。</summary>
    private static readonly string[] ReplaySettingIds = { "autosave", "replaykeep", "replayhotkey", "replaybutton" };

    private readonly KeyRecorder _replayKeyRecorder = new();
    private bool _recordingReplayKey;
    private string _replayRefused = string.Empty;
    private float _replayRefusedUntil;
    private bool _replaySettingsOpen; // 「回放设置」展开着（只在这次运行里记着，同「更多设置」）

    // 回放库每秒读一次（列文件夹、按修改时间取缓存的概要），不每帧读
    private IReadOnlyList<ReplaySummary> _replayRuns = Array.Empty<ReplaySummary>();
    private float _replayRunsAt = float.NegativeInfinity;

    /// <summary>正在录观看回放的快捷键（游戏这时收不到按键）。</summary>
    private bool RecordingReplayKey => _recordingReplayKey && GameInputBlock.Ready;

    /// <summary>现在在自制关卡里时那一关的文件，不在关卡里为空（回放库里这一关排第一、标「当前关卡」）。</summary>
    private static string CurrentReplayLevel => ReplayController.State.Length > 0 ? ReplayController.LevelPath : string.Empty;

    private IReadOnlyList<ReplaySummary> ReplayRuns()
    {
        if (Time.unscaledTime - _replayRunsAt > 1f)
        {
            _replayRuns = ReplayLibrary.List(ReplayRecorder.ReplayFolder, 1000);
            _replayRunsAt = Time.unscaledTime;
        }

        return _replayRuns;
    }

    private void ReplayPage(Settings s, Overlay overlay)
    {
        if (!AsyncInputOn())
        {
            var r = _ui.Take(30);
            Icon(new Vector2(r.x + 9, r.center.y), 16, "alert", Warn);
            Label(new Rect(r.x + 26, r.y, r.width - 26, r.height), Lang.T("回放须开启游戏的异步输入。"), 13, Mix(Warn, Text, 0.3f));
            _ui.Gap(8);
        }

        ReplaySettings(s);
        ReplayLibrarySection(s, overlay);
    }

    /// <summary>
    /// 「回放设置」：收起时一行（标题、几颗写当前值的胶囊、展开箭头），展开后是保存、观看两张卡片（两列底边对齐）。
    /// </summary>
    private void ReplaySettings(Settings s)
    {
        var open = _replaySettingsOpen || RecordingReplayKey;
        if (!open && _ui.Flashing(ReplaySettingIds))
        {
            open = _replaySettingsOpen = true;
        }

        _ui.BeginCard("replaySettings", box: true);
        var head = _ui.Take(52);
        if (_ui.Click(head))
        {
            open = _replaySettingsOpen = !open;
        }

        var hover = _ui.Hover("replaySettings", head);
        Fill(new Rect(head.x + 1, head.y + 1, head.width - 2, head.height - 2), With(Color.white, 0.02f * hover), 11);
        var tile = new Rect(head.x + Ui.Pad - 4, head.center.y - 15, 30, 30);
        Fill(tile, With(_ui.Hue, 0.14f), 9);
        Icon(tile.center, 16, "gear", _ui.HueLight);
        var title = Lang.T("回放设置");
        var tw = Measure(title, 15, Face.Body, true).x;
        Label(new Rect(tile.xMax + 10, head.y, tw + 4, head.height), title, 15, Text, bold: true);

        var toggle = open ? Lang.T("收起") : Lang.T("展开");
        var toggleW = Measure(toggle, 13).x;
        var right = head.xMax - Ui.Pad - 22 - toggleW - 10;
        Label(new Rect(right + 10, head.y, toggleW + 4, head.height), toggle, 13, Text3);
        var turn = Motion.Ease("replay:settings:chev", open ? 180 : 0, 0.25f);
        Icon(new Vector2(head.xMax - Ui.Pad - 9, head.center.y), 18, "chev", Mix(Text3, Text, hover), turn);

        // 当前值的胶囊：放不下的不画（窄窗口、长译文）
        var x = tile.xMax + 10 + tw + 16;
        foreach (var chip in ReplayChips(s))
        {
            var w = Ui.ChipWidth(chip);
            if (x + w > right)
            {
                break;
            }

            x += Ui.Chip(new Vector2(x, head.center.y - 12), chip) + 6;
        }

        _ui.EndCard();
        if (_ui.BeginFold("replaySettings", open))
        {
            ReplaySettingCards(s);
        }

        _ui.EndFold();
    }

    /// <summary>「回放设置」标题行上的当前值。</summary>
    private static IEnumerable<string> ReplayChips(Settings s)
    {
        yield return s.AutoSaveReplays ? Lang.T("自动保存：开启") : Lang.T("自动保存：关闭");
        yield return Lang.T("快捷键：{0}", KeyBindings.Display(s.ReplayHotkey.Trim()));
        yield return s.ReplaysPerLevel > 0 ? Lang.T("每关保留：{0} 局", s.ReplaysPerLevel) : Lang.T("每关保留：不清理");
    }

    /// <summary>展开后的两张卡片：左边保存（自动保存、每关保留几局），右边观看（快捷键、结算画面的观看按钮）。</summary>
    private void ReplaySettingCards(Settings s)
    {
        _ui.BeginColumns("replay");
        _ui.BeginCard("save", "save", Lang.T("保存"), stretch: true);
        var autosave = Lang.T("每一局结束时保存回放。关闭后仍可观看刚才这一局。");
        s.AutoSaveReplays = _ui.Switch("autosave", "save", Lang.T("自动保存回放"), BySentence(autosave, RowTextWidth(44)), s.AutoSaveReplays);

        // 分段选择放在说明下面一行：放在右边时说明只剩很窄一条、折成好几行，量出的行数容易比实际少，字压到分隔线上（2026-12-09 截图）
        var index = Math.Max(0, Array.IndexOf(PerLevelChoices, s.ReplaysPerLevel));
        var options = new[] { Lang.T("不清理"), "20", "50", "100" };
        _ui.Row("flag", Lang.T("每关保留最近的回放"), BySentence(Lang.T("保存新回放时删除这一关更早的回放，已保留的不删除。"), RowTextWidth(0)), 0, 0, id: "replaykeep");
        var line = _ui.Take(46);
        var picked = _ui.Segmented("replaykeep", new Rect(_ui.X + Ui.Pad + 34, line.y, Ui.SegmentedWidth(options), 36), options, index);
        if (picked != index)
        {
            s.ReplaysPerLevel = PerLevelChoices[picked]; // 手动改成别的数（设置文件）时不点就不动
        }

        _ui.EndCard();

        _ui.NextColumn();
        _ui.BeginCard("replayKeys", "play", Lang.T("观看"), stretch: true);
        ReplayHotkeyRow(s);
        s.ShowReplayButton = _ui.Switch("replaybutton", "play", Lang.T("在结算画面显示观看按钮"),
            BySentence(Lang.T("关闭后仍可按快捷键观看刚才这一局。"), RowTextWidth(44)), s.ShowReplayButton);
        _ui.EndCard();
        _ui.EndColumns();
    }

    /// <summary>卡片里一行（左边有图标、右边控件宽 control）留给名字和说明的宽度，和 Ui.Row 的算法一样。</summary>
    private float RowTextWidth(float control) => _ui.Width - (Ui.Pad * 2) - 34 - control - (control > 0 ? 18 : 0);

    /// <summary>
    /// 说明快占满一行时按句子分行：刚好在折行边上的说明，量的时候是一行、画出来常常折成两行，被下一行压住（2026-12-09 截图里「自动保存回放」的说明）。
    /// 分成每句一行后行数是确定的。
    /// </summary>
    private static string BySentence(string text, float width)
    {
        if (Measure(text, 13).x < width * 0.8f)
        {
            return text;
        }

        var stop = ((char)0x3002).ToString(); // 中日文的句号
        return text.Replace(stop, stop + "\n").Replace(". ", ".\n").TrimEnd('\n');
    }

    /// <summary>页头右边那一块的宽度：「打开回放文件夹」按钮和它下面的统计，取宽的。</summary>
    private float ReplayHeroWidth() => Mathf.Max(Ui.ButtonWidth(Lang.T("打开回放文件夹"), "folder"), Measure(ReplayCount(), 13).x) + 8;

    /// <summary>已保存几局、几个关卡（页头右上角按钮下面那行）。</summary>
    private string ReplayCount()
    {
        var runs = ReplayRuns();
        if (runs.Count == 0)
        {
            return Lang.T("尚无回放。");
        }

        var levels = runs.Select(run => run.LevelPath).Distinct(StringComparer.OrdinalIgnoreCase).Count();
        return Lang.T("已保存 {0} 局，共 {1} 个关卡", runs.Count, levels);
    }

    /// <summary>页头右上角：打开回放文件夹，按钮和标题那一行竖直对齐，下面一行小字写已保存几局（和左边的说明同一行）。</summary>
    private void ReplayHeroTools(Rect area)
    {
        var open = Lang.T("打开回放文件夹");
        var w = Ui.ButtonWidth(open, "folder");
        var button = new Rect(area.xMax - w, area.y + 1, w, 34);
        _ui.Mark("replayfolder", button);
        if (_ui.Button("openReplays", button, open, "folder"))
        {
            ReplayRecorder.OpenFolder();
        }

        Label(new Rect(area.x, area.y + 38, area.width, 24), ReplayCount(), 13, Text3, anchor: TextAnchor.MiddleRight);
    }

    /// <summary>游戏的异步输入开着（回放靠它）。读不到游戏的设置时当作开着，不误报。</summary>
    private static bool AsyncInputOn()
    {
        try
        {
            return ReplayApi.AsyncInputChosen();
        }
        catch (Exception ex) when (ex is TypeLoadException or MissingMemberException)
        {
            return true;
        }
    }

    /// <summary>
    /// 这一局怎么结束的：通关、死在第几块（过载、同时按下的键过多另写原因）、中途退出；从检查点开始的一局后面写明从第几块开始
    /// （2026-12-09：游戏死后按键从检查点重来，录下的一局从中途开始，玩家以为回放是从中间截的）。
    /// </summary>
    private static string ResultText(ReplaySummary run) => run.StartFloor > 0
        ? Lang.T("{0}（从第 {1} 块开始）", EndText(run), run.StartFloor)
        : EndText(run);

    private static string EndText(ReplaySummary run) => run.Result switch
    {
        "won" => Lang.T("已通关"),
        "died-overload" => Lang.T("死亡于第 {0} 块（{1}）", run.EndFloor, Lang.T("过载")),
        "died-multipress" => Lang.T("死亡于第 {0} 块（{1}）", run.EndFloor, Lang.T("同时按下的键过多")),
        _ when run.Died => Lang.T("死亡于第 {0} 块", run.EndFloor),
        _ => Lang.T("中途退出"),
    };

    /// <summary>观看刚才这一局的快捷键：点键帽后直接按新键；按键框的键和打开设置窗口的键不能用。录键用不了（补丁没装上）时从几个常用的里选。</summary>
    private void ReplayHotkeyRow(Settings s)
    {
        var taken = Array.ConvertAll(KeyLayout.Modes, k => KeyBindings.Split(s.KeyLabelsFor(k), k)).SelectMany(k => k).Append(s.SettingsHotkey).Append(s.EditorHotkey.Trim()).ToArray();
        if (RecordingReplayKey && _replayKeyRecorder.Poll() is { } pressed)
        {
            if (pressed == KeyRecorder.Cancel)
            {
                _recordingReplayKey = false;
            }
            else if (Array.Exists(taken, k => KeyBindings.Same(k, pressed)))
            {
                _replayRefused = pressed;
                _replayRefusedUntil = Time.unscaledTime + 3f;
            }
            else
            {
                s.ReplayHotkey = pressed;
                _recordingReplayKey = false;
            }
        }

        var shown = KeyBindings.Display(s.ReplayHotkey.Trim());
        var capW = Mathf.Max(72, Measure(shown, 18, Face.Mono, true).x + 32);
        var sub = Time.unscaledTime < _replayRefusedUntil ? Lang.T("{0} 已被占用，不能用作观看回放的快捷键。", KeyBindings.Display(_replayRefused))
            : RecordingReplayKey ? Lang.T("请按下新的快捷键，Esc 取消。")
            : GameInputBlock.Ready ? Lang.T("点击键帽后直接按下新的快捷键。")
            : null;
        var r = _ui.Row("keyboard", Lang.T("观看回放的快捷键"), sub, capW, 48, id: "replayhotkey");
        if (_ui.Keycap("replayCap", r, shown, _recordingReplayKey ? KeyState.Selected : KeyState.Normal, 18) && GameInputBlock.Ready)
        {
            _recordingReplayKey = !_recordingReplayKey;
            _replayKeyRecorder.Arm();
        }

        if (GameInputBlock.Ready)
        {
            return;
        }

        // 2026-12-14 回放页重做：常用键这一排只在不能录键时显示（能录键时点键帽直接按就行）
        var row = _ui.Take(46);
        var x = row.x + Ui.Pad;
        foreach (var preset in new[] { "F7", "F6", "F9", "F10" })
        {
            var w = Mathf.Max(52, Measure(preset, 14, Face.Mono, true).x + 22);
            var blocked = Array.Exists(taken, k => KeyBindings.Same(k, preset));
            var state = KeyBindings.Same(preset, s.ReplayHotkey.Trim()) ? KeyState.Selected : blocked ? KeyState.Blocked : KeyState.Normal;
            if (_ui.Keycap("replay" + preset, new Rect(x, row.y + 2, w, 38), preset, state))
            {
                s.ReplayHotkey = preset;
                _recordingReplayKey = false;
            }

            x += w + 8;
        }

        _ui.Gap(6);
    }

    private ReplaySummary? _lastRun;
    private float _lastRunAt = -10;
    private string? _lastRunLanguage;
    private (string Title, string Time, string Result) _lastRunText;

    /// <summary>
    /// 最近一局（总览「回放」分区）：最多每秒去回放文件夹看一次，显示的几段字跟着这一局和界面语言缓存
    /// （2026-12-14 用户：打开设置窗口待一会儿后卡一下；原来每个界面事件都列一次文件夹、拼一遍字）。
    /// </summary>
    private ReplaySummary? LastRun()
    {
        if (Time.unscaledTime - _lastRunAt < 1f && string.Equals(_lastRunLanguage, Lang.Current, StringComparison.Ordinal))
        {
            return _lastRun;
        }

        _lastRunAt = Time.unscaledTime;
        var last = ReplayLibrary.List(ReplayRecorder.ReplayFolder, 1).FirstOrDefault();
        if (last != null && (!ReferenceEquals(last, _lastRun) || !string.Equals(_lastRunLanguage, Lang.Current, StringComparison.Ordinal)))
        {
            _lastRunText = (Lang.T("最近一局：{0}", ReplayShelf.TitleOf(last.DisplayTitle, last.LevelPath)),
                last.RecordedAt.ToLocalTime().ToString("MM-dd HH:mm", CultureInfo.InvariantCulture), ResultText(last));
        }

        _lastRun = last;
        _lastRunLanguage = Lang.Current;
        return last;
    }

    /// <summary>首页「回放」拼板：最近一局（关卡、时间、进度条、结果）、自动保存开关和观看的快捷键。</summary>
    private void ReplayTile(Settings s, Rect r)
    {
        var last = LastRun();
        if (last == null)
        {
            Label(new Rect(r.x, r.y, r.width, 40), Ellipsize(Lang.T("尚无回放。开启自动保存后，每一局结束时都会保存回放。"), 13, r.width), 13, Text3);
        }
        else
        {
            var (title, time, result) = _lastRunText;
            var tw = Measure(time, 12, Face.Mono).x;
            Label(new Rect(r.x, r.y, r.width - tw - 12, 20), Ellipsize(title, 13, r.width - tw - 12), 13, Text);
            Label(new Rect(r.xMax - tw, r.y, tw + 2, 20), time, 12, Text3, Face.Mono);
            ProgressBar(new Rect(r.x, r.y + 28, r.width, 6), last, 5);
            var color = last.Won ? Ok : last.Died ? Danger : Text3;
            Label(new Rect(r.x, r.y + 38, r.width, 20), Ellipsize(result, 12, r.width), 12, Mix(color, Text, 0.4f));
        }

        // 下面两行（2026-12-14 用户截图：原来两个半宽的胶囊，字被截成「自动保…」「观看…」）：名字在左，开关、快捷键键帽在右，同其他分区
        var y2 = r.yMax - 34;
        var y1 = Mathf.Max(r.y + 62, y2 - 42);
        var sw = new Rect(r.xMax - 46, y1 + 4, 46, 26);
        Label(new Rect(r.x, y1, r.width - 56, 34), Ellipsize(Lang.T("自动保存回放"), 14, r.width - 56), 14, Text2);
        s.AutoSaveReplays = _ui.SwitchControl("autoSaveReplays", sw, new Rect(r.x, y1, r.width, 34), s.AutoSaveReplays);

        var hotkey = KeyBindings.Display(s.ReplayHotkey.Trim());
        var capW = Mathf.Max(36, Measure(hotkey, 12, Face.Mono, true).x + 16);
        var cap = new Rect(r.xMax - capW, y2 + 6, capW, 22);
        Fill(cap, Surface3, 6);
        Label(cap, hotkey, 12, Text2, Face.Mono, true, TextAnchor.MiddleCenter);
        Label(new Rect(r.x, y2, r.width - capW - 10, 34), Ellipsize(Lang.T("观看刚才这一局"), 14, r.width - capW - 10), 14, Text2);
    }

    /// <summary>
    /// 一局的进度条：从检查点开始的从那一块画起，颜色是结果（通关绿、死亡红、退出灰），死亡处一道红线（上下各伸出 tick 像素）。
    /// 首页拼板、回放库每一行、详情都用它。grow（0–1）是长出来的动画：彩色那段从起点伸到终点，伸到头时死亡红线淡入。
    /// </summary>
    private static void ProgressBar(Rect bar, ReplaySummary run, float tick, float grow = 1)
    {
        var color = run.Won ? Ok : run.Died ? Danger : Text3;
        var p = (float)run.Progress;
        var p0 = Mathf.Min(p, (float)run.StartProgress);
        var radius = bar.height / 2;
        Fill(bar, Border2, radius);
        Fill(new Rect(bar.x + (bar.width * p0), bar.y, bar.width * (p - p0) * grow, bar.height), With(color, 0.85f), radius);
        if (run.Died && grow > 0.85f)
        {
            var a = (grow - 0.85f) / 0.15f;
            Fill(new Rect(bar.x + (bar.width * p) - 1, bar.y - (tick * a), 2, bar.height + (tick * 2 * a)), With(Danger, a), 1);
        }
    }
}
