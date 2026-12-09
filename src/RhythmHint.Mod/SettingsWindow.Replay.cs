using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using RhythmHint.Core;
using UnityEngine;
using static RhythmHint.WindowSkin;

namespace RhythmHint;

/// <summary>
/// 设置窗口：回放这一类（试验性，2.0.0 起；回放本身见 Mod 的 Replay/）。上面是回放库（按关卡分组，新的在前，
/// 每一局随时都能观看：不在那一关时先载入那一关，2026-12-09 用户要求），下面左边保存（自动保存、回放文件夹），右边快捷键（观看刚才这一局的键、回放中的按键）。
/// 首页另有「最近一局」拼板，「遇到问题」里有「刚才哪里出错了」。
/// </summary>
internal sealed partial class SettingsWindow
{
    private const int LibraryGroups = 6;
    private const int LibraryRunsPerGroup = 5;

    private readonly KeyRecorder _replayKeyRecorder = new();
    private bool _recordingReplayKey;
    private string _replayRefused = string.Empty;
    private float _replayRefusedUntil;

    /// <summary>正在录观看回放的快捷键（游戏这时收不到按键）。</summary>
    private bool RecordingReplayKey => _recordingReplayKey && GameInputBlock.Ready;

    /// <summary>现在在自制关卡里时那一关的文件，不在关卡里为空（回放库里给这一关标「当前关卡」）。</summary>
    private static string CurrentReplayLevel => ReplayController.State.Length > 0 ? ReplayController.LevelPath : string.Empty;

    private void ReplayPage(Settings s)
    {
        LibraryCard();
        _ui.BeginColumns("replay");
        _ui.BeginCard("save", "save", Lang.T("保存"), stretch: true);
        s.AutoSaveReplays = _ui.Switch("autosave", "save", Lang.T("自动保存回放"),
            Lang.T("每一局结束时保存回放，文件夹可用下方按钮打开；关闭后仍可在退出游戏前观看刚才这一局。"), s.AutoSaveReplays);
        var open = Lang.T("打开回放文件夹");
        var r = _ui.Row("folder", Lang.T("回放文件夹"), ShortPath(ReplayRecorder.ReplayFolder), Ui.ButtonWidth(open, "folder"), 36, id: "replayfolder");
        if (_ui.Button("openReplays", r, open, "folder"))
        {
            ReplayRecorder.OpenFolder();
        }

        _ui.EndCard();

        _ui.NextColumn();
        _ui.BeginCard("replayKeys", "keyboard", Lang.T("快捷键"), stretch: true);
        ReplayHotkeyRow(s);
        var watch = Lang.T("观看这一局");
        var any = ReplayRecorder.Last != null || ReplayLibrary.List(ReplayRecorder.ReplayFolder, 1).Count > 0;
        r = _ui.Row("play", Lang.T("观看刚才这一局"), any ? Lang.T("不在那一关时先载入那一关。") : Lang.T("尚无回放。"), Ui.ButtonWidth(watch, "play"), 36, id: "watchlast");
        if (any && ReplayPatches.PlayReady && _ui.Button("watchLast", r, watch, "play", ButtonKind.Primary))
        {
            Close();
            ReplayController.StartLast();
        }

        _ui.Hint(Lang.T("死亡或通关后按 {0} 观看这一局；回放须开启游戏的异步输入。回放中按空格播放或暂停，按 ← → 前后跳转 5 秒（暂停时逐下前进或后退），按 [ ] 跳到上一处或下一处失误，按 Tab 收起或展开右侧卡片。",
            KeyBindings.Display(s.ReplayHotkey.Trim())));
        _ui.EndCard();
        _ui.EndColumns();
    }

    /// <summary>回放文件夹的路径，「文档」文件夹前面的部分省掉（整条路径在两列里会折成两行，2026-12-09 用户截图）。</summary>
    private static string ShortPath(string folder)
    {
        var docs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        return docs.Length > 0 && folder.StartsWith(docs, StringComparison.OrdinalIgnoreCase)
            ? System.IO.Path.GetFileName(docs.TrimEnd('\\', '/')) + folder.Substring(docs.Length)
            : folder;
    }

