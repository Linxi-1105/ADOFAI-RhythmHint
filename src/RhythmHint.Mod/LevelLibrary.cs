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
        Points = LevelHeader.PathPoints(header.Angles.Count > CoverTiles ? header.Angles.Take(CoverTiles).ToList() : header.Angles);
        Hue = LevelLibrary.NameHue(header.Song + header.Artist);
    }

    /// <summary>没有试听图时封面上画前多少块砖的轨道。</summary>
    private const int CoverTiles = 160;

    public string Path { get; }

    public string Folder { get; }

    public LevelHeader Header { get; }

    public DateTime Modified { get; }

    /// <summary>曲师和曲名的比较用写法（和手序文件的 SongKey 一样），找这一关的手序文件用。</summary>
    public string SongKey { get; }

    /// <summary>试听图裁成正方形（主线程按需读）；没有、读不出时为 null。</summary>
    public Texture2D? Cover { get; set; }

    /// <summary>
    /// 试听图缩到很小再模糊的一份（几十像素），放大画在曲库右半边当朦胧的背景（示意页 v2：一次做好存成贴图，不用实时模糊）。
    /// </summary>
    public Texture2D? Blur { get; set; }

    /// <summary>封面上的轨道（前 160 块砖的位置，单位一格），没有试听图时画；读关卡时在后台线程算好。</summary>
    public IReadOnlyList<(float X, float Y)> Points { get; }

    /// <summary>试听图读过了（不管成没成）。</summary>
    public bool CoverTried { get; set; }

    /// <summary>封面的主色（试听图的平均色，没有试听图时按曲名算一个）。</summary>
    public Color Hue { get; set; }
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

            try
            {
                level.Cover = Square(texture);
                level.Blur = Blurred(texture, out var hue);
                level.Hue = hue;
            }
            finally
            {
                UnityEngine.Object.Destroy(texture); // 原图只用来裁封面、做模糊背景，用完就扔
            }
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

    /// <summary>
    /// 封面：从试听图中间裁一个正方形（试听图多是 16:9，原来按比例缩进方框里，上下留出黑边，2026-12-14 用户录屏）。
    /// 从边长不超过 512 的那一级 mipmap 裁，再生成自己的 mipmap，缩小显示不发毛。
    /// </summary>
    private static Texture2D Square(Texture2D source)
    {
        var mip = Level(source, Math.Min(source.width, source.height), 512);
        var (w, h) = (Math.Max(1, source.width >> mip), Math.Max(1, source.height >> mip));
        var pixels = source.GetPixels32(mip);
        var size = Math.Min(w, h);
        var x0 = (w - size) / 2;
        var y0 = (h - size) / 2;
        var square = new Color32[size * size];
        for (var y = 0; y < size; y++)
        {
            Array.Copy(pixels, ((y + y0) * w) + x0, square, y * size, size);
        }

        var texture = new Texture2D(size, size, TextureFormat.RGBA32, true)
        {
            filterMode = FilterMode.Trilinear,
            wrapMode = TextureWrapMode.Clamp,
            hideFlags = HideFlags.HideAndDontSave,
        };
        texture.SetPixels32(square);
        texture.Apply(true, true);
        return texture;
    }

    /// <summary>
    /// 模糊背景：从长边不超过 40 像素的那一级 mipmap 取，再做三遍横竖的盒式模糊；放大画时用双线性过滤，看起来就是一大片朦胧的颜色。
    /// 顺便取平均色（稍微提亮、提饱和）做色晕。
    /// </summary>
    private static Texture2D Blurred(Texture2D source, out Color hue)
    {
        var mip = Level(source, Math.Max(source.width, source.height), 40);
        var (w, h) = (Math.Max(1, source.width >> mip), Math.Max(1, source.height >> mip));
        var src = source.GetPixels32(mip);
        var px = new Color[src.Length];
        long r = 0, g = 0, b = 0;
        for (var i = 0; i < src.Length; i++)
        {
            px[i] = src[i];
            r += src[i].r;
            g += src[i].g;
            b += src[i].b;
        }

        var n = Math.Max(1, src.Length);
        var avg = new Color(r / (255f * n), g / (255f * n), b / (255f * n));
        Color.RGBToHSV(avg, out var hh, out var s, out var v);
        hue = Color.HSVToRGB(hh, Mathf.Clamp(s * 1.3f, 0.35f, 0.85f), Mathf.Clamp(v * 1.2f, 0.55f, 0.95f));

        for (var pass = 0; pass < 3; pass++)
        {
            px = BoxBlur(px, w, h, 2, true);
            px = BoxBlur(px, w, h, 2, false);
        }

        var texture = new Texture2D(w, h, TextureFormat.RGBA32, false)
        {
            filterMode = FilterMode.Bilinear,
            wrapMode = TextureWrapMode.Clamp,
            hideFlags = HideFlags.HideAndDontSave,
        };
        texture.SetPixels(px);
        texture.Apply(false, true);
        return texture;
    }

    /// <summary>边长 size 的图缩到不超过 most 要用第几级 mipmap（不超过已有的级数）。</summary>
    private static int Level(Texture2D texture, int size, int most)
    {
        var mip = 0;
        while ((size >> mip) > most && mip < texture.mipmapCount - 1)
        {
            mip++;
        }

        return mip;
    }

    /// <summary>一个方向的盒式模糊（边上按边缘像素延伸）。</summary>
    private static Color[] BoxBlur(Color[] px, int w, int h, int radius, bool horizontal)
    {
        var result = new Color[px.Length];
        var count = (radius * 2) + 1;
        for (var y = 0; y < h; y++)
        {
            for (var x = 0; x < w; x++)
            {
                var sum = Color.clear;
                for (var k = -radius; k <= radius; k++)
                {
                    var sx = horizontal ? Mathf.Clamp(x + k, 0, w - 1) : x;
                    var sy = horizontal ? y : Mathf.Clamp(y + k, 0, h - 1);
                    sum += px[(sy * w) + sx];
                }

                result[(y * w) + x] = sum / count;
            }
        }

        return result;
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
