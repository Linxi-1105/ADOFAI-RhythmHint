using System;
using System.IO;
using RhythmHint.Core;
using UnityEngine;
using static RhythmHint.WindowSkin;

namespace RhythmHint;

/// <summary>
/// 保存前的对话框（2026-12-14 用户：保存手序的时候应该提示输入类似于说明之类的东西）：填手序作者和说明（文件格式里本来就有，不改格式），
/// 下面写明将保存成哪个文件。作者预填：打开的是已有手序就用它原来的，新建的用上次保存时填的名字（<see cref="Settings.EditorAuthor"/>）。
/// 文件夹里同名的是别人的手序时会另存「名字 (2).json」（<see cref="EditSaver.TargetName"/>），对话框里说明不会覆盖原文件。
/// Enter 保存（作者框里按也算，说明框里 Enter 是换行），Esc 先离开输入框、再按取消；按钮上不写键，悬停时提示。窗口开着时游戏收不到按键（编辑器开着就挡）。
/// </summary>
internal sealed partial class EditorLayer
{
    private const string SaveAuthorField = "rh-ed-save-author";
    private const string SaveCommentField = "rh-ed-save-comment";

    private bool _saving;
    private float _savingAt = -10;
    private bool _saveFocus;
    private string _saveAuthor = string.Empty;
    private string _saveComment = string.Empty;
    private string _saveNameFor = "\0";  // _saveName 是按哪个作者算的（作者变了才重算：算文件名要读文件夹里的同名手序）
    private string _saveName = string.Empty;
    private string _saveError = string.Empty;

    /// <summary>手序作者存进文件前的样子：去掉富文本标签和两头的空白（抽屉、保存对话框里填的都按它存）。</summary>
    private static string CleanAuthor(string author) => CustomFingering.PlainText(author).Trim();

    /// <summary>保存（保存按钮、Ctrl S）：先弹对话框填作者和说明。</summary>
    private void Save(EditSession s)
    {
        var doc = s.Tab.Doc;
        _saving = true;
        _savingAt = Now;
        _saveFocus = true;
        _saveAuthor = doc.Author.Length > 0 ? doc.Author : Main.Settings.EditorAuthor;
        _saveComment = doc.Comment;
        _saveNameFor = "\0";
        _saveError = string.Empty;
    }

    private void CancelSave()
    {
        _saving = false;
        GUIUtility.keyboardControl = 0;
    }

    /// <summary>确认：作者、说明写进文档（进撤销以外的「手序信息」，同抽屉里改），记下作者下次预填，再保存。</summary>
    private void ConfirmSave(EditSession s)
    {
        var tab = s.Tab;
        var doc = tab.Doc;
        var author = CleanAuthor(_saveAuthor);
        if (author != doc.Author || _saveComment != doc.Comment)
        {
            doc.Author = author;
            doc.Comment = _saveComment;
            s.Touched(tab);
        }

        if (author.Length > 0 && author != Main.Settings.EditorAuthor)
        {
            Main.Settings.EditorAuthor = author;
            Main.Settings.Save(Main.Mod);
        }

        _saving = false;
        GUIUtility.keyboardControl = 0;
        SaveNow(s);
    }

    /// <summary>按作者框里现在的名字算将保存成的文件名（作者变了才重算）。</summary>
    private void RefreshSaveName(EditSession s)
    {
        var author = CleanAuthor(_saveAuthor);
        if (author == _saveNameFor)
        {
            return;
        }

        _saveNameFor = author;
        try
        {
            _saveName = EditSaver.TargetName(s.Tab.Doc, FingeringSource.Folder, author, DateTimeOffset.Now);
            _saveError = string.Empty;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _saveName = s.Tab.Doc.FileName;
            _saveError = ex.Message;
        }
    }

