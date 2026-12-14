using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using RhythmHint.Core;

namespace RhythmHint;

/// <summary>
/// 曲库的「估算全部难度」（2026-12-14 用户：做一个一键估算所有曲子的按钮，但不强制抢占前台，要能看到进度条）：
/// 不开游戏、不载入关卡，在一条低优先级的后台线程上逐首读关卡文件、算出每块砖的时间（<see cref="LevelTiming"/>）、估算难度（<see cref="DifficultyEstimator"/>），
/// 一次只算一首；主线程每帧取结果写进曲库（<see cref="LevelLibrary.Remember"/>，存进 level-stats.tsv，下次打开不用重算）。
/// 读不出来的关卡记为失败、接着算下一首，不中断。可以取消；离开编辑器后照常在后台算完（低优先级，不抢打歌的 CPU）。
/// </summary>
internal sealed class LibraryEstimator
{
    private readonly ConcurrentQueue<(string Path, LevelStats? Stats, string? Error)> _results = new();
    private Thread? _thread;
    private volatile bool _cancel;

    public int Total { get; private set; }

    public int Done { get; private set; }

    public int Failed { get; private set; }

    /// <summary>正在算（还有没算完的）。</summary>
    public bool Running => _thread != null && Done < Total;

    /// <summary>算完或取消的时刻（进度条淡出用）；还在算时为负无穷。</summary>
    public float FinishedAt { get; private set; } = float.NegativeInfinity;

    /// <summary>开始估算这些关卡（已经在算时不重复开）。</summary>
    public void Start(IReadOnlyList<string> paths)
    {
        if (Running || paths.Count == 0)
        {
            return;
        }

        _cancel = false;
        Total = paths.Count;
        Done = 0;
        Failed = 0;
        FinishedAt = float.NegativeInfinity;
        var list = new List<string>(paths);
        _thread = new Thread(() => Work(list)) { IsBackground = true, Priority = ThreadPriority.BelowNormal, Name = "RhythmHint difficulty" };
        _thread.Start();
    }

    public void Cancel()
    {
        _cancel = true;
    }

    /// <summary>主线程每帧调用：取出算好的结果交给 <paramref name="store"/>；算完、取消后记下时刻。</summary>
    public void Poll(Action<string, LevelStats> store, float now)
    {
        while (_results.TryDequeue(out var r))
        {
            Done++;
            if (r.Stats is { } stats)
            {
                store(r.Path, stats);
            }
            else
            {
                Failed++;
                if (r.Error != null)
                {
                    Main.Mod.Logger.Warning($"曲库：估算 {r.Path} 出错，已跳过：{r.Error}");
                }
            }
        }

        if (_thread != null && (Done >= Total || (_cancel && !_thread.IsAlive)))
        {
            _thread = null;
            FinishedAt = now;
            Main.Mod.Logger.Log($"曲库：估算难度完成 {Done - Failed} 首，读不出 {Failed} 首" + (_cancel ? "（已取消）" : string.Empty));
        }
    }

    private void Work(List<string> paths)
    {
        foreach (var path in paths)
        {
            if (_cancel)
            {
                return;
            }

            // 每一首都接住全部异常：一张怪谱出错只算这一首失败，接着算下一首（原来只接住读文件和解析的异常，
            // 别的异常会让线程直接结束、进度条一直卡着；2026-12-14 主会话审查）。日志交给主线程写。
            try
            {
                _results.Enqueue((path, Estimate(path), null));
            }
            catch (Exception ex)
            {
                _results.Enqueue((path, null, $"{ex.GetType().Name}: {ex.Message}"));
            }
        }
    }

    /// <summary>估算一首：读不出来（文件坏、没有要按的砖）为 null；读文件和解析以外的异常往外抛，由 <see cref="Work"/> 记成失败并交给主线程写日志。</summary>
    private static LevelStats? Estimate(string path)
    {
        try
        {
            var text = File.ReadAllText(path);
            var times = LevelTiming.Read(text);
            if (times == null)
            {
                return null;
            }

            var hits = FloorHits.From(times.Floors, times.Crotchet);
            if (hits.Count < 2)
            {
                return null;
            }

            var pitch = LevelHeader.Parse(text)?.Pitch ?? 100;
            var estimate = DifficultyEstimator.Estimate(hits, pitch > 0 ? pitch / 100 : 1);
            var seconds = (hits[hits.Count - 1].Time - hits[0].Time) / (pitch > 0 ? pitch / 100 : 1);
            return new LevelStats(estimate.Tier, seconds, hits.Count);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FormatException or ArgumentException or InvalidOperationException)
        {
            // 读不出来的关卡记为失败（算完时主线程在日志里报失败数；后台线程不写日志）
            return null;
        }
    }
}
