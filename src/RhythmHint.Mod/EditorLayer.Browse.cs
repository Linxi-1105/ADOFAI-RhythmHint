using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using RhythmHint.Core;
using UnityEngine;
using static RhythmHint.WindowSkin;

namespace RhythmHint;

/// <summary>
/// 曲库的「打开文件」（2026-12-14 用户定：玩家自己的谱、下载的谱放在哪都要能打开，曲库加打开文件和常用文件夹）。
/// 游戏里没有系统的文件对话框，这里在编辑器里逐层浏览文件夹：上面是地址栏（可粘贴路径）和常用位置（Worlds、创意工坊、此电脑、常用文件夹），
/// 下面列出子文件夹和 .adofai 文件；含关卡的文件夹可以直接「打开关卡」（用哪个 .adofai 同游戏，见 <see cref="LevelHeader.LevelFile"/>）。
/// 选中的关卡交给曲库载入（<see cref="_browsePicked"/>），打开过的会进「最近编辑」。当前文件夹可加入常用文件夹，
/// 里面的关卡和创意工坊的一起列在「自制关卡」（<see cref="Settings.EditorFolders"/>）。
/// </summary>
internal sealed partial class EditorLayer
{
    private const string PathField = "rh-ed-path";
    private bool _browseSubmit;   // 地址栏里按了 Enter（Update 里认出来，界面里跳转）
    private const float BrowseRow = 46;
    private const int BrowseLimit = 600;   // 一个文件夹最多列多少项（再多的不列，免得卡）

    private sealed class BrowseItem
    {
        public BrowseItem(string name, string path, bool folder, string level, bool backup)
        {
            Name = name;
            Path = path;
            Folder = folder;
            Level = level;
            Backup = backup;
        }

        public string Name { get; }

        public string Path { get; }

        public bool Folder { get; }

        /// <summary>文件夹里游戏会用的那个 .adofai（不含关卡为空串）；文件本身时是它自己。</summary>
        public string Level { get; }

        /// <summary>游戏编辑器自动存的备份（backup_ 开头）：压暗显示。</summary>
        public bool Backup { get; }
    }

    private bool _browsing;
    private float _browseAt = -10;
    private string _browseDir = string.Empty;     // 空串是「此电脑」（列出各个磁盘）
    private string _browseText = string.Empty;    // 地址栏里的字
    private string _browseError = string.Empty;
    private readonly List<BrowseItem> _browseItems = new();
    private float _browseScroll;
    private string? _browsePicked;                // 选中的关卡文件，曲库下一帧载入

    private void OpenBrowser()
    {
        _browsing = true;
        _browseAt = Now;
        var start = Main.Settings.EditorBrowseFolder;
        Navigate(start.Length > 0 && Directory.Exists(start) ? start : WorldsFolder());
    }

    private void CloseBrowser() => _browsing = false;

    private static string? _worldsFolder;
    private static string? _workshopFolder;

    /// <summary>文档里的 Worlds 文件夹；没有时为文档。查一次记住（界面每帧都要，不每帧查硬盘）。</summary>
    private static string WorldsFolder()
    {
        if (_worldsFolder == null)
        {
            var worlds = LevelLibrary.WorldsFolder();
            _worldsFolder = worlds.Length > 0 && Directory.Exists(worlds) ? worlds : Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        }

        return _worldsFolder;
    }

    /// <summary>创意工坊下载的关卡；找不到为空串。查一次记住。</summary>
    private static string WorkshopFolder()
    {
        if (_workshopFolder == null)
        {
            var workshop = LevelLibrary.WorkshopFolder();
            _workshopFolder = workshop.Length > 0 && Directory.Exists(workshop) ? workshop : string.Empty;
        }

        return _workshopFolder;
    }

