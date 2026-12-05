namespace AutoHuntTrain.Core.Train;

internal static class SReportWindow
{
    public static bool IsFresh(DateTime postedAtUtc, DateTime nowUtc, int maximumAgeSeconds)
        => nowUtc >= postedAtUtc && nowUtc - postedAtUtc <= TimeSpan.FromSeconds(Math.Clamp(maximumAgeSeconds, 15, 300));
}
