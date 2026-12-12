using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using RhythmHint.Core;
using UnityEngine;
using static RhythmHint.WindowSkin;

namespace RhythmHint;

/// <summary>
/// 设置窗口：回放这一类（试验性，2.0.0 起；回放本身见 Mod 的 Replay/）。2026-12-09 用户要求整页重做（示意图在共享笔记「回放页-方案」「回放页-方案2」）：
/// 上面两列，左边保存（自动保存、每关保留几局），右边观看（快捷键；死亡、通关画面上的观看按钮开关，2026-12-09 用户：按钮挡字、要能关掉）（回放中的按键说明用户嫌把卡片拉长，去掉了，
/// 改在回放播放条的按钮悬停时提示）。打开回放文件夹和已存几局放在页头右上角（2026-12-09 用户：这样两边卡片就齐平了；
/// 页头原来的快捷键小标签去掉，快捷键卡片里就写着）；下面回放库：按结果筛选、两种排序，按关卡分组，组可以折叠、组头写局数和最好成绩，
/// 每一局一张卡片，点卡片观看（不在那一关时先载入那一关），右上角的旗子标「保留」（自动清理时不删）。
/// 代表回放的图标统一是播放键（用户：原来的看不懂）。首页另有「最近一局」拼板，「遇到问题」里有「查看刚才的失误」。
/// </summary>
internal sealed partial class SettingsWindow
{
    private const int LibraryGroups = 40;
    private const int LibraryRunsPerGroup = 6;
    private const int RunColumns = 3;
    private const float RunCardHeight = 118;
    private const float RunGap = 10;

    /// <summary>「每关保留最近的回放」的几档（0 = 不清理）。</summary>
    private static readonly int[] PerLevelChoices = { 0, 20, 50, 100 };

    private readonly KeyRecorder _replayKeyRecorder = new();
    private bool _recordingReplayKey;
    private string _replayRefused = string.Empty;
    private float _replayRefusedUntil;

    // 回放库每秒读一次（列文件夹、按修改时间取缓存的概要），不每帧读
    private IReadOnlyList<ReplaySummary> _replayRuns = Array.Empty<ReplaySummary>();
    private float _replayRunsAt = float.NegativeInfinity;

    // 回放库的筛选、排序、哪些组展开着、哪些组显示全部（只在这次运行里记着）
    private int _replayFilter;
    private int _replaySort;
    private readonly Dictionary<string, bool> _replayOpen = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _replayShowAll = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>正在录观看回放的快捷键（游戏这时收不到按键）。</summary>
    private bool RecordingReplayKey => _recordingReplayKey && GameInputBlock.Ready;

    /// <summary>现在在自制关卡里时那一关的文件，不在关卡里为空（回放库里给这一关标「当前关卡」）。</summary>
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