    /// <summary>回放库：按关卡分组（最近玩过的关卡在前），每组列最近几局，每一局都能观看。</summary>
    private void LibraryCard()
    {
        _ui.BeginCard("library", "repeat", Lang.T("回放库"), note: Lang.T("按关卡分组，新的在前。"));
        var top = _ui.Y;
        var runs = ReplayLibrary.List(ReplayRecorder.ReplayFolder, 60);
        if (runs.Count == 0)
        {
            _ui.Hint(Lang.T("尚无回放。开启自动保存后，每一局结束时都会保存回放。"));
            _ui.Mark("replaylib", new Rect(_ui.X, top, _ui.Width, _ui.Y - top));
            _ui.EndCard();
            return;
        }

        var here = CurrentReplayLevel;
        var groups = runs.GroupBy(run => run.LevelPath, StringComparer.OrdinalIgnoreCase).Take(LibraryGroups).ToList();
        for (var g = 0; g < groups.Count; g++)
        {
            var group = groups[g].ToList();
            var current = here.Length > 0 && string.Equals(groups[g].Key, here, StringComparison.OrdinalIgnoreCase);
            var head = _ui.Take(34);
            var title = group[0].Title.Length > 0 ? group[0].Title : System.IO.Path.GetFileNameWithoutExtension(groups[g].Key);
            var count = Lang.T("{0} 局", group.Count);
            var cw = Ui.ChipWidth(count);
            var tagW = current ? Measure(Lang.T("当前关卡"), 11, Face.Body, true).x + 24 : 0;
            var tw = head.width - (Ui.Pad * 2) - cw - tagW - 12;
            var name = Ellipsize(title, 14, tw, Face.Body, true);
            Label(new Rect(head.x + Ui.Pad, head.y + 6, tw, 24), name, 14, Text, bold: true);
            var x = head.x + Ui.Pad + Measure(name, 14, Face.Body, true).x + 10;
            if (current)
            {
                x += Ui.Tag(new Vector2(x, head.y + 8), Lang.T("当前关卡"), Ok) + 8;
            }

            Ui.Chip(new Vector2(x, head.y + 6), count);
            for (var i = 0; i < group.Count && i < LibraryRunsPerGroup; i++)
            {
                RunRow("run" + g + "_" + i, group[i], ReplayPatches.PlayReady);
            }

            _ui.Gap(8);
        }

        _ui.Mark("replaylib", new Rect(_ui.X, top, _ui.Width, _ui.Y - top));
        _ui.EndCard();
    }

    /// <summary>一局：时间、进度条（死亡处一道红线，通关整条绿色）、结果、准确率，能看时右边「观看这一局」。</summary>
    private void RunRow(string id, ReplaySummary run, bool canWatch)
    {
        var r = _ui.Take(44);
        var item = new Rect(r.x + Ui.Pad, r.y + 2, r.width - (Ui.Pad * 2), 40);
        var hover = _ui.Hover(id, item);
        Fill(item, Mix(Surface2, Surface3, hover * 0.6f), 9);
        var time = run.RecordedAt.ToLocalTime().ToString("MM-dd HH:mm", CultureInfo.InvariantCulture);
        Label(new Rect(item.x + 12, item.y, 96, item.height), time, 13, Text2, Face.Mono);

        var watch = Lang.T("观看这一局");
        var ww = canWatch ? Ui.ButtonWidth(watch, "play") : 0;
        var bar = new Rect(item.x + 116, item.center.y - 3, Mathf.Min(240, item.width * 0.32f), 6);
        var color = run.Won ? Ok : run.Died ? Danger : Text3;
        Fill(bar, Border2, 3);
        var p = (float)run.Progress;
        Fill(new Rect(bar.x, bar.y, bar.width * p, bar.height), With(color, 0.85f), 3);
        if (run.Died)
        {
            Fill(new Rect(bar.x + (bar.width * p) - 1, bar.y - 5, 2, bar.height + 10), Danger, 1);
        }

        var accuracy = run.Accuracy > 0 ? Lang.T("准确率") + " " + Percent((float)run.Accuracy) : string.Empty;
        var textX = bar.xMax + 16;
        var textW = item.xMax - textX - 12 - (ww > 0 ? ww + 8 : 0);
        var result = ResultText(run) + "  ·  " + Lang.T("进度 {0}%", Mathf.RoundToInt(p * 100)) + (accuracy.Length > 0 ? "  ·  " + accuracy : string.Empty);
        Label(new Rect(textX, item.y, textW, item.height), Ellipsize(result, 13, textW), 13, Mix(color, Text, 0.4f));
        if (canWatch && _ui.Button(id + "w", new Rect(item.xMax - ww - 6, item.y + 4, ww, 32), watch, "play", ButtonKind.Ghost))
        {
            Close();
            ReplayController.StartFile(run.Path);
        }
    }

