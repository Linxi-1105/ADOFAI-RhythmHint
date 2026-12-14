using System;
using System.IO;
using System.Runtime.InteropServices;
using UnityEngine;

namespace RhythmHint;

/// <summary>
/// 把文件移到 Windows 的回收站（设置窗口回放库的「删除」，2026-12-14 回放页重做：点错了还能从回收站找回来；手序编辑器曲库删手序也用它）。
/// 用系统外壳的 SHFileOperation（.NET 自带的只有永久删除；Microsoft.VisualBasic 不在游戏目录里，不能引用）。
/// 放不进回收站时一律不删、返回失败，由调用方提示玩家，不会悄悄永久删除（见 <see cref="Send"/>）。
/// </summary>
internal static class RecycleBin
{
    private const uint FoDelete = 0x0003;
    private const ushort FofSilent = 0x0004;
    private const ushort FofNoConfirmation = 0x0010;
    private const ushort FofAllowUndo = 0x0040;
    private const ushort FofNoErrorUi = 0x0400;
    private const ushort FofWantNukeWarning = 0x4000;
    private const uint DriveRemote = 4;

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

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, EntryPoint = "GetDriveTypeW")]
    private static extern uint GetDriveType(string root);

    [DllImport("user32.dll")]
    private static extern IntPtr GetActiveWindow();

    /// <summary>这台机器能用回收站（64 位 Windows）。</summary>
    public static bool Available => Application.platform == RuntimePlatform.WindowsPlayer && IntPtr.Size == 8;

    /// <summary>
    /// 把一个文件移到回收站，不弹系统的进度框和报错框。成功（文件已经不在原处）返回 true；失败时文件留在原处。
    /// 原来只用 FOF_NOCONFIRMATION：文件在网络位置、这个盘关了回收站或文件太大时，系统不问就永久删除，界面却写「已移到回收站」（2026-12-14 验收）。
    /// 现在网络位置的文件直接不删（那里没有回收站）；其余情况加 FOF_WANTNUKEWARNING（压过 FOF_NOCONFIRMATION）：
    /// 系统要永久删除时先弹窗问玩家，取消就算失败（fAnyOperationsAborted 为真）。弹窗挂在游戏窗口上，免得藏在全屏的游戏后面。
    /// 玩家在系统弹窗里同意永久删除时文件同样不在了，这里分不出是进了回收站还是被永久删除，照样返回 true。
    /// </summary>
    public static bool Send(string path)
    {
        try
        {
            if (OnNetwork(path))
            {
                Main.Mod.Logger.Warning($"回收站：{path} 在网络位置，系统不会放进回收站，没有删除");
                return false;
            }

            var op = new FileOp
            {
                Hwnd = GetActiveWindow(),
                Func = FoDelete,
                From = path + "\0\0", // 文件列表以两个空字符结尾
                Flags = (ushort)(FofAllowUndo | FofNoConfirmation | FofWantNukeWarning | FofSilent | FofNoErrorUi),
            };
            var result = SHFileOperation(ref op);
            if (op.AnyOperationsAborted)
            {
                Main.Mod.Logger.Warning($"回收站：{path} 不能放进回收站，系统询问是否永久删除时已取消，没有删除");
                return false;
            }

            return result == 0 && !File.Exists(path);
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            Main.Mod.Logger.Warning($"回收站接口不可用（{ex.Message}）");
            return false;
        }
        catch (ArgumentException ex)
        {
            Main.Mod.Logger.Warning($"回收站：路径 {path} 无法识别（{ex.Message}），没有删除");
            return false;
        }
    }

    /// <summary>文件在网络位置（UNC 路径或映射的网络驱动器）：那里没有回收站，系统删除时直接永久删除。</summary>
    private static bool OnNetwork(string path)
    {
        // \\?\、\\.\ 开头的是本机长路径、设备路径，照常看所在的盘
        if (path.StartsWith(@"\\", StringComparison.Ordinal) && !path.StartsWith(@"\\?\", StringComparison.Ordinal) && !path.StartsWith(@"\\.\", StringComparison.Ordinal))
        {
            return true;
        }

        var root = Path.GetPathRoot(path);
        return !string.IsNullOrEmpty(root) && GetDriveType(root) == DriveRemote;
    }
}
