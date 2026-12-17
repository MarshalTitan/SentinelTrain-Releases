using System.Text.Json;
using AutoHuntTrain.Core.Marks;
using AutoHuntTrain.Core.Train;

namespace AutoHuntTrain.Core.Feed;

// Only the current window has a useful reset time. Colour, an absent row, prevStartedAt
// and num (also present on uninstanced worlds) cannot prove a death or an instance.
internal readonly record struct FaloopWindow(string Mark, DateTime Reset, int Instance);

internal static class FaloopWindows
{
    internal static string Key(string name) =>
        new(name.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());

    internal static List<FaloopWindow> Read(JsonElement root, string world, DateTime now)
    {
        var windows = root.GetProperty("data").GetProperty("status").GetProperty("windows");
        var rows = new List<FaloopWindow>();
        foreach (var item in windows.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object
                || !item.TryGetProperty("worldId2", out var w) || w.ValueKind != JsonValueKind.String
                || !string.Equals(w.GetString(), world, StringComparison.OrdinalIgnoreCase)
                || !item.TryGetProperty("mobId2", out var mob) || mob.ValueKind != JsonValueKind.String
                || mob.GetString() is not { Length: > 0 and < 100 } name
                || !item.TryGetProperty("startedAt", out var started) || started.ValueKind != JsonValueKind.String
                || !started.GetString()!.EndsWith('Z') || !started.TryGetDateTimeOffset(out var time)
                || time.UtcDateTime > now || now - time.UtcDateTime > TrainKillLog.Freshness) continue;
            var instance = 0;
            if (item.TryGetProperty("zoneInstance", out var zone) && zone.ValueKind != JsonValueKind.Null
                && (zone.ValueKind != JsonValueKind.Number || !zone.TryGetInt32(out instance) || instance is < 0 or > 9))
                continue;
            var key = Key(name);
            if (key.Length != 0) rows.Add(new(key, time.UtcDateTime, instance));
        }
        return rows;
    }

    // Resolve against English game data locally, rejecting ambiguous names and non-A rows.
    // No remote coordinate, zone ID or mark ID is used for navigation.
    internal static bool Import(IReadOnlyList<FaloopWindow> rows, IReadOnlyDictionary<string, HuntMark> marks,
        in Announcement plan, TrainKillLog log)
    {
        var changed = false;
        foreach (var row in rows)
        {
            if (!marks.TryGetValue(row.Mark, out var mark) || mark.Rank != HuntMarkRank.A || mark.NameId == 0
                || !plan.Includes(ExpansionGroups.FromExpansionKind(mark.Expansion)) || row.Reset < plan.EarliestStartAtUtc)
                continue;
            changed |= log.RecordMap(plan.World.Id, mark.TerritoryId, row.Instance, mark.NameId, mark.Expansion,
                row.Reset, MapReport.Faloop);
        }
        return changed;
    }
}
