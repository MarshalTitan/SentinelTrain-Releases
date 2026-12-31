namespace AutoHuntTrain.Core.Tasks;

[Flags]
internal enum MovementOptions { None = 0, Mount = 1, Fly = 2, TakeOffFirst = 4 }

internal static class TrainFlight
{
    // Only travel to a conductor flag bypasses the normal short-trip cost comparison.
    internal static bool PreferFlight(bool available, bool toFlag, bool stalled, float distance)
        => available && (toFlag || stalled || distance > 80f);

    internal static bool MayMount(bool enabled, bool zoning, bool combat, bool transition,
        bool ready, long now, long retryAt)
        => enabled && !zoning && !combat && !transition && ready && now >= retryAt;

    internal static bool LandShort(bool enabled, bool canFly, float distance, float landingDistance)
        => enabled && (!canFly || distance > landingDistance);

    // Support both single and double jump clients. Never jump a third time or
    // continue issuing inputs while airborne, in combat or outside the departure zone.
    internal static bool RequestJump(int attempts, long elapsedSinceLast, bool canFly, bool jumping)
        => canFly && (attempts == 0 || (attempts == 1 && elapsedSinceLast >= 200 && jumping));
}

[Flags]
internal enum UiSkipOptions { None = 0, Talk = 1 }

internal readonly record struct MovementConfig(MovementOptions Movement, float? Tolerance)
{
    public static MovementConfig Default => new(MovementOptions.None, null);
    public static MovementConfig Everything => new(MovementOptions.Fly | MovementOptions.Mount, null);
    public MovementConfig WithOptions(MovementOptions movement) => this with { Movement = movement };
    public MovementConfig WithTolerance(float tolerance) => this with { Tolerance = tolerance };
}
