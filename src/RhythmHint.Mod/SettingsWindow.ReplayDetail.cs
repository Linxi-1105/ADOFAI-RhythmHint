using System;
using System.Collections.Generic;
using System.Globalization;
using RhythmHint.Core;
using UnityEngine;
using static RhythmHint.WindowSkin;

namespace RhythmHint;

/// <summary>
/// 设置窗口回放库的右栏：选中这一局的详情（结果、录制时间、进度条、准确率、进度、歌曲时间、倍速）和按钮
/// （从死亡前几秒观看、从头观看、保留、删除、在文件夹中显示；没存成文件的那一局可保存）。2026-12-14 回放页重做。
/// 动效：换一局时内容淡入上浮、进度条从起点长出来、准确率和进度从 0 数上去；保留按钮的描边淡入淡出；
/// 删除点一次变红色确认、底下 3 秒倒计时条；删掉的那一行在中间一栏收起（影子），下面的行滑上来。
/// </summary>
internal sealed partial class SettingsWindow
{
    private const float GhostTime = 0.28f;

    private string _replayConfirm = string.Empty; // 「删除」点了一次、等确认的那一局
    private float _replayConfirmUntil;
    private string _replayDetailKey = string.Empty; // 右栏现在显示的是哪一局（变了就淡入）

    // 刚删掉的那一局：在中间一栏原来的位置收起（文件已经删了，这只是画出来的影子）
    private ReplaySummary? _replayGhost;
    private int _replayGhostIndex;
    private float _replayGhostAt;

    /// <summary>影子收起到几成（0–1，缓入缓出）。</summary>
    private float GhostProgress()
    {
        var t = Mathf.Clamp01((Time.unscaledTime - _replayGhostAt) / GhostTime);
        return t * t * (3 - (2 * t));
    }

    /// <summary>这一关正在收起的影子；收完了、换了一关、它又出现在列表里（删除失败）时为 null。</summary>
    private ReplaySummary? GhostFor(ReplayLevel level, List<ReplaySummary> list)
    {
        if (_replayGhost == null || Time.unscaledTime - _replayGhostAt >= GhostTime)
        {
            _replayGhost = null;
            return null;
        }

        return SamePath(_replayGhost.LevelPath, level.LevelPath) && !list.Exists(r => RunId(r) == RunId(_replayGhost)) ? _replayGhost : null;
    }

    /// <summary>收起中的影子：高度一路缩到 0（超出部分裁掉），内容淡出、往左滑走，不能点。</summary>
    private void GhostRow(ReplaySummary run, float height)
    {
        var row = _ui.Take(height);
        if (height < 0.5f)
        {
            return;
        }

        var k = GhostProgress();
        var saved = Alpha;
        Alpha *= (1 - k) * (1 - k);
        GUI.BeginGroup(new Rect(row.x, row.y, row.width, height));
        RunContent(new Rect(-24 * k, 0, row.width, RunRowHeight), run, false, false, 0, 0, false);
        GUI.EndGroup();
        Alpha = saved;
    }

