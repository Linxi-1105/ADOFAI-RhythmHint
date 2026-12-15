using System.Collections.Generic;
using UnityEngine;
using static RhythmHint.WindowSkin;

namespace RhythmHint;

/// <summary>
/// 曲库顶部的「估算全部难度」（见 <see cref="LibraryEstimator"/>）：只在显示估算难度、还有没估算的关卡时出现；
/// 点了以后变成进度条「已估算 12 / 38」，右边一个叉可取消；算完后进度条淡出、按钮恢复。估算照常标「试验性」（列表里的难度图标本来就跟着估算难度开关）。
/// </summary>
internal sealed partial class EditorLayer
{
    private readonly LibraryEstimator _estimator = new();
    private readonly List<string> _unestimated = new();

    private void EstimateAll(Rect at)
    {
        _estimator.Poll((path, stats) => _library.Remember(path, stats), Now);
        if (!Main.Settings.ShowDifficulty)
        {
            return;
        }

        var cy = at.center.y;
        if (_estimator.Running || Now - _estimator.FinishedAt < 1.2f)
        {
            // 进度条：完成后停 0.8 秒再淡出
            var a = _estimator.Running ? 1 : 1 - Mathf.Clamp01((Now - _estimator.FinishedAt - 0.8f) / 0.4f);
            var saved = Alpha;
            Alpha = saved * a;
            var label = Lang.T("已估算 {0} / {1}", _estimator.Done, _estimator.Total);
            var lw = Measure(label, 13).x;
            var r = new Rect(at.x, cy - 18, 160 + lw + 60, 36);
            Fill(r, With(Color.white, 0.05f), 12);
            var bar = new Rect(r.x + 14, cy - 2, 140, 4);
            Fill(bar, With(Color.white, 0.1f), 2);
            var k = _estimator.Total > 0 ? (float)_estimator.Done / _estimator.Total : 1;
            var shown = Motion.Reduced ? k : Motion.Animate("ed:estbar", k, Motion.Feedback);
            Fill(new Rect(bar.x, bar.y, bar.width * shown, bar.height), Ok, 2);
            Label(new Rect(bar.xMax + 12, r.y, lw + 4, r.height), label, 13, Text2);
            if (_estimator.Running)
            {
                var x = new Rect(r.xMax - 34, cy - 12, 24, 24);
                var h = _ui.Hover("estx", x);
                Icon(x.center, 13, "close", Mix(Text3, Danger, h));
                _ui.KeyTip("estx", x, Lang.T("取消估算"));
                if (_ui.Click(x))
                {
                    _estimator.Cancel();
                }
            }

            Alpha = saved;
            return;
        }

        _unestimated.Clear();
        foreach (var level in _library.Levels)
        {
            if (_library.StatsOf(level.Path).Tier <= 0 && !_library.NoHits(level.Path)) // 没有要按的砖的关卡估算过了，不再重算
            {
                _unestimated.Add(level.Path);
            }
        }

        if (_unestimated.Count == 0)
        {
            return;
        }

        var text = Lang.T("估算全部难度");
        var w = Measure(text, 14).x + 52;
        var b = new Rect(at.x, cy - 20, w, 40);
        var hover = _ui.Hover("estall", b);
        var clicked = _ui.Click(b, out var pressed);
        var body = pressed ? new Rect(b.x, b.y + 1, b.width, b.height) : b;
        Fill(body, With(Color.white, 0.06f * hover), 12);
        Icon(new Vector2(body.x + 21, body.center.y), 16, "gauge", Mix(Text2, Text, hover));
        Label(new Rect(body.x + 38, body.y, w - 38, body.height), text, 14, Mix(Text2, Text, hover));
        _ui.KeyTip("estall", b, Lang.T("在后台估算 {0} 首尚未估算的关卡，可照常浏览和编辑", _unestimated.Count));
        if (clicked)
        {
            _estimator.Start(_unestimated);
        }
    }
}
