using System.Collections.ObjectModel;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace AutoHuntTrain.Core.Conducting;

internal enum ConductorRefusal
{
    None, Active, InvalidJson, UnsupportedSchema, UnknownWorld, InvalidStop, DuplicateStop,
    EmptyPlan, TooManyStops, ReviewRequired, IdentityChanged, WrongWorld, WrongLocation,
    Busy, Expired, NothingObserved, Completed, InvalidChannel, Throttled, DispatchFailed,
}

internal sealed record ConductorStop(uint NameId, uint TerritoryId, int Instance, float MapX, float MapY,
    float WorldX, float WorldZ, string Name, string Zone);

internal sealed class ConductorScout
{
    [JsonRequired] public uint NameId { get; init; }
    [JsonRequired] public uint TerritoryId { get; init; }
    [JsonRequired] public int Instance { get; init; }
    [JsonRequired] public float MapX { get; init; }
    [JsonRequired] public float MapY { get; init; }
}

internal sealed class ConductorImport
{
    [JsonRequired] public int Schema { get; init; }
    [JsonRequired] public uint WorldId { get; init; }
    [JsonRequired] public ConductorScout[]? Stops { get; init; }
}

// Immutable review result. Group order stays as supplied; only points inside the same zone/instance are reordered.
internal sealed class ConductorPlan
{
    public const int MaximumStops = 144;
    public const int MaximumJsonBytes = 65536;
    public Guid Id { get; } = Guid.NewGuid();
    public uint WorldId { get; }
    public ReadOnlyCollection<ConductorStop> Stops { get; }
    public double EstimatedGroundDistance { get; }
    public const string RouteDescription = "Estimated straight-line route within each zone/instance; terrain and flight paths are not modelled.";

    private ConductorPlan(uint world, ConductorStop[] stops)
    {
        WorldId = world;
        Stops = Array.AsReadOnly(stops);
        for (var i = 1; i < stops.Length; i++)
            if (SameGroup(stops[i - 1], stops[i])) EstimatedGroundDistance += Distance(stops[i - 1], stops[i]);
    }

    public static bool TryReview(string? json, Func<uint, bool> validWorld,
        Func<ConductorScout, ConductorStop?> resolve, out ConductorPlan? plan, out ConductorRefusal refusal)
    {
        plan = null;
        refusal = ConductorRefusal.InvalidJson;
        if (string.IsNullOrWhiteSpace(json) || json.Length > MaximumJsonBytes || Encoding.UTF8.GetByteCount(json) > MaximumJsonBytes) return false;
        ConductorImport? input;
        try
        {
            input = JsonSerializer.Deserialize<ConductorImport>(json, new JsonSerializerOptions
            {
                PropertyNameCaseInsensitive = true, MaxDepth = 8, UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
            });
        }
        catch (JsonException) { return false; }
        if (input is null) return false;
        if (input.Schema != 1) { refusal = ConductorRefusal.UnsupportedSchema; return false; }
        if (input.WorldId == 0 || !validWorld(input.WorldId)) { refusal = ConductorRefusal.UnknownWorld; return false; }
        if (input.Stops is not { Length: > 0 }) { refusal = ConductorRefusal.EmptyPlan; return false; }
        if (input.Stops.Length > MaximumStops) { refusal = ConductorRefusal.TooManyStops; return false; }
        var keys = new HashSet<(uint, uint, int)>();
        var stops = new List<ConductorStop>();
        foreach (var scout in input.Stops)
        {
            refusal = ConductorRefusal.InvalidStop;
            if (scout is null || scout.NameId == 0 || scout.TerritoryId == 0 || scout.Instance is < 0 or > 9
                || !float.IsFinite(scout.MapX) || !float.IsFinite(scout.MapY)
                || scout.MapX is < 1 or > 100 || scout.MapY is < 1 or > 100) return false;
            var stop = resolve(scout);
            if (stop is null || stop.NameId != scout.NameId || stop.TerritoryId != scout.TerritoryId || stop.Instance != scout.Instance
                || stop.MapX != scout.MapX || stop.MapY != scout.MapY || !float.IsFinite(stop.WorldX) || !float.IsFinite(stop.WorldZ)
                || string.IsNullOrWhiteSpace(stop.Name) || string.IsNullOrWhiteSpace(stop.Zone)) return false;
            if (!keys.Add((stop.NameId, stop.TerritoryId, stop.Instance))) { refusal = ConductorRefusal.DuplicateStop; return false; }
            stops.Add(stop);
        }
        // Preserve first-occurrence group order, and preserve each group's first point as its reviewed starting point.
        var result = new List<ConductorStop>();
        foreach (var group in stops.GroupBy(s => (s.TerritoryId, s.Instance))) result.AddRange(Order(group.ToArray()));
        plan = new(input.WorldId, result.ToArray());
        refusal = ConductorRefusal.None;
        return true;
    }

    private static ConductorStop[] Order(ConductorStop[] input)
    {
        if (input.Length < 3) return input;
        var remaining = input.Skip(1).ToList();
        var route = new List<ConductorStop> { input[0] };
        while (remaining.Count > 0)
        {
            var best = 0;
            for (var i = 1; i < remaining.Count; i++)
                if (Distance(route[^1], remaining[i]) < Distance(route[^1], remaining[best])) best = i;
            route.Add(remaining[best]); remaining.RemoveAt(best);
        }
        for (var pass = 0; pass < 8; pass++)
        {
            var changed = false;
            for (var left = 1; left < route.Count - 1; left++)
                for (var right = left + 1; right < route.Count; right++)
                {
                    var before = Distance(route[left - 1], route[left]) + (right + 1 < route.Count ? Distance(route[right], route[right + 1]) : 0);
                    var after = Distance(route[left - 1], route[right]) + (right + 1 < route.Count ? Distance(route[left], route[right + 1]) : 0);
                    if (after + 0.001 >= before) continue;
                    route.Reverse(left, right - left + 1); changed = true;
                }
            if (!changed) break;
        }
        return route.ToArray();
    }

    private static bool SameGroup(ConductorStop a, ConductorStop b) => a.TerritoryId == b.TerritoryId && a.Instance == b.Instance;
    private static double Distance(ConductorStop a, ConductorStop b)
        => Math.Sqrt(Math.Pow((double)a.WorldX - b.WorldX, 2) + Math.Pow((double)a.WorldZ - b.WorldZ, 2));
}
