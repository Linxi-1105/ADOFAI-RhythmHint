using System.Collections.Generic;

namespace RhythmHint.Core;

/// <summary>
/// 回放中「钉住判定」用：每注入一个按下，记住它的时间戳对应录制里第几个按键；游戏拿这个时间戳判定时，
/// 找到录制里这一下的判定，回放就按它判（倍速不是 1× 时游戏的判定窗口会变，同一下可能判出不同结果）。
/// 只在回放里用，正常游玩不受影响。
/// </summary>
public sealed class ReplayExpectations
{
    private readonly Dictionary<int, Queue<ReplayHit>> _byKey = new();

    private readonly Dictionary<long, List<int>> _keysAtTick = new();

    public ReplayExpectations(ReplayRecording recording)
    {
        foreach (var hit in recording.Hits)
        {
            if (hit.KeyIndex < 0 || JudgmentRules.FromGameName(hit.Margin) == null)
            {
                continue;
            }

            if (!_byKey.TryGetValue(hit.KeyIndex, out var queue))
            {
                _byKey[hit.KeyIndex] = queue = new Queue<ReplayHit>();
            }

            queue.Enqueue(hit);
        }
    }

    /// <summary>注入了第 keyIndex 个按键（按下），时间戳 tick。</summary>
    public void Injected(long tick, int keyIndex)
    {
        if (!_keysAtTick.TryGetValue(tick, out var keys))
        {
            _keysAtTick[tick] = keys = new List<int>();
        }

        keys.Add(keyIndex);
    }

    /// <summary>
    /// 游戏用时间戳 tick 判定要打第 floor 块砖的这一下：录制里这一下的判定。优先找同一块砖的，
    /// 找不到就取这个时间戳上第一个还没用掉的；都没有时 null（不钉，照游戏算）。
    /// </summary>
    public ReplayHit? Take(long tick, int floor)
    {
        if (!_keysAtTick.TryGetValue(tick, out var keys))
        {
            return null;
        }

        foreach (var key in keys)
        {
            if (_byKey.TryGetValue(key, out var queue) && queue.Count > 0 && queue.Peek().Floor == floor)
            {
                return queue.Dequeue();
            }
        }

        foreach (var key in keys)
        {
            if (_byKey.TryGetValue(key, out var queue) && queue.Count > 0)
            {
                return queue.Dequeue();
            }
        }

        return null;
    }

    /// <summary>跳转、重开时清掉注入记录（录制的判定从头再来，由调用方重新建）。</summary>
    public void ClearInjected() => _keysAtTick.Clear();
}
