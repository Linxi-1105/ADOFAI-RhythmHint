using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using RhythmHint.Core;
using UnityEngine;

namespace RhythmHint;

/// <summary>曲库里的一关：关卡文件、所在文件夹、从文件里读出的信息、修改时间。</summary>
internal sealed class LibraryLevel
{
    public LibraryLevel(string path, LevelHeader header, DateTime modified)
    {
        Path = path;
        Folder = System.IO.Path.GetDirectoryName(path) ?? string.Empty;
        Header = header;
        Modified = modified;
        SongKey = CustomFingering.SongKey(header.Song, header.Artist);
    }

    public string Path { get; }

    public string Folder { get; }

    public LevelHeader Header { get; }

    public DateTime Modified { get; }

    /// <summary>曲师和曲名的比较用写法（和手序文件的 SongKey 一样），找这一关的手序文件用。</summary>
    public string SongKey { get; }

    /// <summary>试听图（主线程按需读）；没有、读不出时为 null。</summary>
    public Texture2D? Cover { get; set; }

    /// <summary>试听图读过了（不管成没成）。</summary>
    public bool CoverTried { get; set; }

    /// <summary>封面的主色（试听图的平均色，没有试听图时按曲名算一个）。</summary>
    public Color Hue { get; set; } = WindowSkin.Accent;
}

/// <summary>
/// 曲库：自制关卡在哪里（同游戏自制关卡选关界面，scnCLS.GetLibraryItemDirs）——文档\A Dance of Fire and Ice\Worlds 下的每个文件夹，
/// 以及 Steam 创意工坊订阅的关卡（游戏目录旁的 steamapps\workshop\content\977950）。每个文件夹里用哪个 .adofai 同游戏（LevelHeader.LevelFile）。
/// 在后台线程读（关卡文件可能几十 MB），读过的按路径和修改时间记住，再打开曲库只读改过的。
/// </summary>
internal sealed class LevelLibrary
{
    /// <summary>A Dance of Fire and Ice 的 Steam 应用编号（创意工坊文件夹名）。</summary>
    private const string SteamAppId = "977950";

    private readonly Dictionary<string, LibraryLevel> _known = new(StringComparer.OrdinalIgnoreCase);
    private Task<List<LibraryLevel>>? _scan;

    public IReadOnlyList<LibraryLevel> Levels { get; private set; } = Array.Empty<LibraryLevel>();

    public bool Scanning => _scan != null;

    /// <summary>扫描出错时的说明（只记最近一次）；没出错为空。</summary>
    public string Error { get; private set; } = string.Empty;

    /// <summary>开始在后台重新扫一遍（正在扫时不重复开）。</summary>
    public void Refresh()
    {
        if (_scan != null)
        {
            return;
        }

        var roots = Roots();
        var known = new Dictionary<string, LibraryLevel>(_known, StringComparer.OrdinalIgnoreCase);
        _scan = Task.Run(() => Scan(roots, known));
    }

    /// <summary>每帧调用：后台扫完了就换上新列表。返回列表这一帧变了没有。</summary>
    public bool Poll()
    {
        if (_scan == null || !_scan.IsCompleted)
        {
            return false;
        }

        var task = _scan;
        _scan = null;
        if (task.IsFaulted)
        {
            Error = task.Exception?.GetBaseException().Message ?? string.Empty;
            Main.Mod.Logger.Warning($"手序编辑器：扫描曲库失败：{Error}");
            return false;
        }

        foreach (var level in task.Result)
        {
            if (_known.TryGetValue(level.Path, out var old) && old.Modified == level.Modified)
            {
                continue;
            }

            _known[level.Path] = level;
        }

        Levels = task.Result.Select(l => _known[l.Path]).OrderBy(l => l.Header.Artist, StringComparer.OrdinalIgnoreCase)
            .ThenBy(l => l.Header.Song, StringComparer.OrdinalIgnoreCase).ToList();
        Main.Mod.Logger.Log($"手序编辑器：曲库列出 {Levels.Count} 个自制关卡");
        return true;
    }

    /// <summary>按路径找（最近编辑里记的路径）。</summary>
    public LibraryLevel? Find(string path) => _known.TryGetValue(path, out var level) ? level : null;

