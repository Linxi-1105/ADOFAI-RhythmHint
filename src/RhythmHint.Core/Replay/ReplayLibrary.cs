using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Newtonsoft.Json;

namespace RhythmHint.Core;

/// <summary>回放库里一局的概要（不读按键和判定，列表用）。</summary>
public sealed class ReplaySummary
{
    public string Path { get; set; } = string.Empty;

    public string ModVersion { get; set; } = string.Empty;

    public string LevelPath { get; set; } = string.Empty;

    public string LevelHash { get; set; } = string.Empty;

    public string Title { get; set; } = string.Empty;

    /// <summary>显示用的标题（见 <see cref="ReplayRecording.CleanTitle"/>）。</summary>
    public string DisplayTitle => ReplayRecording.CleanTitle(Title);

    public DateTime RecordedAt { get; set; }

    public int StartFloor { get; set; }

    public double Speed { get; set; } = 1;

    /// <summary>won、died、died-overload、died-multipress、quit。</summary>
    public string Result { get; set; } = string.Empty;

    public int EndFloor { get; set; }

    public double EndT { get; set; }

    public int FloorCount { get; set; }

    /// <summary>游戏算的准确率（0–1）；中途退出时为 0。</summary>
    public double Accuracy { get; set; }

    public double SongLength { get; set; }

    /// <summary>标了「保留」，自动清理时不删。</summary>
    public bool Keep { get; set; }

    /// <summary>录制时这一关的估算难度（TUF 档位名，见 <see cref="ReplayRecording.Difficulty"/>）；以前的回放没有，为空。</summary>
    public string Difficulty { get; set; } = string.Empty;

    /// <summary>估算难度的档位（1–60）；没有或认不出时为 0。</summary>
    public int Tier => DifficultyTiers.Parse(Difficulty);

    public bool Won => Result == "won";

    public bool Died => Result.StartsWith("died", StringComparison.Ordinal);

    /// <summary>从这一关的百分之几开始打的（0–1；从检查点开始时不是 0）。</summary>
    public double StartProgress => FloorCount > 1 ? Math.Max(0, Math.Min(1, StartFloor / (double)(FloorCount - 1))) : 0;

    /// <summary>打到了这一关的百分之几（0–1，按砖数）。</summary>
    public double Progress => FloorCount > 1 ? Math.Max(0, Math.Min(1, EndFloor / (double)(FloorCount - 1))) : 0;

    /// <summary>从内存里的一局生成概要（自动保存关着时刚才这一局没有文件，回放库照样列出它）。</summary>
    public static ReplaySummary Of(ReplayRecording recording) => new()
    {
        ModVersion = recording.ModVersion,
        LevelPath = recording.LevelPath,
        LevelHash = recording.LevelHash,
        Title = recording.Title,
        RecordedAt = recording.RecordedAt,
        StartFloor = recording.StartFloor,
        Speed = recording.Speed,
        Result = recording.Result,
        EndFloor = recording.EndFloor,
        EndT = recording.EndT,
        FloorCount = recording.FloorCount,
        Accuracy = recording.Accuracy,
        SongLength = recording.SongLength,
        Keep = recording.Keep,
        Difficulty = recording.Difficulty,
    };
}

/// <summary>
/// 回放库：文档\RhythmHint\Replays 里自动保存的每一局（文件名「年月日-时分秒 曲名.json」，新的排在后面）。
/// 设置窗口的回放库、F7 找这一关最近一局都从这里读。
/// </summary>
public static class ReplayLibrary
{
    private static readonly Dictionary<string, (DateTime Written, ReplaySummary? Summary)> Cache = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>每个回放文件夹上次列出的文件（按文件夹的修改时间判断有没有变，见 <see cref="Files"/>）。</summary>
    private static readonly Dictionary<string, (DateTime Written, string[] Files)> Listings = new(StringComparer.OrdinalIgnoreCase);

