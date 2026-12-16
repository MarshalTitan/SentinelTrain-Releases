namespace AutoHuntTrain.Core.Travel;

// Where a journey ends: a world, and on it an optional aetheryte (0 for none) and instance (0 for any). It is written
// to the configuration before a data center transfer, because Lifestream logs the character out to make one.
public readonly record struct JourneyPlan(string World, uint AetheryteId, uint TerritoryId, int Instance, bool ReturnTrip, DateTime StartedAtUtc)
{
    public ulong CharacterId { get; init; }
    public bool ForRide { get; init; }

    internal bool CanResume(ulong character, DateTime now, bool withRide)
        => character != 0 && CharacterId == character && ForRide == withRide
        && (!withRide || !ReturnTrip) && !string.IsNullOrWhiteSpace(World)
        && StartedAtUtc <= now && now - StartedAtUtc <= TimeSpan.FromMinutes(90);

    public static JourneyPlan ToWorld(string world, uint aetheryteId, uint territoryId, int instance)
        => new(world, aetheryteId, territoryId, instance, ReturnTrip: false, DateTime.UtcNow);

    public static JourneyPlan Home(string world)
        => new(world, 0, 0, 0, ReturnTrip: true, DateTime.UtcNow);
}

public enum JourneyOutcome : byte
{
    Arrived,
    Cancelled,
    Refused,
    WorldUnreached,
    AetheryteUnreached,
    InstanceUnreached,
    // The train the journey was for is over before the data center transfer got there.
    Overdue,
}
