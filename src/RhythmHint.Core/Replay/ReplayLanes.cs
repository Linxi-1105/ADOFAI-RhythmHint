using System.Collections.Generic;
using System.Linq;

namespace RhythmHint.Core;

/// <summary>
/// 回放里的一下落在下落面板的哪条轨道：轨道是本 Mod 排的手位，不是玩家实际按的键（玩家按几个键都只有 4、6、8 条轨道）。
/// 伪多押几块砖按顺序对应这个音符的几条轨道；双押砖一块砖按几下，按第几下对应第几条轨道。
/// </summary>
public static class ReplayLanes
{
    /// <summary>打第 floor 块砖的音符（按砖号查，没有时 null）。notes 按 TileIndex 从小到大排。</summary>
    public static PlannedNote? NoteAt(IReadOnlyList<PlannedNote> notes, int floor)
    {
        int lo = 0, hi = notes.Count - 1;
        while (lo <= hi)
        {
            var mid = (lo + hi) / 2;
            var note = notes[mid];
            if (floor < note.TileIndex)
            {
                hi = mid - 1;
            }
            else if (floor > note.LastTileIndex)
            {
                lo = mid + 1;
            }
            else
            {
                return note;
            }
        }

        return null;
    }

    /// <summary>这一下的轨道；对应不上时 −1。order 是同一块砖上的第几下（双押砖），从 0 起。</summary>
    public static int LaneFor(IReadOnlyList<PlannedNote> notes, int floor, int order = 0)
    {
        var note = NoteAt(notes, floor);
        if (note == null || note.Lanes.Count == 0)
        {
            return -1;
        }

        var lanes = note.Lanes.Keys.ToList();
        var index = System.Math.Max(0, (floor - note.TileIndex) + order);
        return lanes[System.Math.Min(index, lanes.Count - 1)];
    }
}