    /// <summary>常用文件夹（设置里用 | 隔开）。</summary>
    internal static List<string> CommonFolders() =>
        Main.Settings.EditorFolders.Split('|').Select(f => f.Trim()).Where(f => f.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    private static void SaveCommonFolders(List<string> folders)
    {
        Main.Settings.EditorFolders = string.Join("|", folders);
        Main.Settings.Save(Main.Mod);
    }

    /// <summary>进入一个文件夹（空串是「此电脑」）：列出子文件夹和 .adofai。读不了时留在原处，说明原因。</summary>
    private System.Threading.Tasks.Task<(string Dir, List<BrowseItem>? Items, string Error)>? _browseLoad;

    /// <summary>
    /// 进入一个文件夹（空串是「此电脑」）：列出子文件夹和 .adofai。读硬盘（列文件夹、看每个子文件夹里有没有关卡、问各个盘准备好没有）在后台线程做，
    /// 读好了在界面里换上（<see cref="PollBrowse"/>）；读不了时留在原处，说明原因。2026-12-14 主会话审查：原来在主线程上逐个读，进大文件夹会卡。
    /// </summary>
    private void Navigate(string dir)
    {
        _browseLoad = System.Threading.Tasks.Task.Run(() => List(dir));
    }

    private static (string Dir, List<BrowseItem>? Items, string Error) List(string dir)
    {
        var items = new List<BrowseItem>();
        try
        {
            if (dir.Length == 0)
            {
                foreach (var drive in DriveInfo.GetDrives())
                {
                    if (drive.IsReady)
                    {
                        items.Add(new BrowseItem(drive.Name, drive.RootDirectory.FullName, true, string.Empty, false));
                    }
                }
            }
            else
            {
                dir = Path.GetFullPath(dir);
                foreach (var sub in Directory.GetDirectories(dir).OrderBy(d => d, StringComparer.OrdinalIgnoreCase).Take(BrowseLimit))
                {
                    var info = new DirectoryInfo(sub);
                    if ((info.Attributes & (FileAttributes.Hidden | FileAttributes.System)) != 0)
                    {
                        continue;
                    }

                    items.Add(new BrowseItem(info.Name, sub, true, LevelIn(sub), false));
                }

                foreach (var file in Directory.GetFiles(dir, "*.adofai").OrderBy(f => f, StringComparer.OrdinalIgnoreCase).Take(BrowseLimit))
                {
                    var name = Path.GetFileName(file);
                    items.Add(new BrowseItem(name, file, false, file, name.StartsWith("backup", StringComparison.OrdinalIgnoreCase)));
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return (dir, null, ex.Message);
        }

        return (dir, items, string.Empty);
    }

    /// <summary>后台读好的文件夹内容换上（界面每次画之前调用）。</summary>
    private void PollBrowse()
    {
        if (_browseLoad is not { IsCompleted: true } load)
        {
            return;
        }

        _browseLoad = null;
        var (dir, items, error) = load.Result;
        if (items == null)
        {
            _browseError = Lang.T("无法打开此文件夹：{0}", error);
            _browseText = _browseDir;
            return;
        }

        _browseDir = dir;
        _browseText = dir;
        _browseError = string.Empty;
        _browseItems.Clear();
        _browseItems.AddRange(items);
        _browseScroll = 0;
        Motion.Set("ed:bscroll", 0);
        _browseAt = Mathf.Max(_browseAt, Now - 0.2f); // 换文件夹时列表重新一行行进来（打开时的整体淡入不重来）
        _browseListAt = Now;
        if (dir.Length > 0)
        {
            Main.Settings.EditorBrowseFolder = dir;
        }
    }

    private float _browseListAt = -10;

    /// <summary>文件夹里游戏会用的那个关卡文件；没有关卡或读不了时为空串。</summary>
    private static string LevelIn(string folder)
    {
        try
        {
            return LevelHeader.LevelFile(Directory.GetFiles(folder, "*.adofai")) ?? string.Empty;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return string.Empty; // 没权限的文件夹：当作不含关卡，点进去时再说明原因
        }
    }

    private void Up()
    {
        if (_browseDir.Length == 0)
        {
            return;
        }

        var parent = Path.GetDirectoryName(_browseDir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        Navigate(string.IsNullOrEmpty(parent) || string.Equals(parent, _browseDir, StringComparison.OrdinalIgnoreCase) ? string.Empty : parent!);
    }

    private void Pick(string level)
    {
        Main.Settings.Save(Main.Mod); // 记住这次浏览到的文件夹
        _browsePicked = level;
        CloseBrowser();
    }

    private void BrowseKeys()
    {
        if (Pressed(KeyCode.Backspace))
        {
            Up();
        }
    }

    /// <summary>浏览面板：背后压暗，面板由略小、由淡到实地出现；列表一行行进来。</summary>
    private void DrawBrowser(Rect whole)
    {
        PollBrowse();
        var p = Settle(Phase(_browseAt, 0, 0.3f));
        var saved = Alpha;
        Alpha = saved * p;
        Fill(whole, With(Color.black, 0.72f));
        var w = Mathf.Min(1000, whole.width - 160);
        var h = Mathf.Min(760, whole.height - 120);
        var r = new Rect(whole.center.x - (w / 2), whole.center.y - (h / 2), w, h);
        var matrix = GUI.matrix;
        if (p < 1 && !Motion.Reduced)
        {
            GUIUtility.ScaleAroundPivot(Vector2.one * Mathf.Lerp(0.95f, 1, p), r.center);
        }

        try
        {
            // 不透明的底：底下曲库的封面、标题、列表不透上来（2026-12-14 用户：打开文件的界面有透明度问题）
            Fill(r, new Color(0.06f, 0.064f, 0.08f, 1f), Ui.CardRadius);
            Stroke(r, With(Color.white, 0.08f), 1, Ui.CardRadius);
            var x = r.x + 32;
            var iw = r.width - 64;
            Label(new Rect(x, r.y + 24, iw, 36), Lang.T("打开关卡文件"), 25, Text, Face.Display);
            Label(new Rect(x, r.y + 62, iw, 20), Lang.T("可选择任意 .adofai 文件进行编辑。将文件夹加入常用文件夹后，其中的关卡会列在「自制关卡」中。"), 13, Text3);

            // 地址栏：上一级、路径（可粘贴后按 Enter）、前往
            var bar = r.y + 96;
            if (_ui.Button("bup", new Rect(x, bar, 42, 40), string.Empty, "prev", ButtonKind.Normal) && _browseDir.Length > 0)
            {
                Up();
            }

            var go = Lang.T("前往");
            var gw = Ui.ButtonWidth(go, null);
            var field = new Rect(x + 52, bar, iw - 52 - gw - 10, 40);
            Fill(field, With(Color.white, 0.05f), 10);
            Stroke(field, With(Color.white, 0.08f), 1, 10);
            var shown = _browseDir.Length == 0 && GUI.GetNameOfFocusedControl() != PathField ? Lang.T("此电脑") : _browseText;
            var typed = _ui.TextField(PathField, new Rect(field.x + 12, field.y, field.width - 24, field.height), shown, 13, out _);
            if (typed != shown)
            {
                _browseText = typed;
            }

            var enter = _browseSubmit && Event.current.type == EventType.Repaint;
            if (_ui.Button("bgo", new Rect(field.xMax + 10, bar, gw, 40), go, null, ButtonKind.Normal) || enter)
            {
                _browseSubmit = false;
                GUIUtility.keyboardControl = 0;
                Navigate(_browseText.Trim().Trim('"'));
            }

            Places(new Rect(x, bar + 52, iw, 34));
            if (_browseError.Length > 0)
            {
                Label(new Rect(x, bar + 92, iw, 20), _browseError, 13, Danger);
            }

            var list = new Rect(x, bar + 116, iw, r.yMax - (bar + 116) - 78);
            BrowseList(list);
            BrowseFooter(new Rect(x, r.yMax - 62, iw, 40));
        }
        finally
        {
            GUI.matrix = matrix;
            Alpha = saved;
        }
    }

    /// <summary>常用位置：Worlds、创意工坊、此电脑，再是常用文件夹（每个带一个移出按钮）。</summary>
    private void Places(Rect r)
    {
        var x = r.x;
        var places = new List<(string Id, string Label, string Path)> { ("worlds", Lang.T("Worlds 文件夹"), WorldsFolder()) };
        var workshop = WorkshopFolder();
        if (workshop.Length > 0)
        {
            places.Add(("workshop", Lang.T("创意工坊"), workshop));
        }

        places.Add(("drives", Lang.T("此电脑"), string.Empty));
        foreach (var (id, label, path) in places)
        {
            var bw = Ui.ButtonWidth(label, null) - 8;
            if (_ui.Button("bp" + id, new Rect(x, r.y, bw, r.height), label, null, ButtonKind.Ghost))
            {
                Navigate(path);
            }

            x += bw + 8;
        }

        var common = CommonFolders();
        if (common.Count == 0)
        {
            return;
        }

        x += 12;
        Label(new Rect(x, r.y, 80, r.height), Lang.T("常用文件夹"), 12, Text3);
        x += Measure(Lang.T("常用文件夹"), 12).x + 10;
        foreach (var folder in common)
        {
            var name = Path.GetFileName(folder.TrimEnd('\\', '/'));
            var label = Ellipsize(name.Length > 0 ? name : folder, 13, 160);
            var bw = Measure(label, 13).x + 52;
            if (x + bw > r.xMax)
            {
                break;
            }

            var chip = new Rect(x, r.y, bw, r.height);
            var hover = _ui.Hover("bc" + folder, chip);
            Fill(chip, With(Ok, 0.12f + (0.06f * hover)), 10);
            Label(new Rect(chip.x + 12, chip.y, bw - 40, chip.height), label, 13, Mix(Text2, Text, hover));
            var remove = new Rect(chip.xMax - 30, chip.y + 5, 24, 24);
            var rh = _ui.Hover("bcx" + folder, remove);
            Label(remove, "×", 15, Mix(Text3, Danger, rh), anchor: TextAnchor.MiddleCenter);
            if (_ui.Click(remove))
            {
                common.Remove(folder);
                SaveCommonFolders(common);
                _library.Refresh();
                Toast(Lang.T("已将 {0} 移出常用文件夹。", label), true);
                return;
            }

            if (_ui.Click(chip))
            {
                Navigate(folder);
            }

            x += bw + 8;
        }
    }

    private void BrowseList(Rect r)
    {
        Fill(r, With(Color.black, 0.18f), 12);
        if (_browseItems.Count == 0)
        {
            Label(r, Lang.T("此文件夹中没有关卡文件或子文件夹。"), 13, Text3, anchor: TextAnchor.MiddleCenter);
            return;
        }

        // 滚轮：目标位置缓过去
        var e = Event.current;
        var max = Mathf.Max(0, (_browseItems.Count * BrowseRow) - r.height + 8);
        if (e.type == EventType.ScrollWheel && r.Contains(e.mousePosition))
        {
            _browseScroll = Mathf.Clamp(_browseScroll + (e.delta.y * 40), 0, max);
            e.Use();
        }

        var scroll = Motion.Reduced ? _browseScroll : Motion.Animate("ed:bscroll", _browseScroll, Motion.Feedback);
        var clip = _ui.Clip;
        GUI.BeginGroup(r);
        _ui.Clip = new Rect(0, 0, r.width, r.height);
        try
        {
            var first = Mathf.Max(0, (int)(scroll / BrowseRow));
            var last = Mathf.Min(_browseItems.Count - 1, (int)((scroll + r.height) / BrowseRow) + 1);
            // 点一行可能当场换掉列表（进了子文件夹）：每次都按现在的条数判断（2026-12-14 用户日志：这里下标越界）
            for (var i = first; i <= last && i < _browseItems.Count; i++)
            {
                var item = _browseItems[i];
                var row = new Rect(6, 4 + (i * BrowseRow) - scroll, r.width - 12, BrowseRow - 4);
                var build = Build(_browseListAt, Mathf.Min(i - first, 12) * 0.02f, 0.3f);
                var index = i;
                Shifted(-16 * (1 - build), 0, build, () => BrowseRowDraw(item, row, index));
            }
        }
        finally
        {
            _ui.Clip = clip;
            GUI.EndGroup();
        }

        if (max > 0)
        {
            // 滚动条（只是位置指示）
            var bh = Mathf.Max(30, r.height * r.height / (r.height + max));
            var by = r.y + ((r.height - bh) * (scroll / max));
            Fill(new Rect(r.xMax - 5, by, 3, bh), With(Color.white, 0.18f), 2);
        }
    }

    private void BrowseRowDraw(BrowseItem item, Rect row, int index)
    {
        var hover = _ui.Hover("br" + index + item.Path, row);
        if (hover > 0.01f)
        {
            Fill(row, With(Color.white, 0.05f * hover), 9);
        }

        var dim = item.Backup ? 0.5f : 1f;
        var color = With(item.Folder ? Text2 : Ok, dim);
        Icon(new Vector2(row.x + 22, row.center.y), 17, item.Folder ? "folder" : "play", color);
        var textW = row.width - 220;
        Label(new Rect(row.x + 44, row.y, textW, row.height), Ellipsize(item.Name, 14, textW), 14, With(item.Folder ? Text : Text, dim));
        if (item.Backup)
        {
            Ui.Tag(new Vector2(row.x + 52 + Mathf.Min(Measure(item.Name, 14).x, textW), row.y + 11), Lang.T("备份"), Text3);
        }

        // 含关卡的文件夹：右边「打开关卡」直接打开里面游戏会用的那个 .adofai
        if (item.Folder && item.Level.Length > 0)
        {
            var open = Lang.T("打开关卡");
            var ow = Ui.ButtonWidth(open, null);
            if (_ui.Button("bo" + index, new Rect(row.xMax - ow - 8, row.y + 5, ow, row.height - 10), open, null, ButtonKind.Normal))
            {
                Pick(item.Level);
                return;
            }
        }

        if (_ui.Click(row))
        {
            if (item.Folder)
            {
                Navigate(item.Path);
            }
            else
            {
                Pick(item.Path);
            }
        }
    }

    private void BrowseFooter(Rect r)
    {
        var cancel = Lang.T("取消");
        var cw = Ui.ButtonWidth(cancel, null);
        if (_ui.Button("bcancel", new Rect(r.xMax - cw, r.y, cw, r.height), cancel, null, ButtonKind.Ghost))
        {
            CloseBrowser();
        }

        if (_browseDir.Length == 0)
        {
            return;
        }

        var common = CommonFolders();
        var already = common.Any(f => string.Equals(f.TrimEnd('\\', '/'), _browseDir.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase)); // 不每帧问硬盘
        var label = already ? Lang.T("已在常用文件夹中") : Lang.T("加入常用文件夹");
        var aw = Ui.ButtonWidth(label, "plus");
        if (_ui.Button("badd", new Rect(r.x, r.y, aw, r.height), label, already ? "check" : "plus", ButtonKind.Normal) && !already)
        {
            common.Add(_browseDir);
            SaveCommonFolders(common);
            _library.Refresh();
            Toast(Lang.T("已将 {0} 加入常用文件夹，曲库顶部已增加同名分页。", Path.GetFileName(_browseDir.TrimEnd('\\', '/'))), true);
        }
    }
}
