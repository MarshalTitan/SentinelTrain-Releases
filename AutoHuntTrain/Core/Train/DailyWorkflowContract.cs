namespace AutoHuntTrain.Core.Train;

internal static class DailyWorkflowContract
{
    // Keep pre-2.14 installations usable without silently ignoring a missing
    // or unreadable activity signal from a version that publishes it.
    public static bool Idle(Version? version, bool available, bool? busy)
        => available ? busy == false : version is not null && version < new Version(2, 14);
}
