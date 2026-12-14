using System;
using System.IO;
using RhythmHint.Core;
using UnityEngine;
using static RhythmHint.WindowSkin;

namespace RhythmHint;

/// <summary>
/// 手序信息抽屉（示意页 v2 第 3 页）：从右边滑出、后面压暗。只放要填的三项（作者、说明、文件名）和保存位置，
/// 谱面信息只读；字号、间距大，一组之间留出整行空白。
/// 编辑页的抽屉分「手序信息」「快捷键」两页；曲库页（<paramref name="s"/> 为 null）只有快捷键（见 .Shortcuts）。
/// </summary>
internal sealed partial class EditorLayer
{
    private const float DrawerWidth = 560;
    private const string AuthorField = "rh-ed-author";
    private const string CommentField = "rh-ed-comment";
    private const string FileField = "rh-ed-file";

    private float _drawerAt = -10;   // 抽屉这次打开的时间（里面的内容一段段进来）
    private bool _drawerWas;
    private string _fileText = string.Empty;  // 文件名输入框里的字（不含 .json；不合法时先留在框里）
    private string _fileFor = string.Empty;   // _fileText 是哪个文档、哪个文件名时填的
    private GUIStyle? _areaStyle;

    private void Drawer(EditSession? s, Rect whole)
    {
        if (_drawer && !_drawerWas)
        {
            _drawerAt = Now;
        }

        _drawerWas = _drawer;
        var shown = Motion.Animate("ed:drawer", _drawer ? 1 : 0, Motion.Page);
        if (shown < 0.002f)
        {
            return;
        }

        var saved = Alpha;
        Alpha = saved * shown;
        Fill(whole, With(Color.black, 0.45f));
        if (_drawer && _ui.Interactive && Event.current.type == EventType.MouseDown && Event.current.mousePosition.x < whole.width - DrawerWidth)
        {
            _drawer = false;
            GUIUtility.keyboardControl = 0;
            Event.current.Use();
        }

        Alpha = saved;
        // 从右边滑出；精简动效时原地淡入
        var x = whole.width - (DrawerWidth * (Motion.Reduced ? 1 : shown));
        var r = new Rect(x, 0, DrawerWidth, whole.height);
        Alpha = saved * (Motion.Reduced ? shown : 1);
        Fill(r, new Color(0.07f, 0.075f, 0.088f, 1f));
        Fill(new Rect(r.x, r.y, 1, r.height), With(Color.white, 0.07f));
        var interactive = _ui.Interactive;
        _ui.Interactive = interactive && _drawer && _modal == null;
        var content = Build(_drawerAt, 0.08f, 0.5f);
        Shifted(36 * (1 - content), 0, _drawer ? content : 1, () => DrawerContents(s, new Rect(r.x + 44, r.y + 40, r.width - 88, r.height - 80)));
        _ui.Interactive = interactive;
        Alpha = saved;
    }

