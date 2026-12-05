using AutoHuntTrain.Core.Marks.Data;

namespace AutoHuntTrain.Core.Marks;

internal static class SpawnDistance
{
    internal static float? Nearest(uint territory, int rankBit, float x, float z, out int nearest)
    {
        nearest = -1;
        var zone = territory <= ushort.MaxValue ? HuntSpawnTable.TerritoryIds.BinarySearch((ushort)territory) : -1;
        if (zone < 0) return null;
        var start = HuntSpawnTable.PointStarts[zone];
        var end = start + HuntSpawnTable.PointCounts[zone];
        var best = float.PositiveInfinity;
        for (var i = start; i < end; i++)
        {
            if ((HuntSpawnTable.RankBits[i] & rankBit) == 0) continue;
            var dx = HuntSpawnTable.Coordinates[2 * i] - x;
            var dz = HuntSpawnTable.Coordinates[2 * i + 1] - z;
            var squared = dx * dx + dz * dz;
            if (squared >= best) continue;
            best = squared;
            nearest = i;
        }
        return nearest < 0 ? null : MathF.Sqrt(best);
    }
}
