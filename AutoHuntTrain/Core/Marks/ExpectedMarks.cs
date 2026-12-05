namespace AutoHuntTrain.Core.Marks;

// How many marks a full train credits, per expansion.
internal static class ExpectedMarks
{
    public const int Unknown = 0;

    // The A ranks of each expansion's open-world zones, indexed by ExpansionKind: one per zone over A Realm Reborn's 17
    // zones, two per zone over the six zones of every later expansion.
    private static readonly int[] aRanksPerExpansion = [17, 12, 12, 12, 12, 12];
    private static readonly int[] aRanksPerZone = [1, 2, 2, 2, 2, 2];

    public static int For(ExpansionKind expansion)
        => (uint)expansion < (uint)aRanksPerExpansion.Length ? aRanksPerExpansion[(int)expansion] : Unknown;

    public static int For(ExpansionKind? expansion) => expansion is { } known ? For(known) : Unknown;

    // Every instance of a zone has its own A ranks, so a train that runs a zone in two instances credits that zone's
    // A ranks twice; extraZoneInstances counts the instances past the first over every zone.
    public static int For(ExpansionKind expansion, int extraZoneInstances)
    {
        var total = For(expansion);
        return total == Unknown ? Unknown : total + aRanksPerZone[(int)expansion] * Math.Max(0, extraZoneInstances);
    }

    public static int For(ExpansionKind? expansion, int extraZoneInstances)
        => expansion is { } known ? For(known, extraZoneInstances) : Unknown;
}