    private void DrawerContents(EditSession? s, Rect r)
    {
        if (_ui.Button("drawerclose", new Rect(r.xMax - 36, r.y + 2, 36, 36), string.Empty, "close", ButtonKind.Ghost))
        {
            _drawer = false;
            GUIUtility.keyboardControl = 0;
        }

        if (s == null)
        {
            Label(new Rect(r.x, r.y, r.width, 40), Lang.T("快捷键"), 25, Text, Face.Display);
        }
        else
        {
            var pages = new[] { Lang.T("手序信息"), Lang.T("快捷键") };
            var picked = _ui.Segmented("drawertab", new Rect(r.x, r.y + 2, Ui.SegmentedWidth(pages), 36), pages, _drawerTab);
            if (picked != _drawerTab && picked >= 0)
            {
                _drawerTab = picked;
                GUIUtility.keyboardControl = 0;
            }
        }

        if (s == null || _drawerTab == 1)
        {
            ShortcutList(s, new Rect(r.x, r.y + 76, r.width, r.height - 76));
            return;
        }

        var tab = s.Tab;
        var doc = tab.Doc;

        var y = r.y + 76;
        Section(r.x, ref y, Lang.T("手序"));
        FieldLabel(r.x, ref y, Lang.T("手序作者"));
        var author = TextBox(AuthorField, new Rect(r.x, y, r.width, 46), doc.Author);
        if (author != doc.Author)
        {
            doc.Author = author;
            s.Touched(tab);
        }

        y += 46 + 20;
        FieldLabel(r.x, ref y, Lang.T("说明"));
        var comment = Area(CommentField, new Rect(r.x, y, r.width, 96), doc.Comment);
        if (comment != doc.Comment)
        {
            doc.Comment = comment;
            s.Touched(tab);
        }

        y += 96 + 20;
        FieldLabel(r.x, ref y, Lang.T("文件名"));
        var key = doc.DraftId + "|" + doc.FileName;
        if (_fileFor != key && GUI.GetNameOfFocusedControl() != FileField)
        {
            _fileFor = key;
            _fileText = Path.GetFileNameWithoutExtension(doc.FileName);
        }

        var fileBox = new Rect(r.x, y, r.width, 46);
        _fileText = TextBox(FileField, new Rect(fileBox.x, fileBox.y, fileBox.width - 56, fileBox.height), _fileText, suffix: true);
        Label(new Rect(fileBox.xMax - 56, fileBox.y, 44, fileBox.height), ".json", 13, Text3, Face.Mono, anchor: TextAnchor.MiddleRight);
        var wanted = _fileText.Trim() + ".json";
        var usable = EditDraft.UsableFileName(wanted);
        if (usable && wanted != doc.FileName)
        {
            doc.FileName = wanted;
            _fileFor = doc.DraftId + "|" + doc.FileName;
            s.Touched(tab);
        }

        y += 46 + 6;
        if (!usable)
        {
            // 分开说明原因（2026-12-14 主会话审查：过长也报成「不得为空或含非法字符」）
            var why = _fileText.Trim().Length == 0 ? Lang.T("文件名不得为空。")
                : wanted.Length > 255 ? Lang.T("文件名过长，不得超过 250 个字符。")
                : Lang.T("文件名不得包含 \\ / : * ? \" < > | 等字符。");
            Label(new Rect(r.x, y, r.width, 20), why, 12, Danger);
        }

        y += 40;
        Section(r.x, ref y, Lang.T("谱面"));
        var chart = Lang.T("曲名 {0}　　曲师 {1}　　谱师 {2}", Blank(doc.Song), Blank(doc.Artist), Blank(doc.Charter));
        var ch = WrappedHeight(chart, 14, r.width);
        Label(new Rect(r.x, y, r.width, ch), chart, 14, Text2, wrap: true, anchor: TextAnchor.UpperLeft);
        y += ch + 8;
        Label(new Rect(r.x, y, r.width, 20), Lang.T("以上信息取自关卡文件，不可修改。"), 13, Text3);
        y += 56;

        Section(r.x, ref y, Lang.T("保存位置"));
        var path = Path.Combine(FingeringSource.Folder, doc.FileName);
        var box = new Rect(r.x, y, r.width, 44);
        Fill(box, With(Color.white, 0.04f), 10);
        Label(new Rect(box.x + 16, box.y, box.width - 32, box.height), Ellipsize(ShortPath(path), 12, box.width - 32, Face.Mono), 12, Text2, Face.Mono);
        y += 52;
        var note = Lang.T("同名文件属于其他谱面、其他键数或其他作者时，另存为「名称 (2).json」。他人分享的手序放入手序文件夹后，即可在曲库中看到。");
        var nh = WrappedHeight(note, 13, r.width);
        Label(new Rect(r.x, y, r.width, nh), note, 13, Text3, wrap: true, anchor: TextAnchor.UpperLeft);
        y += nh + 40;

        Section(r.x, ref y, Lang.T("编辑"));
        var rowW = r.width - 60;
        Label(new Rect(r.x, y, rowW, 26), Lang.T("更改键位后自动选中下一个音符"), 14, Text2);
        var sw = new Rect(r.xMax - 46, y, 46, 26);
        _autoAdvance = _ui.SwitchControl("autoadvance", sw, new Rect(r.x, y, r.width, 26), _autoAdvance);

        var folder = Lang.T("打开手序文件夹");
        if (_ui.Button("folder", new Rect(r.x, r.yMax - 44, Ui.ButtonWidth(folder, "folder") + 8, 44), folder, "folder"))
        {
            Main.Overlay?.OpenFingeringFolder();
        }
    }

    private static string Blank(string text) => text.Length > 0 ? text : "—";

    /// <summary>手序文件夹在 Mod 目录里，路径很长：从 Mods 开始写。</summary>
    private static string ShortPath(string path)
    {
        var i = path.IndexOf(Path.DirectorySeparatorChar + "Mods" + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
        return i >= 0 ? path.Substring(i + 1) : path;
    }

    private static void Section(float x, ref float y, string title)
    {
        Label(new Rect(x, y, 300, 18), title, 12, Text3);
        y += 28;
    }

    private static void FieldLabel(float x, ref float y, string title)
    {
        Label(new Rect(x, y, 300, 20), title, 14, Text2, bold: true);
        y += 28;
    }

    /// <summary>输入框：玻璃底、聚焦时描一圈主色。</summary>
    private string TextBox(string name, Rect r, string text, bool suffix = false)
    {
        var focused = GUI.GetNameOfFocusedControl() == name;
        Fill(r, With(Color.white, focused ? 0.06f : 0.04f), 12);
        Stroke(r, focused ? With(Ok, 0.8f) : With(Color.white, 0.07f), focused ? 1.5f : 1, 12);
        var result = _ui.TextField(name, new Rect(r.x + 16, r.y, r.width - (suffix ? 16 : 32), r.height), text, 15, out _);
        return result.Length > EditDocument.MaxNameLength ? result.Substring(0, EditDocument.MaxNameLength) : result;
    }

    /// <summary>多行输入框（说明）。</summary>
    private string Area(string name, Rect r, string text)
    {
        var focused = GUI.GetNameOfFocusedControl() == name;
        Fill(r, With(Color.white, focused ? 0.06f : 0.04f), 12);
        Stroke(r, focused ? With(Ok, 0.8f) : With(Color.white, 0.07f), focused ? 1.5f : 1, 12);
        if (!_ui.Interactive)
        {
            Label(new Rect(r.x + 16, r.y + 12, r.width - 32, r.height - 24), text, 14, Text, wrap: true, anchor: TextAnchor.UpperLeft);
            return text;
        }

        var style = InputStyle(14, Text);
        _areaStyle ??= new GUIStyle(style);
        _areaStyle.font = style.font;
        _areaStyle.fontSize = style.fontSize;
        _areaStyle.normal.textColor = style.normal.textColor;
        _areaStyle.focused.textColor = style.focused.textColor;
        _areaStyle.wordWrap = true;
        _areaStyle.alignment = TextAnchor.UpperLeft;
        GUI.SetNextControlName(name);
        var result = GUI.TextArea(new Rect(r.x + 16, r.y + 12, r.width - 32, r.height - 24), text, EditDocument.MaxCommentLength, _areaStyle);
        return result;
    }
}
