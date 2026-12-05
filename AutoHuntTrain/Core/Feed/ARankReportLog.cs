namespace AutoHuntTrain.Core.Feed;

internal sealed record ARankReport(uint WorldId, string World, uint TerritoryId, int? Instance, uint MarkId, string Mark, DateTimeOffset Received);

internal sealed class ARankReportLog
{
    internal const int Capacity = 96;
    private static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(45);
    private readonly List<ARankReport> reports = new();

    internal IReadOnlyList<ARankReport> Recent(DateTimeOffset now)
    {
        reports.RemoveAll(report => now - report.Received >= Lifetime);
        return reports;
    }

    internal void Add(ARankReport report)
    {
        Recent(report.Received);
        if (reports.Any(old => old.WorldId == report.WorldId && old.TerritoryId == report.TerritoryId
            && old.Instance == report.Instance && old.MarkId == report.MarkId)) return;
        if (reports.Count == Capacity) reports.RemoveAt(Capacity - 1);
        reports.Insert(0, report);
    }
}