    private void DetailPane(Rect r, ReplaySummary? run, Settings s, Overlay overlay)
    {
        Pane(r);
        if (run == null)
        {
            Label(r, Lang.T("选择一局后在此查看详情。"), 13, Text3, anchor: TextAnchor.MiddleCenter);
            return;
        }

        if (_replayDetailKey != RunId(run))
        {
            _replayDetailKey = RunId(run);
            Motion.Set("replay:detail:in", 0);
            Motion.Set("replay:detail:grow", 0);
        }

        var appear = Motion.Ease("replay:detail:in", 1, 0.35f);
        var grow = Motion.Ease("replay:detail:grow", 1, 0.7f);
        var x = r.x + 16;
        var w = r.width - 32;
        var buttons = DetailActions(new Rect(x, r.y, w, r.height - 14), run, s, overlay);

        var saved = Alpha;
        Alpha *= appear;
        var y = r.y + 16 + ((1 - appear) * 8);
        var result = EndText(run);
        var resultH = Mathf.Min(WrappedHeight(result, 18, w), 50);
        Label(new Rect(x, y, w, resultH), result, 18, ResultColor(run), bold: true, wrap: true, anchor: TextAnchor.UpperLeft);
        y += resultH + 4;

        var recorded = Lang.T("录制于 {0}", run.RecordedAt.ToLocalTime().ToString("MM-dd HH:mm", CultureInfo.InvariantCulture));
        var tx = x + Measure(recorded, 13).x + 10;
        Label(new Rect(x, y, w, 22), recorded, 13, Text3);
        foreach (var tag in DetailTags(run))
        {
            if (tx + Measure(tag, 11, Face.Body, true).x + 14 > x + w)
            {
                break;
            }

            tx += Ui.Tag(new Vector2(tx, y + 1), tag, _ui.Hue) + 6;
        }

        y += 34;
        DetailTimeline(new Rect(x, y, w, 8), run, grow);
        y += 46;
        if (y + 116 <= buttons - 10)
        {
            DetailStats(new Rect(x, y, w, 116), run, grow); // 矮屏幕上放不下时不画四格数字，不压到按钮上
        }

        Alpha = saved;
    }

    private static IEnumerable<string> DetailTags(ReplaySummary run)
    {
        if (run.Path.Length == 0)
        {
            yield return Lang.T("未保存");
        }

        if (run.Keep)
        {
            yield return Lang.T("已保留");
        }

        if (Math.Abs(run.Speed - 1) > 1e-3)
        {
            yield return Lang.T("{0} 倍速", run.Speed.ToString("0.##", CultureInfo.InvariantCulture));
        }
    }

    /// <summary>详情里的进度条：从检查点开始的那一块有一道灰色刻度，死亡处一道红线；下面写从哪里开始、到第几块、一共几块。grow 是长出来的动画。</summary>
    private static void DetailTimeline(Rect bar, ReplaySummary run, float grow)
    {
        ProgressBar(bar, run, 5, grow);
        if (run.StartFloor > 0)
        {
            Fill(new Rect(bar.x + (bar.width * (float)run.StartProgress) - 1, bar.y - 4, 2, bar.height + 8), Text2, 1);
        }

        var from = run.StartFloor > 0 ? Lang.T("从第 {0} 块开始", run.StartFloor) : Lang.T("从头开始");
        Label(new Rect(bar.x, bar.yMax + 6, bar.width, 18), from, 12, Text3);
        if (run.FloorCount > 1)
        {
            Label(new Rect(bar.x, bar.yMax + 6, bar.width, 18), Lang.T("到第 {0} 块，共 {1} 块", run.EndFloor, run.FloorCount - 1), 12, Text3,
                anchor: TextAnchor.MiddleRight);
        }
    }

    /// <summary>四格数字：准确率、进度、歌曲时间（结束时 / 全长）、倍速。换一局时准确率和进度从 0 数上去（grow）。</summary>
    private static void DetailStats(Rect r, ReplaySummary run, float grow)
    {
        var count = grow * grow * (3 - (2 * grow));
        var song = run.SongLength > 0 ? Clock(run.EndT) + " / " + Clock(run.SongLength) : Clock(run.EndT);
        var stats = new[]
        {
            (Lang.T("准确率"), run.Accuracy > 0 ? (run.Accuracy * 100 * count).ToString("0.00", CultureInfo.InvariantCulture) + "%" : "—"),
            (Lang.T("进度"), Mathf.RoundToInt((float)run.Progress * 100 * count) + "%"),
            (Lang.T("歌曲时间"), song),
            (Lang.T("倍速"), Lang.T("{0} 倍", run.Speed.ToString("0.##", CultureInfo.InvariantCulture))),
        };
        var cw = (r.width - 8) / 2;
        for (var i = 0; i < stats.Length; i++)
        {
            var cell = new Rect(r.x + ((i % 2) * (cw + 8)), r.y + ((i / 2) * 62), cw, 54);
            Fill(cell, Well, 10);
            Stroke(cell, Border, 1, 10);
            Label(new Rect(cell.x + 10, cell.y + 6, cell.width - 20, 18), stats[i].Item1, 12, Text3);
            Label(new Rect(cell.x + 10, cell.y + 24, cell.width - 20, 24), Ellipsize(stats[i].Item2, 15, cell.width - 20, Face.Mono, true), 15, Text, Face.Mono, true);
        }
    }