    /// <summary>对话框：背后压暗，面板由略小、由淡到实地出现（不透明，底下的编辑页不透上来）。</summary>
    private void DrawSaveDialog(Rect whole, EditSession s)
    {
        RefreshSaveName(s);
        var doc = s.Tab.Doc;
        var p = Settle(Phase(_savingAt, 0, 0.28f));
        var saved = Alpha;
        Alpha = saved * p;
        Fill(whole, With(Color.black, 0.72f));
        var w = Mathf.Min(720, whole.width - 160);
        const float h = 560;
        var r = new Rect(whole.center.x - (w / 2), whole.center.y - (h / 2), w, h);
        var matrix = GUI.matrix;
        if (p < 1 && !Motion.Reduced)
        {
            GUIUtility.ScaleAroundPivot(Vector2.one * Mathf.Lerp(0.95f, 1, p), r.center);
        }

        try
        {
            Fill(r, new Color(0.06f, 0.064f, 0.08f, 1f), Ui.CardRadius);
            Stroke(r, With(Color.white, 0.08f), 1, Ui.CardRadius);
            var x = r.x + 36;
            var iw = r.width - 72;
            var y = r.y + 30;
            Label(new Rect(x, y, iw, 36), Lang.T("保存手序"), 25, Text, Face.Display);
            y += 40;
            Label(new Rect(x, y, iw, 20), Lang.T("作者和说明会写进手序文件，分享给他人时对方可以看到。"), 13, Text3);
            y += 40;

            Label(new Rect(x, y, iw, 20), Lang.T("手序作者"), 13, Text2);
            y += 26;
            if (_saveFocus && Event.current.type == EventType.Repaint)
            {
                _saveFocus = false;
                GUI.FocusControl(SaveAuthorField);
            }

            _saveAuthor = TextBox(SaveAuthorField, new Rect(x, y, iw, 46), _saveAuthor);
            y += 46 + 22;

            Label(new Rect(x, y, iw, 20), Lang.T("说明"), 13, Text2);
            Label(new Rect(x + 40, y, iw - 40, 20), Lang.T("可不填，例如适用的键位习惯、参考的视频，或尚待调整的段落。"), 12, Text3);
            y += 26;
            _saveComment = Area(SaveCommentField, new Rect(x, y, iw, 150), _saveComment);
            y += 150 + 20;

            // 将保存成哪个文件；作者不同而另存时说明不会覆盖
            Label(new Rect(x, y, iw, 20), Lang.T("将保存为 {0}", _saveName), 13, Text2, Face.Mono);
            y += 24;
            if (_saveError.Length > 0)
            {
                Label(new Rect(x, y, iw, 20), Lang.T("保存失败：{0}", _saveError), 12, Danger);
            }
            else if (!string.Equals(_saveName, doc.FileName, StringComparison.OrdinalIgnoreCase))
            {
                Label(new Rect(x, y, iw, 40), Lang.T("文件夹中已有同名的其他手序（其他谱面、其他键数或其他作者），本次将另存为新文件，不会覆盖原文件。"), 12, Gold, wrap: true, anchor: TextAnchor.UpperLeft);
            }

            // 按钮：取消（Esc）、保存（Enter）
            var by = r.yMax - 30 - 46;
            var saveLabel = Lang.T("保存");
            var sw = Ui.ButtonWidth(saveLabel, "save", true) + 36;
            var saveRect = new Rect(r.xMax - 36 - sw, by, sw, 46);
            _ui.Hue = Ok;
            _ui.KeyTip("savedlg", saveRect, "Enter");
            if (_ui.Button("savedlg", saveRect, saveLabel, "save", ButtonKind.Primary, true))
            {
                _ui.Hue = Accent;
                ConfirmSave(s);
                return;
            }

            _ui.Hue = Accent;
            var cancel = Lang.T("取消");
            var cw = Ui.ButtonWidth(cancel, "close") + 16;
            var cancelRect = new Rect(saveRect.x - 12 - cw, by + 3, cw, 40);
            _ui.KeyTip("savecancel", cancelRect, "Esc");
            if (_ui.Button("savecancel", cancelRect, cancel, "close", ButtonKind.Ghost))
            {
                CancelSave();
            }
        }
        finally
        {
            GUI.matrix = matrix;
            Alpha = saved;
        }
    }
}
