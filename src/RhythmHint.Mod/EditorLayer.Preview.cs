using System.IO;

namespace RhythmHint;

/// <summary>曲库的试听（见 <see cref="LibraryPreview"/>）：只在曲库页、编辑器开着、没被加载界面盖着、没关掉试听时放选中的那一关。</summary>
internal sealed partial class EditorLayer
{
    private readonly LibraryPreview _preview = new();

    private void TickPreview()
    {
        var level = _visible && _page == Page.Library && !LoadingScreen.Active && !Main.Settings.EditorPreviewOff
            && _libSelected >= 0 && _libSelected < _entries.Count ? _entries[_libSelected].Level : null;
        var song = level != null && level.Header.SongFile.Length > 0 ? Path.Combine(level.Folder, level.Header.SongFile) : string.Empty;
        _preview.Tick(song, level?.Header.PreviewStart ?? 0, level?.Header.PreviewDuration ?? 0);
    }
}
