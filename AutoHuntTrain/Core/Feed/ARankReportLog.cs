namespace AutoHuntTrain.Core.Feed;

// Never infer a kill from a disappearing target, an old corpse or a change of territory.
internal sealed class LocalMarkWatch
{
    private readonly Dictionary<ulong, (uint World, uint Zone, uint Name, long LastSeen)> live = new();

    internal void Clear() => live.Clear();

    internal bool Observe(uint world, uint zone, uint name, ulong actor, bool alive, bool dead, long now)
    {
        if (world == 0 || zone == 0 || name == 0 || actor is 0 or 0xE0000000) return false;
        if (alive && !dead)
        {
            if (live.Count >= 16 && !live.ContainsKey(actor)) live.Remove(live.MinBy(x => x.Value.LastSeen).Key);
            live[actor] = (world, zone, name, now);
            return false;
        }
        return dead && live.Remove(actor, out var seen) && seen.World == world && seen.Zone == zone
            && seen.Name == name && now - seen.LastSeen is >= 0 and <= 2_000;
    }
}


internal sealed record ARankReport(uint WorldId, string World, uint TerritoryId, int? Instance, uint MarkId, string Mark, DateTimeOffset Received, ulong LocalActor = 0, bool Sonar = true)
{
    internal string Source => LocalActor == 0 ? "Sonar" : Sonar ? "Local + Sonar" : "Local";
}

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

    internal bool SawDeath(uint world, uint zone, int instance, uint name, ulong actor, DateTimeOffset since)
        => actor != 0 && reports.Any(r => r.LocalActor == actor && r.WorldId == world && r.TerritoryId == zone
            && (r.Instance ?? 0) == instance && r.MarkId == name && r.Received >= since);

    internal void Add(ARankReport report)
    {
        Recent(report.Received);
        for (var i = 0; i < reports.Count; ++i)
        {
            var old = reports[i];
            if (old.WorldId != report.WorldId || old.TerritoryId != report.TerritoryId
                || old.Instance != report.Instance || old.MarkId != report.MarkId) continue;
            // Preserve the first receipt. A second source adds provenance, not another kill.
            if (old.Sonar != report.Sonar || old.LocalActor != report.LocalActor)
                reports[i] = old with { Sonar = old.Sonar || report.Sonar,
                    LocalActor = old.LocalActor == 0 ? report.LocalActor : old.LocalActor };
            return;
        }
        if (reports.Count == Capacity) reports.RemoveAt(Capacity - 1);
        reports.Insert(0, report);
    }
}
