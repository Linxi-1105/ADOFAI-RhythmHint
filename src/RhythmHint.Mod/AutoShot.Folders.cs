using System;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json.Linq;

namespace RhythmHint;

/// <summary>
/// 自动截图会让 Mod 自己往文档\RhythmHint 写东西：打开关卡写最近编辑、关卡统计和进度草稿（EditorProgress），
/// 打关卡时测试版写帧记录（FrameLogs），回放保存时还可能按每关上限删旧的（Replays）。开始时给这几个文件夹做快照，结束前改回去：
/// 这次新建的删掉；记了内容的，改过的写回、删掉的放回去。
/// </summary>
internal static partial class AutoShot
{
    /// <summary>记内容的文件夹加起来最多这么大，超过的那个只记文件名（结束时只删新建的）。</summary>
    private const long FolderContentLimit = 64L * 1024 * 1024;

    private static readonly List<TrackedFolder> Folders = new();

    /// <summary>一个要还原的文件夹：开始时的文件（记了内容时带内容，只记名字时内容为 null）。</summary>
    private sealed class TrackedFolder
    {
        public TrackedFolder(string key, string path)
        {
            Key = key;
            Path = path;
        }

        /// <summary>状态文件里的名字。</summary>
        public string Key { get; }

        public string Path { get; }

        public Dictionary<string, byte[]?> Files { get; } = new(StringComparer.OrdinalIgnoreCase);

        public bool KeepContent { get; set; }
    }

    private static void SnapshotFolders()
    {
        var documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        long budget = FolderContentLimit;
        budget = Track("editorProgress", EditSession.ProgressFolder, true, budget);
        budget = Track("replays", Core.ReplayLibrary.DefaultFolder, true, budget);
        Track("frameLogs", Path.Combine(documents, "RhythmHint", "FrameLogs"), false, budget);
    }

    /// <summary>给一个文件夹做快照；keepContent 时连内容一起记（超过剩下的额度就只记名字）。返回剩下的额度。</summary>
    private static long Track(string key, string path, bool keepContent, long budget)
    {
        var folder = new TrackedFolder(key, path);
        try
        {
            var files = Directory.Exists(path) ? Directory.GetFiles(path, "*", SearchOption.AllDirectories) : Array.Empty<string>();
            long size = 0;
            foreach (var file in files)
            {
                size += new FileInfo(file).Length;
            }

            folder.KeepContent = keepContent && size <= budget;
            foreach (var file in files)
            {
                folder.Files[file] = folder.KeepContent ? File.ReadAllBytes(file) : null;
            }

            Folders.Add(folder);
            if (keepContent && !folder.KeepContent)
            {
                Logger.Warning($"文件夹太大（{size / 1048576} MB），只记文件名、结束时只删这次新建的：{path}");
            }

            Logger.Log($"文件夹快照：{path}（{files.Length} 个文件，{size / 1024} KB，{(folder.KeepContent ? "连内容" : "只记文件名")}），结束前还原");
            return folder.KeepContent ? budget - size : budget;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Logger.Warning($"文件夹读不了，结束时不还原：{path}（{ex.Message}）");
            return budget;
        }
    }

    /// <summary>每个文件夹改回开始时的样子，结果写进状态文件。</summary>
    private static void RestoreFolders()
    {
        var report = new JObject();
        foreach (var folder in Folders)
        {
            int added = 0, changed = 0, removed = 0, lost = 0;
            try
            {
                if (Directory.Exists(folder.Path))
                {
                    foreach (var file in Directory.GetFiles(folder.Path, "*", SearchOption.AllDirectories))
                    {
                        if (!folder.Files.TryGetValue(file, out var original))
                        {
                            File.Delete(file);
                            added++;
                        }
                        else if (original != null && !SameBytes(File.ReadAllBytes(file), original))
                        {
                            File.WriteAllBytes(file, original);
                            changed++;
                        }
                    }
                }

                foreach (var pair in folder.Files)
                {
                    if (File.Exists(pair.Key))
                    {
                        continue;
                    }

                    if (pair.Value == null)
                    {
                        lost++;
                        continue;
                    }

                    Directory.CreateDirectory(Path.GetDirectoryName(pair.Key)!);
                    File.WriteAllBytes(pair.Key, pair.Value);
                    removed++;
                }

                report[folder.Key] = new JObject { ["added"] = added, ["changed"] = changed, ["removed"] = removed, ["lost"] = lost };
                Logger.Log($"文件夹已还原：{folder.Path}：删掉这次新建的 {added} 个，写回改过的 {changed} 个，放回删掉的 {removed} 个");
                if (lost > 0)
                {
                    Logger.Error($"文件夹里有 {lost} 个文件这次被删了，没记内容、放不回去：{folder.Path}");
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Logger.Error($"文件夹还原失败：{folder.Path}（{ex.Message}）");
            }
        }

        Checks["foldersRestored"] = report;
    }

    private static bool SameBytes(byte[] a, byte[] b)
    {
        if (a.Length != b.Length)
        {
            return false;
        }

        for (var i = 0; i < a.Length; i++)
        {
            if (a[i] != b[i])
            {
                return false;
            }
        }

        return true;
    }
}
