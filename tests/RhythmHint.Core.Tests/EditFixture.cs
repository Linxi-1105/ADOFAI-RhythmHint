using RhythmHint.Core;

namespace RhythmHint.Core.Tests;

/// <summary>编辑模型测试共用的一小段谱：8 块砖、7 个音符。</summary>
internal static class EditFixture
{
    // 砖 3、4 是一个伪双押，砖 5 长按半秒，砖 6 是 D+K 双押（D 长按 0.25）；第 4、6、7 个音符是自动补齐的
    public static readonly TileHit[] Hits =
    {
        new(1, 1.0), new(2, 1.5), new(3, 2.0), new(4, 2.03), new(5, 2.5, 0.5), new(6, 3.0), new(7, 3.5), new(8, 4.0),
    };

    public static readonly bool[] FromAuto = { false, false, false, true, false, true, true };

    public static PlannedNote Note(int tile, double time, int lastTile, params (int Lane, double Hold)[] lanes)
    {
        var n = new PlannedNote(tile, time) { LastTileIndex = lastTile };
        foreach (var (lane, hold) in lanes)
        {
            n.Lanes[lane] = hold;
        }

        return n;
    }

    public static List<PlannedNote> Notes() => new()
    {
        Note(1, 1.0, 1, (2, 0)),
        Note(2, 1.5, 2, (1, 0)),
        Note(3, 2.0, 4, (2, 0), (3, 0)),
        Note(5, 2.5, 5, (2, 0.5)),
        Note(6, 3.0, 6, (0, 0.25), (3, 0)),
        Note(7, 3.5, 7, (2, 0)),
        Note(8, 4.0, 8, (1, 0)),
    };

    /// <summary>每个音符的键都镜像（左撇子的同一份手序）。</summary>
    public static List<PlannedNote> Mirrored(List<PlannedNote> notes)
    {
        foreach (var n in notes)
        {
            var lanes = n.Lanes.ToArray();
            n.Lanes.Clear();
            foreach (var kv in lanes)
            {
                n.Lanes[3 - kv.Key] = kv.Value;
            }
        }

        return notes;
    }

    public static CustomFingering Fingering(bool leftHanded = false, List<PlannedNote>? notes = null, TileHit[]? hits = null)
    {
        var f = CustomFingering.From(hits ?? Hits, notes ?? Notes(), leftHanded);
        f.Song = "Song";
        f.Artist = "Artist";
        f.Author = "Felix";
        return f;
    }

    public static EditDocument Doc(Dictionary<string, IReadOnlyList<PlannedNote>>? refs = null, CustomFingering? fingering = null) =>
        EditDocument.FromFingering(fingering ?? Fingering(), FromAuto, refs, sessionId: "8-abc");

    public static int[] LanesOf(EditNote n) => n.Lanes.Select(l => l.Lane).ToArray();

    public static (int, double)[] HoldsOf(EditNote n) => n.Lanes.Select(l => (l.Lane, l.Hold)).ToArray();
}
