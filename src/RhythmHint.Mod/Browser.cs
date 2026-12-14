using System;
using System.ComponentModel;
using System.Diagnostics;
using UnityEngine;

namespace RhythmHint;

/// <summary>
/// 用系统默认浏览器打开网页。Windows 上不直接用 Application.OpenURL：浏览器原本没开着时，它会成为游戏的子进程，
/// Steam 把游戏启动的程序也算作游戏，浏览器不关，Steam 就一直显示游戏在运行（2026-11-17 实测：关掉浏览器 Steam 才停）。
/// 交给 explorer.exe 转给系统外壳去开，这个 explorer 马上退出，浏览器不挂在游戏下面。
/// </summary>
internal static class Browser
{
    public static void Open(string url)
    {
        // 只开网页地址：explorer.exe 也能打开本地文件和程序，地址不对就不开
        if (!url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            Main.Mod.Logger.Warning($"不打开非 https 的地址：{url}");
            return;
        }

        Shell(url, url);
    }

    /// <summary>
    /// 在资源管理器里打开文件所在的文件夹并选中这个文件（回放库的「在文件夹中显示」）；不是 Windows、explorer 起不来时只打开文件夹。
    /// file 由调用处核对过（回放文件夹里的回放文件）。
    /// </summary>
    internal static void Reveal(string file)
    {
        var folder = System.IO.Path.GetDirectoryName(file) ?? file;
        if (Application.platform != RuntimePlatform.WindowsPlayer)
        {
            Application.OpenURL(new Uri(folder).AbsoluteUri);
            return;
        }

        try
        {
            using var _ = Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{file}\"") { UseShellExecute = false });
        }
        catch (Win32Exception ex)
        {
            Main.Mod.Logger.Warning($"用 explorer.exe 选中 {file} 失败，改为打开文件夹：{ex.Message}");
            Application.OpenURL(new Uri(folder).AbsoluteUri);
        }
    }

    /// <summary>
    /// 交给 explorer.exe 打开网页地址或本地文件夹（理由见类说明）；不是 Windows、explorer 起不来时改用 Application.OpenURL(fallbackUrl)。
    /// explorer.exe 也能运行程序，target 由调用处核对过（网页只开 https，本地只开 Mod 自己的文件夹或 Mod 在文档里建的文件夹）。
    /// </summary>
    internal static void Shell(string target, string fallbackUrl)
    {
        if (Application.platform != RuntimePlatform.WindowsPlayer)
        {
            Application.OpenURL(fallbackUrl);
            return;
        }

        try
        {
            using var _ = Process.Start(new ProcessStartInfo("explorer.exe", $"\"{target}\"") { UseShellExecute = false });
        }
        catch (Win32Exception ex)
        {
            Main.Mod.Logger.Warning($"用 explorer.exe 打开 {target} 失败，改用 Application.OpenURL：{ex.Message}");
            Application.OpenURL(fallbackUrl);
        }
    }
}
