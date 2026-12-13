using RhythmHint.Core;

namespace RhythmHint.Core.Tests;

/// <summary>越过判定点还没按到的提示渐渐淡掉（2026-12-13 用户：原来越过判定点一段后突然消失，不自然）。</summary>
public class PassedNoteTests
{
    [Fact]
    public void NotesFadeOutAfterThePoint()
    {
        Assert.Equal(1f, PassedNote.Opacity(0.3));
        Assert.Equal(1f, PassedNote.Opacity(0));
        var previous = 1f;
        for (var late = 0.01; late < PassedNote.FadeSeconds; late += 0.01)
        {
            var now = PassedNote.Opacity(-late);
            Assert.InRange(now, 0f, previous);
            previous = now;
        }

        Assert.True(PassedNote.Opacity(-0.02) > 0.9f, "a slightly late note is still almost solid");
        Assert.Equal(0f, PassedNote.Opacity(-PassedNote.FadeSeconds));
    }

    [Fact]
    public void FullyFadedNotesAreNotDrawn()
    {
        Assert.True(PassedNote.Gone(-PassedNote.FadeSeconds));
        Assert.True(PassedNote.Gone(-1));
        Assert.False(PassedNote.Gone(-0.1));
        Assert.False(PassedNote.Gone(0.2));
    }
}
