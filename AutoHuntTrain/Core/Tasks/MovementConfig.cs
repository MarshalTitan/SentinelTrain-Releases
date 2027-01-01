namespace AutoHuntTrain.Core.Tasks;

[Flags]
internal enum MovementOptions { None = 0, Mount = 1, Fly = 2, TakeOffFirst = 4, Detour = 8, ObstacleFlight = 16 }

internal static class TrainFlight
{
    // Only travel to a conductor flag bypasses the normal short-trip cost comparison.
    internal static bool PreferFlight(bool available, bool toFlag, bool stalled, float distance)
        => available && (toFlag || stalled || distance > 80f);

    // Direct flight before probing and flight after a ground probe are separate
    // decisions. A successful probe must not undo the user's ground preference.
    internal static bool AfterGroundProbe(bool available, bool optimize, bool preferFlight, float? length)
        => available && (!optimize || preferFlight)
            && (length == null || PreferFlight(available, false, false, length.Value));

    internal static bool ResumeMount(bool temporarilyBlocked, bool permitted, bool ready, float distance, float minimum)
        => temporarilyBlocked && permitted && ready && float.IsFinite(distance) && distance > minimum;

    internal static bool MayMount(bool enabled, bool zoning, bool combat, bool transition,
        bool ready, long now, long retryAt)
        => enabled && !zoning && !combat && !transition && ready && now >= retryAt;

    internal static bool LandShort(bool enabled, bool canFly, float distance, float landingDistance)
        => enabled && (!canFly || distance > landingDistance);

    // Support both single and double jump clients. Never jump a third time or
    // continue issuing inputs while airborne, in combat or outside the departure zone.
    internal static bool RequestJump(int attempts, long elapsedSinceLast, bool canFly, bool jumping, bool changingMount = false)
        => !changingMount && canFly && (attempts == 0 || (attempts == 1 && elapsedSinceLast >= 200 && jumping));
}

[Flags]
internal enum UiSkipOptions { None = 0, Talk = 1 }

internal readonly record struct MovementConfig(MovementOptions Movement, float? Tolerance)
{
    public static MovementConfig Default => new(MovementOptions.None, null);
    public static MovementConfig Everything => new(MovementOptions.Fly | MovementOptions.Mount, null);
    // Explicitly opt ordinary travel into replanning. Landing, combat, spread
    // and unstick operations must keep their exact movement policy.
    public MovementConfig RecoverGround(bool allowFlight)
        => Movement.HasFlag(MovementOptions.Fly) ? this : this with
        {
            Movement = (Movement & ~MovementOptions.ObstacleFlight) | MovementOptions.Detour
                | (allowFlight ? MovementOptions.ObstacleFlight : MovementOptions.None)
        };
    public MovementConfig WithOptions(MovementOptions movement) => this with { Movement = movement };
    public MovementConfig WithTolerance(float tolerance) => this with { Tolerance = tolerance };
}
