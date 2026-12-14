using System;
using System.IO;
using System.Runtime.InteropServices;
using UnityEngine;

namespace RhythmHint;

/// <summary>
/// 把文件移到 Windows 的回收站（设置窗口回放库的「删除」，2026-12-14 回放页重做：点错了还能从回收站找回来）。
/// 用系统外壳的 SHFileOperation（.NET 自带的只有永久删除；Microsoft.VisualBasic 不在游戏目录里，不能引用）。
/// </summary>
internal static class RecycleBin
{
    private const uint FoDelete = 0x0003;
    private const ushort FofSilent = 0x0004;
    private const ushort FofNoConfirmation = 0x0010;
    private const ushort FofAllowUndo = 0x0040;
    private const ushort FofNoErrorUi = 0x0400;

    // Windows SDK shellapi.h 的 SHFILEOPSTRUCTW。64 位下按默认对齐（32 位才是 1 字节对齐，游戏是 64 位）
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct FileOp
    {
        public IntPtr Hwnd;
        public uint Func;
        public string From;
        public string? To;
        public ushort Flags;
        [MarshalAs(UnmanagedType.Bool)]
        public bool AnyOperationsAborted;
        public IntPtr NameMappings;
        public string? ProgressTitle;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, EntryPoint = "SHFileOperationW")]
    private static extern int SHFileOperation(ref FileOp op);

    /// <summary>这台机器能用回收站（64 位 Windows）。</summary>
    public static bool Available => Application.platform == RuntimePlatform.WindowsPlayer && IntPtr.Size == 8;

    /// <summary>把一个文件移到回收站，不弹系统的确认框和进度框。成功（文件已经不在原处）返回 true；失败时文件留在原处。</summary>
    public static bool Send(string path)
    {
        var op = new FileOp
        {
            Func = FoDelete,
            From = path + "\0\0", // 文件列表以两个空字符结尾
            Flags = (ushort)(FofAllowUndo | FofNoConfirmation | FofSilent | FofNoErrorUi),
        };
        try
        {
            var result = SHFileOperation(ref op);
            return result == 0 && !op.AnyOperationsAborted && !File.Exists(path);
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            Main.Mod.Logger.Warning($"回收站接口不可用（{ex.Message}）");
            return false;
        }
    }
}
