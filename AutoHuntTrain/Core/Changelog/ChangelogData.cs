using AutoHuntTrain.Core.Localization;

namespace AutoHuntTrain.Core.Changelog;

internal static class ChangelogData
{
    public static readonly ChangelogEntry[] Entries =
    [
        new("0.1.0.10", "2026-12-16", [L.Changelog.LoginRecovery]),
        new("0.1.0.9", "2026-12-16", [L.Changelog.RideChecks]),
        new("0.1.0.8", "2026-12-16", [L.Changelog.NewestTrain]),
        new("0.1.0.7", "2026-12-16", [L.Changelog.RideGuard]),
        new("0.1.0.3", "2026-12-06", [L.Changelog.RideCatchUp]),
        new("0.1.0.2", "2026-12-06", [L.Changelog.RiderStandby]),
        new("1.8.0.0", "2026-11-22", [L.Recruitment.Release, L.Recruitment.WorkflowRelease]),
        new("1.7.0.0", "2026-11-15", L.Community.Release),
        new("1.6.0.0", "2026-11-07", L.Changelog.Release1600),
        new("1.5.0.0", "2026-11-04", L.Changelog.Release1500),
        new("1.4.2.0", "2026-11-03", L.Changelog.Release1420),
        new("1.4.1.0", "2026-10-22", L.Changelog.Release1410),
        new("1.4.0.0", "2026-10-21", L.Changelog.Release1400),
        new("1.3.1.0", "2026-10-21", L.Changelog.Release1310),
        new("1.3.0.0", "2026-10-18", L.Changelog.Release1300),
        new("1.2.0.0", "2026-10-17", L.Changelog.Release1200),
        new("1.1.0.0", "2026-10-13", L.Changelog.Release1100),
        new("1.0.1.0", "2026-09-29", L.Changelog.Release1010),
        new("1.0.0.0", "2026-09-28", L.Changelog.Release1000),
    ];

    public static string LatestVersion => Entries[0].Version;

    // Newest first, so every entry above the one the player last saw is new to them. A version that is no longer
    // listed counts as older than all of them.
    public static int UnseenCount(string lastSeenVersion)
    {
        for (var index = 0; index < Entries.Length; index++)
        {
            if (string.Equals(Entries[index].Version, lastSeenVersion, StringComparison.Ordinal))
            {
                return index;
            }
        }

        return Entries.Length;
    }
}
