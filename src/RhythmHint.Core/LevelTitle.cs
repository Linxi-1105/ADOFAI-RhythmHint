using System;
using System.Collections.Generic;
using System.IO;

namespace RhythmHint.Core;

/// <summary>
/// 关卡没填曲名、曲师时用的名字（2026-12-14 用户：很多关卡这两栏是默认的空值，回放库只显示关卡文件名 level，手序编辑器存成 fingering.json）。
/// 回放的标题、回放库的关卡名、导出给手序编辑器的曲名（决定手序的默认文件名和历史里的名字）都按这里取，规则只有一份。
/// </summary>
public static class LevelTitle
{
    /// <summary>不像名字的默认文件名（不分大小写）：关卡文件常叫 level、main，歌曲文件常叫 song、music。</summary>
    private static readonly HashSet<string> DefaultNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "level", "main", "backup", "song", "music", "audio", "bgm",
    };

    /// <summary>
    /// 先用歌曲文件名（不带扩展名）；它是默认名时用关卡文件名；也是默认名时用关卡所在文件夹的名字；都取不到时用能取到的那个默认名，什么都没有时为空。
    /// </summary>
    public static string FromFiles(string? songFile, string? levelPath)
    {
        var song = NameOf(songFile);
        if (song.Length > 0 && !DefaultNames.Contains(song))
        {
            return song;
        }

        var level = NameOf(levelPath);
        if (level.Length > 0 && !DefaultNames.Contains(level))
        {
            return level;
        }

        var folder = FolderOf(levelPath);
        return folder.Length > 0 ? folder : level.Length > 0 ? level : song;
    }

    /// <summary>曲名、曲师都空时的曲名（见 <see cref="FromFiles"/>）；有一边不空时原样返回曲名。比较时去掉富文本标签。</summary>
    public static string SongOrFiles(string? song, string? artist, string? songFile, string? levelPath) =>
        CustomFingering.PlainText(song ?? string.Empty).Length > 0 || CustomFingering.PlainText(artist ?? string.Empty).Length > 0
            ? song ?? string.Empty
            : FromFiles(songFile, levelPath);

    private static string NameOf(string? path)
    {
        try
        {
            return string.IsNullOrWhiteSpace(path) ? string.Empty : Path.GetFileNameWithoutExtension(path!.Trim()).Trim();
        }
        catch (ArgumentException)
        {
            return string.Empty; // 路径里有不能用的字符（不是文件路径，比如游戏自带关卡的编号）
        }
    }

    private static string FolderOf(string? path)
    {
        try
        {
            return string.IsNullOrWhiteSpace(path) ? string.Empty : Path.GetFileName(Path.GetDirectoryName(path!.Trim()) ?? string.Empty).Trim();
        }
        catch (ArgumentException)
        {
            return string.Empty;
        }
    }
}