    private static string Clock(double seconds)
    {
        var s = Math.Max(0, (int)Math.Round(seconds));
        return (s / 60).ToString(CultureInfo.InvariantCulture) + ":" + (s % 60).ToString("00", CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// 详情底部的按钮，从下往上排：提示（↑ ↓ 选择、Enter 观看；有操作结果时换成结果）、保留 / 删除 / 在文件夹中显示（没存的局是「保存这一局」）、
    /// 第二种观看方式、主按钮。死亡的局两种都有：从死亡前几秒（秒数按设置，设置是从头时用 10 秒）和从头（从检查点开始的局是从那一块）；
    /// 主按钮是设置选的那一种。通关、中途退出的局只有从头观看。按钮位置固定在底部，换一局时不跟着动。
    /// 返回这一叠按钮的上边（上面的内容不能画过这里）。
    /// </summary>
    private float DetailActions(Rect r, ReplaySummary run, Settings s, Overlay overlay)
    {
        // 最底下一行：平时是键盘提示，操作完换成结果（同一块地方，高 34，单行的结果正好放下；
        // 原来结果框比提示行高，顶到上面的保留 / 删除一行，2026-12-14 用户截图）
        var bottom = r.yMax;
        var hint = new Rect(r.x, bottom - 34, r.width, 34);
        var shown = _ui.FeedbackAt(overlay.Feedback, "replay", hint);
        var saved = Alpha;
        Alpha *= 1 - shown;
        Label(hint, Lang.T("可按 ↑ ↓ 键选择，按 Enter 键观看。"), 12, Text3, anchor: TextAnchor.MiddleCenter);
        Alpha = saved;

        var row = new Rect(r.x, hint.y - 10 - 38, r.width, 38);
        if (run.Path.Length == 0)
        {
            if (_ui.Button("replaySave", row, Lang.T("保存这一局"), "save"))
            {
                var ok = ReplayRecorder.SaveLast();
                _replayRunsAt = float.NegativeInfinity;
                overlay.Feedback.Show("replay", ok ? Lang.M("已保存这一局。") : Lang.M("无法保存，详见日志。"), !ok, Time.unscaledTime);
            }
        }
        else
        {
            FileButtons(row, run, overlay);
        }

        var deathFirst = s.ReplayStartSeconds > 0;
        var seconds = deathFirst ? s.ReplayStartSeconds : 10;
        var death = Lang.T("从死亡前 {0} 秒观看", seconds);
        var start = run.StartFloor > 0 ? Lang.T("从第 {0} 块观看", run.StartFloor) : Lang.T("从头观看");

        // 第二个观看按钮：死亡的局才有；换到通关的局时淡出、主按钮滑下来占它的位置
        var second = Motion.Ease("replay:second", run.Died ? 1 : 0, 0.2f);
        var secondRect = new Rect(r.x, row.y - 8 - 40, r.width, 40);
        if (second > 0.01f)
        {
            var before = Alpha;
            Alpha *= second;
            if (_ui.Button("replayWatch2", secondRect, deathFirst ? start : death) && run.Died)
            {
                Watch(run, deathFirst ? 0 : seconds);
            }

            Alpha = before;
        }

        var primary = new Rect(r.x, row.y - 8 - 42 - (48 * second), r.width, 42);
        _ui.Mark("watchlast", primary); // 「遇到问题」的「查看刚才的失误」跳到这里
        var primaryDeath = run.Died && deathFirst;
        if (_ui.Button("replayWatch", primary, primaryDeath ? death : start, "play", ButtonKind.Primary))
        {
            Watch(run, primaryDeath ? seconds : 0);
        }

        return primary.y;
    }

    /// <summary>有文件的一局：保留（标上后自动清理时不删）、删除（点一次变红色确认，3 秒内再点才删，进回收站）、在文件夹中显示。</summary>
    private void FileButtons(Rect row, ReplaySummary run, Overlay overlay)
    {
        var folder = new Rect(row.xMax - 40, row.y, 40, row.height);
        var w = (row.width - 40 - 16) / 2;
        var keep = new Rect(row.x, row.y, w, row.height);
        var delete = new Rect(keep.xMax + 8, row.y, w, row.height);

        if (_ui.Button("replayKeep", keep, run.Keep ? Lang.T("已保留") : Lang.T("保留"), "flag"))
        {
            if (ReplayLibrary.SetKeep(run.Path, !run.Keep))
            {
                run.Keep = !run.Keep;
                _replayRunsAt = float.NegativeInfinity;
            }
            else
            {
                Main.Mod.Logger.Warning($"回放：改不了 {run.Path} 的保留标记（文件读写失败）");
                overlay.Feedback.Show("replay", Lang.M("无法修改回放文件。"), true, Time.unscaledTime);
            }
        }

        var kept = Motion.Ease("replay:keep:" + run.Path, run.Keep ? 1 : 0, 0.18f);
        if (kept > 0.01f)
        {
            Fill(keep, With(_ui.Hue, 0.1f * kept), 8);
            Stroke(keep, With(_ui.Hue, 0.6f * kept), 1, 8);
        }

        _ui.Mark("replaydelete", delete);
        var confirming = _replayConfirm == run.Path && Time.unscaledTime < _replayConfirmUntil;
        if (_ui.Button("replayDelete", delete, confirming ? Lang.T("确认删除") : Lang.T("删除"), "trash", confirming ? ButtonKind.Danger : ButtonKind.Normal))
        {
            if (confirming)
            {
                DeleteRun(run, overlay);
            }
            else
            {
                _replayConfirm = run.Path;
                _replayConfirmUntil = Time.unscaledTime + 3f;
            }
        }

        if (confirming)
        {
            var left = Mathf.Clamp01((_replayConfirmUntil - Time.unscaledTime) / 3f);
            Fill(new Rect(delete.x + 8, delete.yMax - 4, (delete.width - 16) * left, 2), new Color(1f, 0.48f, 0.48f), 1);
        }

        if (_ui.Button("replayReveal", folder, string.Empty, "folder"))
        {
            Browser.Reveal(run.Path);
        }
    }

    /// <summary>删掉选中的这一局（马上删文件），中间一栏留一个收起的影子；选中改成它下面一局（没有就上面一局）。</summary>
    private void DeleteRun(ReplaySummary run, Overlay overlay)
    {
        _replayConfirm = string.Empty;
        var index = _replayShown.FindIndex(r => RunId(r) == RunId(run));
        var next = index + 1 < _replayShown.Count ? _replayShown[index + 1] : index > 0 ? _replayShown[index - 1] : null;
        if (!ReplayRecorder.Delete(run.Path, out var recycled))
        {
            overlay.Feedback.Show("replay", Lang.M("无法删除回放文件。"), true, Time.unscaledTime);
            return;
        }

        Main.Mod.Logger.Log($"回放：已删除 {run.Path}（{(recycled ? "移到回收站" : "直接删除")}）");
        _replayGhost = run;
        _replayGhostIndex = Math.Max(0, index);
        _replayGhostAt = Time.unscaledTime;
        _replayRun = next != null ? RunId(next) : string.Empty;
        _replayRunsAt = float.NegativeInfinity;
        overlay.Feedback.Show("replay", recycled ? Lang.M("已将回放移到回收站。") : Lang.M("已删除回放。"), false, Time.unscaledTime);
    }

    /// <summary>观看这一局：关掉窗口再开始（不在那一关时先载入那一关）。startSeconds：从死亡前几秒开始，0 从头。</summary>
    private void Watch(ReplaySummary run, int startSeconds)
    {
        Close();
        if (run.Path.Length == 0)
        {
            ReplayController.StartRecording(ReplayRecorder.Last, startSeconds);
        }
        else
        {
            ReplayController.StartFile(run.Path, startSeconds);
        }
    }
}
