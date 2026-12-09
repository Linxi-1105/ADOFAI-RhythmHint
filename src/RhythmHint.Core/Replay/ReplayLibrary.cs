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

    public bool Won => Result == "won";

    public bool Died => Result.StartsWith("died", StringComparison.Ordinal);

    /// <summary>打到了这一关的百分之几（0–1，按砖数）。</summary>
    public double Progress => FloorCount > 1 ? Math.Max(0, Math.Min(1, EndFloor / (double)(FloorCount - 1))) : 0;
}

/// <summary>
/// 回放库：文档\RhythmHint\Replays 里自动保存的每一局（文件名「年月日-时分秒 曲名.json」，新的排在后面）。
/// 设置窗口的回放库、F7 找这一关最近一局都从这里读。
/// </summary>
public static class ReplayLibrary
{
    private static readonly Dictionary<string, (DateTime Written, ReplaySummary? Summary)> Cache = new(StringComparer.OrdinalIgnoreCase);

    public static string DefaultFolder => System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "RhythmHint", "Replays");

    /// <summary>这一局存成什么文件名：录制时间加曲名，曲名去掉文件名里不能用的字符、最长 60 个字。</summary>
    public static string FileName(ReplayRecording recording)
    {
        var name = string.Join("_", recording.Title.Split(System.IO.Path.GetInvalidFileNameChars())).Trim();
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
    /// </summary>
    public static IReadOnlyList<ReplaySummary> List(string folder, int limit = 50, string? levelPath = null)
    {
        if (!Directory.Exists(folder))
        {
            return Array.Empty<ReplaySummary>();
        }

        var result = new List<ReplaySummary>();
        foreach (var path in Directory.GetFiles(folder, "*.json").OrderByDescending(p => System.IO.Path.GetFileName(p), StringComparer.Ordinal))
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

    /// <summary>这一关最近一局（没有时 null）。</summary>
    public static ReplaySummary? Latest(string folder, string levelPath) => List(folder, 1, levelPath).FirstOrDefault();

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
                default: break; // 以后加的字段
            }
        }

        return format == ReplayRecording.FormatName && schema <= ReplayRecording.CurrentSchema ? s : null;
    }
}
