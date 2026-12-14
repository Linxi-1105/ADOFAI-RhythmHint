using System;
using System.IO;
using System.Text;

namespace RhythmHint.Core;

/// <summary>
/// 游戏内手序编辑器的「保存」：直接写进游戏的手序文件夹（网页版要选文件夹、游戏装在 Program Files 时还要走中转文件夹，游戏里都不用了）。
/// 文件名按 <see cref="FingeringInbox.SaveName"/>：同名的是另一首谱、别的键数或别人的手序时另存「名字 (2).json」……，
/// 游戏这一关正用着的那份直接覆盖。先写临时文件再换上：写到一半退出游戏不会留下半份手序。
/// </summary>
public static class EditSaver
{
    /// <summary>
    /// 作者填成 <paramref name="author"/> 存的话会存成哪个文件名（保存对话框里提前显示：文件夹里同名的是别人的手序时会另存「名字 (2).json」）。
    /// 只算不写，文档不变；文件夹还不存在时就是文档的文件名。同名的已有 99 份时抛 <see cref="IOException"/>。
    /// </summary>
    public static string TargetName(EditDocument doc, string folder, string author, DateTimeOffset now)
    {
        if (!Directory.Exists(folder))
        {
            return doc.FileName;
        }

        var file = doc.ToFingering(now);
        file.Author = author;
        return FingeringInbox.SaveName(folder, doc.FileName, file.ToJson(), doc.UsedFile);
    }

    /// <summary>
    /// 存进 <paramref name="folder"/>，返回存成的文件名。另存成了别的名字时文档的文件名跟着改；记下存进去的这份的指纹（下次用它打开时进度也认得），
    /// 撤销栈记成已保存。写不进去、同名的已有 99 份时抛 <see cref="IOException"/> 或 <see cref="UnauthorizedAccessException"/>，文档不变。
    /// </summary>
    public static string Save(EditDocument doc, EditHistory history, string folder, DateTimeOffset now)
    {
        var step = history.Current;
        var text = doc.ToFingering(now).ToJson();
        Directory.CreateDirectory(folder);
        var name = FingeringInbox.SaveName(folder, doc.FileName, text, doc.UsedFile);
        var path = Path.Combine(folder, name);
        var temp = path + ".tmp";
        File.WriteAllText(temp, text, new UTF8Encoding(false));
        if (File.Exists(path))
        {
            File.Delete(path);
        }

        File.Move(temp, path);
        doc.SavedBase = doc.BaseFor(name);
        doc.FileName = name;
        history.MarkSaved(step);
        doc.MarkMetaSaved();
        return name;
    }
}
