using System;
using System.Collections.Generic;
using System.Threading;
using RhythmHint.Core;
using Xunit;

namespace RhythmHint.Core.Tests;

public sealed class SerialWorkTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    [Fact]
    public void RunsInSubmittedOrder()
    {
        var work = new SerialWork();
        var order = new List<int>();
        for (var i = 0; i < 50; i++)
        {
            var n = i;
            work.Run(() =>
            {
                Thread.Sleep(n % 3); // 有意的小延时：先交的活慢一点也不能被后交的超过
                lock (order)
                {
                    order.Add(n);
                }
            });
        }

        Assert.True(work.Wait(Timeout));
        Assert.Equal(50, order.Count);
        for (var i = 0; i < 50; i++)
        {
            Assert.Equal(i, order[i]);
        }
    }

    [Fact]
    public void FailureIsLoggedAndLaterWorkStillRuns()
    {
        var work = new SerialWork();
        var ran = false;
        work.Run(() => throw new InvalidOperationException("坏了"));
        work.Run(() => ran = true);

        Assert.True(work.Wait(Timeout));
        Assert.True(ran);
        var messages = new List<(string, bool)>();
        work.Drain((text, warning) => messages.Add((text, warning)));
        var (text, warning) = Assert.Single(messages);
        Assert.True(warning);
        Assert.Contains("坏了", text);
    }

    [Fact]
    public void LogsWaitForTheMainThread()
    {
        var work = new SerialWork();
        work.Run(() => work.Log("已保存"));
        work.Run(() => work.Warn("写不了"));
        Assert.True(work.Wait(Timeout));

        var messages = new List<(string, bool)>();
        work.Drain((text, warning) => messages.Add((text, warning)));
        Assert.Equal(new[] { ("已保存", false), ("写不了", true) }, messages);

        work.Drain((_, _) => Assert.Fail("日志只写一次"));
    }

    [Fact]
    public void WaitWithNothingQueuedReturnsAtOnce()
    {
        Assert.True(new SerialWork().Wait(TimeSpan.Zero));
    }
}