    /// <summary>这一局怎么结束的：通关、死在第几块（过载、同时按下的键过多另写原因）、中途退出。</summary>
    private static string ResultText(ReplaySummary run) => run.Result switch
    {
        "won" => Lang.T("已通关"),
        "died-overload" => Lang.T("死亡于第 {0} 块（{1}）", run.EndFloor, Lang.T("过载")),
        "died-multipress" => Lang.T("死亡于第 {0} 块（{1}）", run.EndFloor, Lang.T("同时按下的键过多")),
        _ when run.Died => Lang.T("死亡于第 {0} 块", run.EndFloor),
        _ => Lang.T("中途退出"),
    };

    /// <summary>观看刚才这一局的快捷键：点键帽后直接按新键（或从几个常用的里选）；按键框的键和打开设置窗口的键不能用。</summary>
    private void ReplayHotkeyRow(Settings s)
    {
        var taken = Array.ConvertAll(KeyLayout.Modes, k => KeyBindings.Split(s.KeyLabelsFor(k), k)).SelectMany(k => k).Append(s.SettingsHotkey).ToArray();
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

    /// <summary>首页「回放」拼板：最近一局（关卡、时间、进度条、结果）、自动保存开关和观看的快捷键。</summary>
    private void ReplayTile(Settings s, Rect r)
    {
        var last = ReplayLibrary.List(ReplayRecorder.ReplayFolder, 1).FirstOrDefault();
        if (last == null)
        {
            Label(new Rect(r.x, r.y, r.width, 40), Ellipsize(Lang.T("尚无回放。开启自动保存后，每一局结束时都会保存回放。"), 13, r.width), 13, Text3);
        }
        else
        {
            var title = last.Title.Length > 0 ? last.Title : System.IO.Path.GetFileNameWithoutExtension(last.LevelPath);
            var time = last.RecordedAt.ToLocalTime().ToString("MM-dd HH:mm", CultureInfo.InvariantCulture);
            var tw = Measure(time, 12, Face.Mono).x;
            Label(new Rect(r.x, r.y, r.width - tw - 12, 20), Ellipsize(Lang.T("最近一局：{0}", title), 13, r.width - tw - 12), 13, Text);
            Label(new Rect(r.xMax - tw, r.y, tw + 2, 20), time, 12, Text3, Face.Mono);
            var bar = new Rect(r.x, r.y + 28, r.width, 6);
            var color = last.Won ? Ok : last.Died ? Danger : Text3;
            var p = (float)last.Progress;
            Fill(bar, Border2, 3);
            Fill(new Rect(bar.x, bar.y, bar.width * p, bar.height), With(color, 0.85f), 3);
            if (last.Died)
            {
                Fill(new Rect(bar.x + (bar.width * p) - 1, bar.y - 5, 2, bar.height + 10), Danger, 1);
            }

            Label(new Rect(r.x, r.y + 38, r.width, 20), Ellipsize(ResultText(last), 12, r.width), 12, Mix(color, Text, 0.4f));
        }

        var y = r.yMax - 32;
        var hotkey = KeyBindings.Display(s.ReplayHotkey.Trim());
        var capW = Mathf.Max(40, Measure(hotkey, 12, Face.Mono, true).x + 18);
        var half = (r.width - 8) / 2;
        if (TileToggle("autoSaveReplays", new Rect(r.x, y, half, 32), "save", Lang.T("自动保存回放"), s.AutoSaveReplays))
        {
            s.AutoSaveReplays = !s.AutoSaveReplays;
        }

        var key = new Rect(r.xMax - half, y, half, 32);
        Fill(key, Surface2, 9);
        Stroke(key, Border, 1, 9);
        var cap = new Rect(key.x + 8, key.y + 6, capW, 20);
        Fill(cap, Surface3, 5);
        Label(cap, hotkey, 12, Text2, Face.Mono, true, TextAnchor.MiddleCenter);
        Label(new Rect(cap.xMax + 8, key.y, key.width - capW - 20, key.height), Ellipsize(Lang.T("观看刚才这一局"), 13, key.width - capW - 20), 13, Text2);
    }
}
