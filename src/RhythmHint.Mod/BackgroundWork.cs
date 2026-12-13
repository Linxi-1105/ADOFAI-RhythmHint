using System;
using RhythmHint.Core;

namespace RhythmHint;

/// <summary>Mod 共用的后台队列（见 <see cref="SerialWork"/>）：日志由 Overlay.Update 每帧写出，退出游戏时等排着的活做完。</summary>
internal static class BackgroundWork
{
    private static readonly SerialWork Queue = new();

    public static void Run(Action work) => Queue.Run(work);

    public static void Log(string text) => Queue.Log(text);

    public static void Warn(string text) => Queue.Warn(text);

    /// <summary>主线程上调用：写出后台排着的日志。</summary>
    public static void Drain() => Queue.Drain((text, warning) =>
    {
        if (warning)
        {
            Main.Mod.Logger.Warning(text);
        }
        else
        {
            Main.Mod.Logger.Log(text);
        }
    });

    /// <summary>退出游戏时：最多等几秒让回放、帧记录写完，再把日志写出去。</summary>
    public static void Finish()
    {
        if (!Queue.Wait(TimeSpan.FromSeconds(3)))
        {
            Main.Mod.Logger.Warning("退出游戏时后台还有文件没写完，已放弃等待");
        }

        Drain();
    }
}