    /// <summary>读这一关的试听图（主线程；只试一次）。读不出、没有试听图时按曲名给一个颜色。</summary>
    public static void LoadCover(LibraryLevel level)
    {
        if (level.CoverTried)
        {
            return;
        }

        level.CoverTried = true;
        level.Hue = NameHue(level.Header.Song + level.Header.Artist);
        var image = level.Header.PreviewImage;
        if (image.Length == 0)
        {
            return;
        }

        try
        {
            var file = System.IO.Path.Combine(level.Folder, image);
            if (!File.Exists(file) || new FileInfo(file).Length > 16 << 20)
            {
                return;
            }

            var texture = EmbeddedImage.FromBytes(File.ReadAllBytes(file), mipmaps: true, readable: true);
            if (texture == null)
            {
                return;
            }

            level.Hue = Average(texture);
            texture.Apply(true, true); // 读完颜色就扔掉内存里的像素
            level.Cover = texture;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            Main.Mod.Logger.Warning($"手序编辑器：读不了试听图 {image}：{ex.Message}");
        }
    }

    /// <summary>扫哪些文件夹：本地关卡文件夹（Worlds）和创意工坊下载的。</summary>
    private static List<string> Roots()
    {
        var roots = new List<string>();
        var documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        if (!string.IsNullOrEmpty(documents))
        {
            roots.Add(System.IO.Path.Combine(documents, "A Dance of Fire and Ice", "Worlds"));
        }

        // 游戏在 steamapps\common\A Dance of Fire and Ice\…_Data；创意工坊在 steamapps\workshop\content\977950
        var data = Application.dataPath;
        var common = System.IO.Path.GetDirectoryName(System.IO.Path.GetDirectoryName(data));
        var steamapps = common != null ? System.IO.Path.GetDirectoryName(common) : null;
        if (steamapps != null)
        {
            roots.Add(System.IO.Path.Combine(steamapps, "workshop", "content", SteamAppId));
        }

        return roots;
    }

    private static List<LibraryLevel> Scan(List<string> roots, Dictionary<string, LibraryLevel> known)
    {
        var result = new List<LibraryLevel>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var root in roots)
        {
            if (!Directory.Exists(root))
            {
                continue;
            }

            foreach (var dir in Directory.GetDirectories(root))
            {
                if (!seen.Add(System.IO.Path.GetFileName(dir)))
                {
                    continue; // 本地和创意工坊同一个编号：游戏只列一次
                }

                try
                {
                    var file = LevelHeader.LevelFile(Directory.GetFiles(dir, "*.adofai", SearchOption.AllDirectories));
                    if (file == null)
                    {
                        continue;
                    }

                    var modified = File.GetLastWriteTimeUtc(file);
                    if (known.TryGetValue(file, out var old) && old.Modified == modified)
                    {
                        result.Add(old);
                        continue;
                    }

                    var header = LevelHeader.Parse(File.ReadAllText(file));
                    if (header != null)
                    {
                        result.Add(new LibraryLevel(file, header, modified));
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // 这一个文件夹读不了（正在下载、被占用）：跳过，下次打开曲库再试
                }
            }
        }

        return result;
    }

    /// <summary>贴图的平均色（缩到小图再平均），稍微提亮、提饱和，做背景色晕。</summary>
    private static Color Average(Texture2D texture)
    {
        var pixels = texture.GetPixels32(Math.Min(texture.mipmapCount - 1, 4));
        if (pixels.Length == 0)
        {
            return WindowSkin.Accent;
        }

        long r = 0, g = 0, b = 0;
        foreach (var p in pixels)
        {
            r += p.r;
            g += p.g;
            b += p.b;
        }

        var c = new Color(r / (255f * pixels.Length), g / (255f * pixels.Length), b / (255f * pixels.Length));
        Color.RGBToHSV(c, out var h, out var s, out var v);
        return Color.HSVToRGB(h, Mathf.Clamp(s * 1.3f, 0.35f, 0.85f), Mathf.Clamp(v * 1.2f, 0.55f, 0.95f));
    }

    /// <summary>没有试听图时按名字定一个颜色（同一首歌每次一样）。</summary>
    public static Color NameHue(string name)
    {
        var hash = 17;
        foreach (var c in name)
        {
            hash = unchecked((hash * 31) + c);
        }

        return Color.HSVToRGB(((hash & 0x7fffffff) % 360) / 360f, 0.62f, 0.86f);
    }
}