    public static string DefaultFolder => System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "RhythmHint", "Replays");

    /// <summary>这一局存成什么文件名：录制时间加曲名，曲名去掉文件名里不能用的字符、最长 60 个字。</summary>
    public static string FileName(ReplayRecording recording)
    {
        var name = string.Join("_", recording.DisplayTitle.Split(System.IO.Path.GetInvalidFileNameChars())).Trim(); // 去掉富文本标签再取名
        if (name.Length > 60)
        {
            name = name.Substring(0, 60).TrimEnd();
        }

        var stamp = recording.RecordedAt.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
        return name.Length > 0 ? $"{stamp} {name}.json" : $"{stamp}.json";
    }

    /// <summary>
    /// 最近的几局，新的在前。levelPath 给了时只列这一关的（按关卡文件路径比，不分大小写）。
    /// 读不了的文件（不是回放、更新的版本写的、正在写）跳过；文件夹不存在时是空列表。
    /// levelPath 是空串（关卡编辑器里还没保存过的新关卡）时是空列表：没有路径就认不出是哪一关，回放库里不会有它的回放。
    /// </summary>
    public static IReadOnlyList<ReplaySummary> List(string folder, int limit = 50, string? levelPath = null)
    {
        if (levelPath is { Length: 0 } || !Directory.Exists(folder))
        {
            return Array.Empty<ReplaySummary>();
        }

        var result = new List<ReplaySummary>();
        foreach (var path in Files(folder))
        {
            var summary = Summary(path);
            if (summary == null || (levelPath != null && !string.Equals(summary.LevelPath, levelPath, StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            result.Add(summary);
            if (result.Count >= limit)
            {
                break;
            }
        }

        return result;
    }

    /// <summary>
    /// 文件夹里的回放文件，新的在前（文件名带录制时间，按文件名倒序）。文件夹的修改时间没变（没有增删、改名）时用上次列出的结果
    /// （2026-12-14 用户：打开设置窗口待一会儿后会卡一下；首页「最近一局」每个界面事件都问一次，每次都列文件夹、排序，每帧都产生垃圾，
    /// 攒多了垃圾回收一次停几百毫秒）。每个文件的概要仍按它自己的修改时间检查（见 <see cref="Summary"/>），改了内容照样读到新的。
    /// </summary>
    private static string[] Files(string folder)
    {
        var written = Directory.GetLastWriteTimeUtc(folder);
        lock (Listings)
        {
            if (Listings.TryGetValue(folder, out var cached) && cached.Written == written)
            {
                return cached.Files;
            }
        }

        var files = Directory.GetFiles(folder, "*.json").OrderByDescending(p => System.IO.Path.GetFileName(p), StringComparer.Ordinal).ToArray();
        lock (Listings)
        {
            Listings[folder] = (written, files);
        }

        return files;
    }

    /// <summary>
    /// 预热：读一遍回放库的概要，再用一份很小的回放把 Newtonsoft 的类型信息建好。第一次反序列化回放在游戏里要上秒
    /// （2026-12-09 日志：第一次在 F8 回放页点观看，那一帧用了 2.7 秒）。可以在后台线程调。
    /// </summary>
    public static void Warm(string folder)
    {
        List(folder, 60);
        ReplayRecording.FromJson(WarmSample);
    }

    private const string WarmSample = "{\"format\":\"rhythmhint-replay\",\"schemaVersion\":1,\"recordedAt\":\"2026-01-01T00:00:00\","
        + "\"keys\":[{\"t\":0,\"down\":true,\"key\":0,\"label\":\"\"}],\"hits\":[{\"floor\":0,\"t\":0,\"ms\":0,\"margin\":\"\",\"advanced\":false,\"keyIndex\":0}]}";

    /// <summary>这一关最近一局（没有时 null）。</summary>
    public static ReplaySummary? Latest(string folder, string levelPath) => List(folder, 1, levelPath).FirstOrDefault();

    /// <summary>
    /// 标上或取消「保留」：改文件里的 keep 字段（整份读出、改完先写临时文件再替换，见 <see cref="ReplayRecording.Save"/>）。
    /// 读写失败、不是回放文件时返回 false，文件保持原样。
    /// </summary>
    public static bool SetKeep(string path, bool keep)
    {
        try
        {
            var recording = Load(path);
            if (recording.Keep == keep)
            {
                return true;
            }

            recording.Keep = keep;
            recording.Save(path);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidDataException)
        {
            return false;
        }
    }

    /// <summary>
    /// 自动清理：这一关只留最近 <paramref name="keepPerLevel"/> 局（标了保留的另算、不删），更早的删掉，返回删了几个。
    /// keepPerLevel ≤ 0 时不删（默认，见设置 ReplaysPerLevel）。删不掉的（被占用、没有权限）跳过，下次保存时再删。
    /// </summary>
    public static int Prune(string folder, string levelPath, int keepPerLevel)
    {
        if (keepPerLevel <= 0 || levelPath.Length == 0)
        {
            return 0;
        }

        var recent = 0;
        var deleted = 0;
        foreach (var run in List(folder, int.MaxValue, levelPath))
        {
            if (run.Keep || ++recent <= keepPerLevel)
            {
                continue;
            }

            try
            {
                File.Delete(run.Path);
                deleted++;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // 删不掉的留着，下次保存这一关时再试
            }
        }

        return deleted;
    }

    /// <summary>读一局的全部内容（播放用）。</summary>
    public static ReplayRecording Load(string path) => ReplayRecording.FromJson(File.ReadAllText(path));

    /// <summary>读一个文件的概要；不是回放文件、读不了时 null。按文件修改时间缓存，列表反复刷新不重读。</summary>
    public static ReplaySummary? Summary(string path)
    {
        DateTime written;
        try
        {
            written = File.GetLastWriteTimeUtc(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }

        lock (Cache)
        {
            if (Cache.TryGetValue(path, out var cached) && cached.Written == written)
            {
                return cached.Summary;
            }
        }

        ReplaySummary? summary;
        try
        {
            using var reader = new JsonTextReader(new StreamReader(path));
            summary = ReadSummary(reader);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidDataException or FormatException)
        {
            summary = null;
        }

        if (summary != null)
        {
            summary.Path = path;
        }

        lock (Cache)
        {
            Cache[path] = (written, summary);
        }

        return summary;
    }

    /// <summary>只读最外层的单个值，按键和判定两个数组整段跳过。格式不对、版本更新时 null（同 <see cref="ReplayRecording.FromJson"/>）。</summary>
    internal static ReplaySummary? ReadSummary(JsonReader reader)
    {
        reader.DateParseHandling = DateParseHandling.DateTime;
        if (!reader.Read() || reader.TokenType != JsonToken.StartObject)
        {
            return null;
        }

        var s = new ReplaySummary();
        string? format = null;
        var schema = 0;
        while (reader.Read() && reader.TokenType == JsonToken.PropertyName)
        {
            var name = (string)reader.Value!;
            if (!reader.Read())
            {
                return null;
            }

            if (reader.TokenType is JsonToken.StartArray or JsonToken.StartObject)
            {
                reader.Skip();
                continue;
            }

            var value = reader.Value;
            switch (name)
            {
                case "format": format = value as string; break;
                case "schemaVersion": schema = Convert.ToInt32(value, CultureInfo.InvariantCulture); break;
                case "modVersion": s.ModVersion = value as string ?? string.Empty; break;
                case "levelPath": s.LevelPath = value as string ?? string.Empty; break;
                case "levelHash": s.LevelHash = value as string ?? string.Empty; break;
                case "title": s.Title = value as string ?? string.Empty; break;
                case "recordedAt": s.RecordedAt = value is DateTime d ? d : DateTime.Parse(Convert.ToString(value, CultureInfo.InvariantCulture)!, CultureInfo.InvariantCulture); break;
                case "startFloor": s.StartFloor = Convert.ToInt32(value, CultureInfo.InvariantCulture); break;
                case "speed": s.Speed = Convert.ToDouble(value, CultureInfo.InvariantCulture); break;
                case "result": s.Result = value as string ?? string.Empty; break;
                case "endFloor": s.EndFloor = Convert.ToInt32(value, CultureInfo.InvariantCulture); break;
                case "endT": s.EndT = Convert.ToDouble(value, CultureInfo.InvariantCulture); break;
                case "floorCount": s.FloorCount = Convert.ToInt32(value, CultureInfo.InvariantCulture); break;
                case "accuracy": s.Accuracy = Convert.ToDouble(value, CultureInfo.InvariantCulture); break;
                case "songLength": s.SongLength = Convert.ToDouble(value, CultureInfo.InvariantCulture); break;
                case "keep": s.Keep = Convert.ToBoolean(value, CultureInfo.InvariantCulture); break;
                case "difficulty": s.Difficulty = value as string ?? string.Empty; break;
                default: break; // 以后加的字段
            }
        }

        return format == ReplayRecording.FormatName && schema <= ReplayRecording.CurrentSchema ? s : null;
    }
}
