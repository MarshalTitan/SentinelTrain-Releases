namespace AutoHuntTrain.Core;

internal static class AhtConstants
{
    public const string PrimaryCommand = "/strain";
    public const string AliasCommand = "/sentineltrain";

    public const string LogPrefix = "[Sentinel Train]";

    public const int SaveThrottleMs = 500;

    // Some plugin commands misbehave when several arrive in the same frame, so post-run commands are spaced out.
    public const int PostRunCommandSpacingMs = 500;

    internal static class ThrottleKeys
    {
        public const string Save = "SentinelTrain.Save";
    }
}