    private void ReplayPage(Settings s)
    {
        var runs = ReplayRuns();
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

        if (!AsyncInputOn())
        {
            _ui.Hint(Lang.T("回放须开启游戏的异步输入。"));
        }

        _ui.EndCard();

        _ui.NextColumn();
        _ui.BeginCard("replayKeys", "play", Lang.T("观看"), stretch: true);
        ReplayHotkeyRow(s);
        s.ShowReplayButton = _ui.Switch("replaybutton", "play", Lang.T("在结算画面显示观看按钮"),
            BySentence(Lang.T("关闭后仍可按快捷键观看刚才这一局。"), RowTextWidth(44)), s.ShowReplayButton);
        _ui.EndCard();
        _ui.EndColumns();

        LibraryCard(s, runs);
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
    /// 回放库：上面一排筛选（全部、通关、死亡、从检查点开始、已保留）和排序（最新在前、准确率高在前），
    /// 下面按关卡分组（最近玩过的关卡在前）。默认只展开最近的一组和现在所在的这一关，其余收起，点组头展开；每组先列 6 局，多的点「显示其余」。
    /// 自动保存关着时，刚才这一局只在内存里，放在最上面单独一组。
    /// </summary>
    private void LibraryCard(Settings s, IReadOnlyList<ReplaySummary> runs)
    {
        _ui.BeginCard("library", "play", Lang.T("回放库"), note: Lang.T("按关卡分组，新的在前。"));
        var top = _ui.Y;
        var canWatch = ReplayPatches.PlayReady;
        var unsaved = UnsavedLast(s, runs);
        if (runs.Count == 0 && unsaved == null)
        {
            _ui.Hint(Lang.T("尚无回放。开启自动保存后，每一局结束时都会保存回放。"));
            _ui.Mark("replaylib", new Rect(_ui.X, top, _ui.Width, _ui.Y - top));
            _ui.EndCard();
            return;
        }

        LibraryTools();
        if (unsaved != null && _replayFilter == 0)
        {
            GroupHeader("unsaved", unsaved.DisplayTitle, Lang.T("刚才这一局"), false, null, null, null);
            if (RunCards("unsaved", new[] { unsaved }, canWatch, true) == 0)
            {
                Close();
                ReplayController.StartLast();
            }
        }

        var filtered = runs.Where(MatchesFilter).ToList();
        if (filtered.Count == 0)
        {
            _ui.Hint(Lang.T("没有符合条件的回放。"));
        }

        var here = CurrentReplayLevel;
        var groups = filtered.GroupBy(run => run.LevelPath, StringComparer.OrdinalIgnoreCase).Take(LibraryGroups).ToList();
        for (var g = 0; g < groups.Count; g++)
        {
            var key = groups[g].Key;
            var group = Sorted(groups[g]).ToList();
            var all = runs.Where(run => string.Equals(run.LevelPath, key, StringComparison.OrdinalIgnoreCase)).ToList();
            var title = group[0].DisplayTitle.Length > 0 ? group[0].DisplayTitle : System.IO.Path.GetFileNameWithoutExtension(key);
            var current = here.Length > 0 && string.Equals(key, here, StringComparison.OrdinalIgnoreCase);
            var open = _replayOpen.TryGetValue(key, out var remembered) ? remembered : g == 0 || current;
            if (GroupHeader("g" + g, title, null, current, Lang.T("{0} 局", group.Count), BestText(all), open))
            {
                _replayOpen[key] = open = !open;
            }

            if (!open)
            {
                continue;
            }

            var showAll = _replayShowAll.Contains(key);
            var shown = showAll ? group : group.Take(LibraryRunsPerGroup).ToList();
            var newest = unsaved == null && g == 0 && _replaySort == 0 && _replayFilter == 0;
            var picked = RunCards("g" + g, shown, canWatch, newest);
            if (picked >= 0)
            {
                Close();
                ReplayController.StartFile(shown[picked].Path);
            }

            if (group.Count > LibraryRunsPerGroup)
            {
                var more = showAll ? Lang.T("只显示最近 {0} 局", LibraryRunsPerGroup) : Lang.T("显示其余 {0} 局", group.Count - LibraryRunsPerGroup);
                var row = _ui.Take(40);
                var b = new Rect(row.x + Ui.Pad, row.y + 2, Ui.ButtonWidth(more, showAll ? "minus" : "plus"), 34);
                if (_ui.Button("more" + g, b, more, showAll ? "minus" : "plus"))
                {
                    if (!_replayShowAll.Remove(key))
                    {
                        _replayShowAll.Add(key);
                    }
                }

                _ui.Gap(6);
            }
        }

        _ui.Mark("replaylib", new Rect(_ui.X, top, _ui.Width, _ui.Y - top));
        _ui.EndCard();
    }

    /// <summary>筛选和排序：一排两个分段选择，左边筛选、右边排序。</summary>
    private void LibraryTools()
    {
        var filters = new[] { Lang.T("全部"), Lang.T("通关"), Lang.T("死亡"), Lang.T("从检查点开始"), Lang.T("已保留") };
        var sorts = new[] { Lang.T("最新在前"), Lang.T("准确率高在前") };
        var row = _ui.Take(52);
        Fill(new Rect(row.x + 1, row.y + 2, row.width - 2, 1), With(Color.white, 0.045f));
        var fw = Ui.SegmentedWidth(filters);
        var sw = Ui.SegmentedWidth(sorts);
        _replayFilter = _ui.Segmented("replayFilter", new Rect(row.x + Ui.Pad, row.y + 10, fw, 34), filters, _replayFilter);
        _replaySort = _ui.Segmented("replaySort", new Rect(row.xMax - Ui.Pad - sw, row.y + 10, sw, 34), sorts, _replaySort);
    }

    private bool MatchesFilter(ReplaySummary run) => _replayFilter switch
    {
        1 => run.Won,
        2 => run.Died,
        3 => run.StartFloor > 0,
        4 => run.Keep,
        _ => true,
    };

    private IEnumerable<ReplaySummary> Sorted(IEnumerable<ReplaySummary> runs) => _replaySort == 1
        ? runs.OrderByDescending(run => run.Won).ThenByDescending(run => run.Accuracy).ThenByDescending(run => run.RecordedAt)
        : runs; // 回放库本来就是新的在前

    /// <summary>一关的最好成绩：通关过的写准确率最高的那一局，没通关过写最远到第几块。</summary>
    private static string BestText(IReadOnlyList<ReplaySummary> runs)
    {
        var won = runs.Where(run => run.Won).OrderByDescending(run => run.Accuracy).FirstOrDefault();
        if (won != null)
        {
            return Lang.T("最好成绩：{0}", Lang.T("已通关") + " " + (won.Accuracy * 100).ToString("0.00", CultureInfo.InvariantCulture) + "%");
        }

        var far = runs.Where(run => run.Died).OrderByDescending(run => run.EndFloor).FirstOrDefault();
        return far != null ? Lang.T("最好成绩：{0}", Lang.T("最远到第 {0} 块", far.EndFloor)) : string.Empty;
    }

    /// <summary>自动保存关着时刚才这一局（没有文件），已经在回放库里的不算。</summary>
    private static ReplaySummary? UnsavedLast(Settings s, IReadOnlyList<ReplaySummary> runs)
    {
        var last = ReplayRecorder.Last;
        if (last == null || s.AutoSaveReplays)
        {
            return null;
        }

        var saved = runs.Any(run => string.Equals(run.LevelPath, last.LevelPath, StringComparison.OrdinalIgnoreCase)
            && Math.Abs((run.RecordedAt.ToUniversalTime() - last.RecordedAt.ToUniversalTime()).TotalSeconds) < 1);
        return saved ? null : ReplaySummary.Of(last);
    }

    /// <summary>
    /// 一组的标题行：折叠箭头（open 为 null 时不能折叠）、关卡名、「当前关卡」或别的标签、局数，右边最好成绩。整行能点，返回这一帧有没有被点。
    /// </summary>
    private bool GroupHeader(string id, string title, string? tag, bool current, string? count, string? best, bool? open)
    {
        var head = _ui.Take(46);
        var clicked = open != null && _ui.Click(head);
        var hover = open != null ? _ui.Hover("gh:" + id, head) : 0;
        Fill(new Rect(head.x + 1, head.y + 2, head.width - 2, 1), With(Color.white, 0.045f));
        Fill(new Rect(head.x + 1, head.y + 4, head.width - 2, head.height - 6), With(Color.white, 0.025f * hover), 9);
        var x = head.x + Ui.Pad;
        if (open is bool isOpen)
        {
            var turn = Motion.Ease("replay:group:" + id, isOpen ? 180 : 0, 0.25f);
            Icon(new Vector2(x + 7, head.y + 25), 16, "chev", Mix(Text3, Text, hover), turn);
            x += 22;
        }

        var tagText = current ? Lang.T("当前关卡") : tag;
        var tagW = tagText != null ? Measure(tagText, 11, Face.Body, true).x + 24 : 0;
        var cw = count != null ? Ui.ChipWidth(count) + 8 : 0;
        var bestW = string.IsNullOrEmpty(best) ? 0 : Mathf.Min(Measure(best!, 13).x + 4, head.width * 0.4f);
        var tw = head.xMax - Ui.Pad - bestW - 16 - x - tagW - cw - 12;
        var name = Ellipsize(title, 15, tw, Face.Body, true);
        Label(new Rect(x, head.y + 13, tw, 24), name, 15, Text, bold: true);
        x += Measure(name, 15, Face.Body, true).x + 10;
        if (tagText != null)
        {
            x += Ui.Tag(new Vector2(x, head.y + 15), tagText, current ? Ok : _ui.Hue) + 8;
        }

        if (count != null)
        {
            Ui.Chip(new Vector2(x, head.y + 13), count);
        }

        if (bestW > 0)
        {
            Label(new Rect(head.xMax - Ui.Pad - bestW, head.y + 13, bestW, 24), Ellipsize(best!, 13, bestW), 13, Text3, anchor: TextAnchor.MiddleRight);
        }

        return clicked;
    }

    /// <summary>一组的卡片，每行三张。返回这一帧被点的那张的序号，没点为 -1。</summary>
    private int RunCards(string id, IReadOnlyList<ReplaySummary> runs, bool canWatch, bool newest)
    {
        var picked = -1;
        var width = (_ui.Width - (Ui.Pad * 2) - (RunGap * (RunColumns - 1))) / RunColumns;
        for (var i = 0; i < runs.Count; i += RunColumns)
        {
            var row = _ui.Take(RunCardHeight + RunGap);
            for (var j = 0; j < RunColumns && i + j < runs.Count; j++)
            {
                var r = new Rect(row.x + Ui.Pad + ((width + RunGap) * j), row.y, width, RunCardHeight);
                if (RunCard(id + "_" + (i + j), r, runs[i + j], canWatch, newest && i + j == 0))
                {
                    picked = i + j;
                }
            }
        }

        _ui.Gap(6);
        return picked;
    }

    /// <summary>
    /// 一局一张卡片：时间（标了保留的写「已保留」）、怎么结束的、从哪里开始、进度条（从检查点开始的从那一块画起，死亡处一道红线）、进度和准确率。
    /// 整张卡片都能点，右上角的播放键提示能看；播放键左边的旗子标或取消「保留」（有文件的才有）。悬停时描上这一页的金色。
    /// </summary>
    private bool RunCard(string id, Rect r, ReplaySummary run, bool canWatch, bool newest)
    {
        // 旗子先处理：它在卡片里面，先吃掉点击，卡片就不会跟着打开回放
        var flag = new Rect(r.xMax - 14 - 34 - 6 - 28, r.y + 15, 28, 28);
        var hasFile = run.Path.Length > 0;
        if (hasFile && _ui.Click(flag))
        {
            if (ReplayLibrary.SetKeep(run.Path, !run.Keep))
            {
                run.Keep = !run.Keep;
                _replayRunsAt = float.NegativeInfinity;
            }
            else
            {
                Main.Mod.Logger.Warning($"回放：改不了 {run.Path} 的保留标记（文件读写失败）");
            }
        }

        var hover = canWatch ? _ui.Hover(id, r) : 0;
        var pressed = false;
        var clicked = canWatch && _ui.Click(r, out pressed);
        var card = pressed ? new Rect(r.x, r.y + 1, r.width, r.height) : r;
        Fill(card, Mix(Surface2, Mix(Surface2, _ui.Hue, 0.08f), hover), 12);
        Stroke(card, Mix(Border, With(_ui.Hue, 0.6f), hover), 1, 12);
        var x = card.x + 14;
        var w = card.width - 28;

        var time = run.RecordedAt.ToLocalTime().ToString("MM-dd HH:mm", CultureInfo.InvariantCulture);
        Label(new Rect(x, card.y + 10, 110, 22), time, 13, Text3, Face.Mono);
        var tagX = x + Measure(time, 13, Face.Mono).x + 8;
        if (newest)
        {
            tagX += Ui.Tag(new Vector2(tagX, card.y + 12), Lang.T("最近"), _ui.Hue) + 6;
        }

        if (run.Keep)
        {
            Ui.Tag(new Vector2(tagX, card.y + 12), Lang.T("已保留"), _ui.Hue);
        }

        if (hasFile)
        {
            var flagHover = _ui.Hover(id + ":flag", flag);
            var shownFlag = pressed ? new Rect(flag.x, flag.y + 1, flag.width, flag.height) : flag;
            if (flagHover > 0.01f)
            {
                Circle(shownFlag.center, 14, With(Color.white, 0.06f * flagHover));
            }

            Icon(shownFlag.center, 14, "flag", run.Keep ? _ui.Hue : Mix(Text3, Text, flagHover));
        }

        if (canWatch)
        {
            var center = new Vector2(card.xMax - 14 - 17, card.y + 12 + 17);
            Circle(center, 17, Mix(Surface3, _ui.Hue, hover));
            Icon(center, 15, "play", Mix(Text2, Ink, hover));
        }

        var color = run.Won ? Ok : run.Died ? Danger : Text3;
        var textW = w - 80;
        Label(new Rect(x, card.y + 34, textW, 24), Ellipsize(EndText(run), 15, textW, Face.Body, true), 15, Mix(color, Text, 0.35f), bold: true);
        var from = run.StartFloor > 0 ? Lang.T("从第 {0} 块开始", run.StartFloor) : Lang.T("从头开始");
        if (Math.Abs(run.Speed - 1) > 1e-3)
        {
            from = Lang.T("{0}，{1} 倍速", from, run.Speed.ToString("0.##", CultureInfo.InvariantCulture));
        }

        Label(new Rect(x, card.y + 58, w, 18), Ellipsize(from, 12, w), 12, Text3);

        var bar = new Rect(x, card.y + 84, w, 6);
        var p = (float)run.Progress;
        var p0 = Mathf.Min(p, (float)run.StartProgress); // 从检查点开始的一局，进度条从那一块画起
        Fill(bar, Border2, 3);
        Fill(new Rect(bar.x + (bar.width * p0), bar.y, bar.width * (p - p0), bar.height), With(color, 0.85f), 3);
        if (run.Died)
        {
            Fill(new Rect(bar.x + (bar.width * p) - 1, bar.y - 4, 2, bar.height + 8), Danger, 1);
        }

        var foot = new Rect(x, card.y + 94, w, 20);
        Label(foot, Lang.T("进度 {0}%", Mathf.RoundToInt(p * 100)), 12, Text3);
        if (run.Accuracy > 0)
        {
            var value = (run.Accuracy * 100).ToString("0.00", CultureInfo.InvariantCulture) + "%";
            var vw = Measure(value, 12, Face.Mono, true).x + 2;
            Label(new Rect(foot.xMax - vw, foot.y, vw, foot.height), value, 12, Text, Face.Mono, true);
            var label = Lang.T("准确率");
            var lw = Measure(label, 12).x + 2;
            Label(new Rect(foot.xMax - vw - 6 - lw, foot.y, lw, foot.height), label, 12, Text3);
        }

        return clicked;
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
        _ui.Mark("watchlast", _ui.LastRow); // 「遇到问题」的「查看刚才的失误」跳到这里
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
            var title = last.DisplayTitle.Length > 0 ? last.DisplayTitle : System.IO.Path.GetFileNameWithoutExtension(last.LevelPath);
            var time = last.RecordedAt.ToLocalTime().ToString("MM-dd HH:mm", CultureInfo.InvariantCulture);
            var tw = Measure(time, 12, Face.Mono).x;
            Label(new Rect(r.x, r.y, r.width - tw - 12, 20), Ellipsize(Lang.T("最近一局：{0}", title), 13, r.width - tw - 12), 13, Text);
            Label(new Rect(r.xMax - tw, r.y, tw + 2, 20), time, 12, Text3, Face.Mono);
            var bar = new Rect(r.x, r.y + 28, r.width, 6);
            var color = last.Won ? Ok : last.Died ? Danger : Text3;
            var p = (float)last.Progress;
            var p0 = Mathf.Min(p, (float)last.StartProgress);
            Fill(bar, Border2, 3);
            Fill(new Rect(bar.x + (bar.width * p0), bar.y, bar.width * (p - p0), bar.height), With(color, 0.85f), 3);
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
