using System.Linq;
using System.Text;
using RhythmHint.Core;
using Xunit;
using static RhythmHint.Core.Tests.EditFixture;
using V131 = RhythmHint131.Core;

namespace RhythmHint.Core.Tests;

/// <summary>游戏内手序编辑器直接存进手序文件夹（同名另存规则同 FingeringInbox.SaveName / model.js 的 saveName）。</summary>
public sealed class EditSaverTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 12, 14, 12, 0, 0, TimeSpan.Zero);
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "rhythmhint-save-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, recursive: true);
        }
    }

    private void Put(string name, CustomFingering f)
    {
        Directory.CreateDirectory(_folder);
        File.WriteAllText(Path.Combine(_folder, name), f.ToJson(), new UTF8Encoding(false));
    }

    private static CustomFingering By(string author)
    {
        var f = Fingering();
        f.Author = author;
        return f;
    }

    [Fact]
    public void SavingWritesTheFileAndCountsAsSaved()
    {
        var doc = Doc();
        var h = new EditHistory(doc);
        h.Apply(EditOps.ToLane(doc, new[] { doc.Notes[0] }, 0));
        doc.Comment = "改了第一下";
        Assert.True(h.Dirty && doc.MetaDirty);

        var name = EditSaver.Save(doc, h, _folder, Now);
        Assert.Equal("Artist - Song.json", name);
        Assert.False(h.Dirty || doc.MetaDirty);
        Assert.False(File.Exists(Path.Combine(_folder, name + ".tmp")));

        var back = CustomFingering.Parse(File.ReadAllText(Path.Combine(_folder, name)));
        Assert.Equal("改了第一下", back.Comment);
        Assert.Equal(new[] { 0 }, back.Notes[0].Lanes.Keys);

        // 下次游戏用存进去的这份打开时，进度认得（上次存进游戏的那份）
        var draft = EditDraft.Parse(EditDraft.Of(doc, true, Now).ToJson())!;
        var reopened = EditDocument.FromFingering(back, FromAuto, fileName: name, usedFile: name, sessionId: "8-abc");
        Assert.True(draft.Matches(reopened));
    }

    [Fact]
    public void AnotherAuthorsFingeringOfTheSameLevelIsNotOverwritten()
    {
        Put("Artist - Song.json", By("Mika"));
        var doc = Doc();
        var name = EditSaver.Save(doc, new EditHistory(doc), _folder, Now);
        Assert.Equal("Artist - Song (2).json", name);
        Assert.Equal(name, doc.FileName);
        Assert.Equal("Mika", CustomFingering.Parse(File.ReadAllText(Path.Combine(_folder, "Artist - Song.json"))).Author);
    }

    [Fact]
    public void TheTargetNameFollowsTheAuthorTypedInTheSaveDialog()
    {
        // 保存对话框按玩家填的作者提前算文件名：别人的同名手序在时另存 (2)，同一位作者直接覆盖；只算不写
        Put("Artist - Song.json", By("Mika"));
        var doc = Doc();
        Assert.Equal("Artist - Song (2).json", EditSaver.TargetName(doc, _folder, "Felix", Now));
        Assert.Equal("Artist - Song.json", EditSaver.TargetName(doc, _folder, "Mika", Now));
        Assert.False(File.Exists(Path.Combine(_folder, "Artist - Song (2).json")));
        Assert.Equal("Felix", doc.Author);
    }

    [Fact]
    public void TheAuthorsOwnFingeringIsUpdated()
    {
        Put("Artist - Song.json", By("felix "));
        var doc = Doc();
        Assert.Equal("Artist - Song.json", EditSaver.Save(doc, new EditHistory(doc), _folder, Now));
    }

    [Fact]
    public void AFileOfAnotherChartIsNotOverwrittenEvenWhenItWasOpenedAsTheUsedFile()
    {
        // 复现（2026-12-14 主会话审查）：曲库选过 A 的手序卡片、再换到 B 开始编辑，B 的文档 UsedFile 是 A.json，保存时把 A 的手序整份覆盖
        var other = Fingering(hits: Hits.Select(h => h with { Time = (h.Time * 2) + 1 }).ToArray()); // 另一首谱：时间不同，谱面指纹也不同
        Put("Artist - Song.json", other);
        var doc = EditDocument.FromFingering(Fingering(), usedFile: "Artist - Song.json", sessionId: "8-abc");
        Assert.Equal("Artist - Song (2).json", EditSaver.Save(doc, new EditHistory(doc), _folder, Now));
        Assert.Equal(other.Charts, CustomFingering.Parse(File.ReadAllText(Path.Combine(_folder, "Artist - Song.json"))).Charts);
    }

    [Fact]
    public void TheFileTheGameUsesIsOverwrittenEvenByAnotherAuthor()
    {
        Put("Artist - Song.json", By("Mika"));
        var doc = EditDocument.FromFingering(Fingering(), usedFile: "artist - song.json", sessionId: "8-abc");
        Assert.Equal("Artist - Song.json", EditSaver.Save(doc, new EditHistory(doc), _folder, Now));
        Assert.Equal("Felix", CustomFingering.Parse(File.ReadAllText(Path.Combine(_folder, "Artist - Song.json"))).Author);
    }

    [Fact]
    public void ASavedFileIsReadBy131TheSameWay()
    {
        var doc = Doc();
        var h = new EditHistory(doc);
        h.Apply(EditOps.Set(doc, doc.Notes[2], new[] { 1, 2 })); // 跨手双押
        h.Apply(EditOps.Mirror(doc, new[] { doc.Notes[4] }));     // 长按换到 K
        var name = EditSaver.Save(doc, h, _folder, Now);
        var text = File.ReadAllText(Path.Combine(_folder, name));
        var now = CustomFingering.Parse(text);
        var old = V131.CustomFingering.Parse(text);
        Assert.Equal(now.Notes.Count, old.Notes.Count);
        for (var i = 0; i < now.Notes.Count; i++)
        {
            Assert.Equal(now.Notes[i].Lanes, old.Notes[i].Lanes);
            Assert.Equal(now.Notes[i].LastTileIndex, old.Notes[i].LastTileIndex);
        }

        Assert.Equal(now.Charts, old.Charts);
    }
}
