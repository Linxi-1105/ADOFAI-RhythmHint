using System.Collections.Generic;
using RhythmHint.Core;
using Xunit;

namespace RhythmHint.Core.Tests;

public sealed class ReplayLanesTests
{
    private static PlannedNote Note(int tile, int lastTile, params int[] lanes)
    {
        var note = new PlannedNote(tile, tile * 0.1) { LastTileIndex = lastTile };
        foreach (var lane in lanes)
        {
            note.Lanes[lane] = 0;
        }

        return note;
    }

    private static readonly List<PlannedNote> Notes = new()
    {
        Note(1, 1, 2),          // 单押
        Note(3, 4, 0, 1),       // 伪双押：第 3、4 块
        Note(6, 6, 2, 3),       // 双押砖：一块按两下
        Note(9, 9, 1),
    };

    [Theory]
    [InlineData(1, 0, 2)]
    [InlineData(3, 0, 0)]
    [InlineData(4, 0, 1)]
    [InlineData(6, 0, 2)]
    [InlineData(6, 1, 3)]
    [InlineData(6, 5, 3)]   // 按的次数比轨道多：落在最后一条
    [InlineData(9, 0, 1)]
    public void PressMapsToItsLane(int floor, int order, int lane) => Assert.Equal(lane, ReplayLanes.LaneFor(Notes, floor, order));

    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    [InlineData(5)]
    [InlineData(10)]
    public void FloorsWithoutANoteHaveNoLane(int floor) => Assert.Equal(-1, ReplayLanes.LaneFor(Notes, floor));

    [Fact]
    public void EmptyPlanHasNoLane() => Assert.Equal(-1, ReplayLanes.LaneFor(new List<PlannedNote>(), 3));
}
