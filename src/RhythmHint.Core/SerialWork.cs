using System;
using System.Collections.Concurrent;
using System.Threading;
using System.Threading.Tasks;

namespace RhythmHint.Core;

/// <summary>
/// 在后台按提交顺序一件件做的小活（写回放、写帧记录这类文件），不占游戏主线程（2026-12-13 用户：打完歌时卡一下）。
/// 后台不直接写日志（UMM 的日志不是线程安全的）：先排进队列，由主线程定时 <see cref="Drain"/> 写出。
/// </summary>
public sealed class SerialWork
{
    private readonly object _gate = new();
    private readonly ConcurrentQueue<(string Text, bool Warning)> _messages = new();
    private Task _tail = Task.CompletedTask;

    /// <summary>排到上一件后面做。</summary>
    public void Run(Action work)
    {
        lock (_gate)
        {
            _tail = _tail.ContinueWith(_ => Execute(work), CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
        }
    }

    private void Execute(Action work)
    {
        try
        {
            work();
        }
        catch (Exception ex)
        {
            // 预料到的读写失败由各件活自己接住并给出说明；落到这里的是意外。后台线程上抛出去没人接，
            // 只能连同堆栈记进日志，后面排着的照常做
            Warn("后台任务出错：" + ex);
        }
    }

    public void Log(string text) => _messages.Enqueue((text, false));

    public void Warn(string text) => _messages.Enqueue((text, true));

    /// <summary>在主线程上把排着的日志写出去。</summary>
    public void Drain(Action<string, bool> write)
    {
        while (_messages.TryDequeue(out var message))
        {
            write(message.Text, message.Warning);
        }
    }

    /// <summary>等已经提交的活做完（退出游戏时用）；超时返回 false。</summary>
    public bool Wait(TimeSpan timeout)
    {
        Task tail;
        lock (_gate)
        {
            tail = _tail;
        }

        return tail.Wait(timeout);
    }
}
