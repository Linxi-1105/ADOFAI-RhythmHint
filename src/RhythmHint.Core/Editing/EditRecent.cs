using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace RhythmHint.Core;

/// <summary>曲库「最近编辑」里的一关：关卡文件（官方关卡是编号）、曲名、曲师、上次打开编辑的时间。</summary>
public sealed record RecentLevel(string LevelPath, string Song, string Artist, DateTimeOffset Time);

/// <summary>
/// 游戏内手序编辑器最近编辑过的关卡（曲库第一栏）：一个 JSON 文件，最新的在前，最多 <see cref="MaxEntries"/> 条，
/// 同一关只留最新一条（路径不分大小写）。文件坏了当作空的，下次打开编辑时重写。
/// </summary>
public sealed class EditRecent
{
    public const int MaxEntries = 40;

    private const string Format = "rhythmhint-editor-recent";

    private readonly string _file;

    public EditRecent(string file) => _file = file;

    public IReadOnlyList<RecentLevel> Load()
    {
        try
        {
            if (!File.Exists(_file))
            {
                return Array.Empty<RecentLevel>();
            }

            return Parse(File.ReadAllText(_file));
        }
        catch (IOException)
        {
            return Array.Empty<RecentLevel>(); // 正被别的程序写着：这次当作没有
        }
        catch (UnauthorizedAccessException)
        {
            return Array.Empty<RecentLevel>();
        }
    }

    /// <summary>记下打开了这一关（放到最前面），写回文件；写不了时抛 IOException / UnauthorizedAccessException。</summary>
    public IReadOnlyList<RecentLevel> Touch(RecentLevel level)
    {
        var list = Load().Where(r => !string.Equals(r.LevelPath, level.LevelPath, StringComparison.OrdinalIgnoreCase)).ToList();
        list.Insert(0, level);
        if (list.Count > MaxEntries)
        {
            list.RemoveRange(MaxEntries, list.Count - MaxEntries);
        }

        Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
        var tmp = _file + ".tmp";
        File.WriteAllText(tmp, ToJson(list));
        if (File.Exists(_file))
        {
            File.Delete(_file);
        }

        File.Move(tmp, _file);
        return list;
    }

    public static string ToJson(IEnumerable<RecentLevel> list)
    {
        var levels = new JArray();
        foreach (var r in list)
        {
            levels.Add(new JObject
            {
                ["path"] = r.LevelPath,
                ["song"] = r.Song,
                ["artist"] = r.Artist,
                ["time"] = r.Time.ToUnixTimeMilliseconds(),
            });
        }

        return new JObject { ["format"] = Format, ["levels"] = levels }.ToString(Formatting.Indented);
    }

    /// <summary>读文件内容；不认识的、缺路径的条目跳过，整份读不出来为空。</summary>
    public static IReadOnlyList<RecentLevel> Parse(string json)
    {
        JObject root;
        try
        {
            root = JObject.Parse(json);
        }
        catch (JsonReaderException)
        {
            return Array.Empty<RecentLevel>();
        }

        if ((string?)root["format"] != Format || root["levels"] is not JArray levels)
        {
            return Array.Empty<RecentLevel>();
        }

        var result = new List<RecentLevel>();
        foreach (var item in levels.OfType<JObject>())
        {
            var path = item["path"]?.Type == JTokenType.String ? (string)item["path"]! : string.Empty;
            if (path.Length == 0)
            {
                continue;
            }

            var time = item["time"]?.Type == JTokenType.Integer ? DateTimeOffset.FromUnixTimeMilliseconds((long)item["time"]!) : DateTimeOffset.MinValue;
            result.Add(new RecentLevel(path, (string?)item["song"] ?? string.Empty, (string?)item["artist"] ?? string.Empty, time));
        }

        return result;
    }
}
