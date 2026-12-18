using AutoHuntTrain.Core.Marks;
using AutoHuntTrain.Core.Feed;

namespace AutoHuntTrain.Core.Train;

// The feed is sorted by departure. Relay delivery can be late and feed IDs can change at login.
internal readonly record struct TrainOrder(DateTime Posted, DateTime Received, int Id)
{
    internal static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(20);
    internal DateTime Linked => Posted == default || Posted > Received ? Received : Posted;

    internal bool NewerThan(TrainOrder other)
        => Linked != other.Linked ? Linked > other.Linked
            : Received != other.Received ? Received > other.Received : Id > other.Id;

    internal bool CanReplace(TrainOrder current, bool automatic, bool joined, bool linkPending)
        => automatic && !joined && !linkPending && NewerThan(current);

    // A saved transfer belongs to one character and one live listing. A later login must
    // never convert a rejected train into a standalone trip.
    internal static bool CanResume(DateTime saved, DateTime start, DateTime now, ulong owner, ulong current)
        => owner != 0 && owner == current && saved <= now && now - saved <= TimeSpan.FromMinutes(90)
        && start != default && !Expired(start, now);

    internal static bool Expired(DateTime start, DateTime now)
        => now - start >= Lifetime;
}

// Keep the newest choice across scans. Expiration, a refused start or a delayed relay must not
// send the rider back to a previously superseded train. Explicit Ride buttons bypass this filter.
internal sealed class TrainQueue
{
    private TrainOrder newest;
    internal bool Consider(TrainOrder candidate)
    {
        if (newest.NewerThan(candidate)) return false;
        newest = candidate;
        return true;
    }
}

internal enum MapReport { Sonar, Faloop, Local }

// A report selects only a zone and, when explicit, a public instance. It cannot supply a flag or a combat target.
internal readonly record struct TrainKill(long Sequence, uint World, uint Zone, int Instance, uint Mark,
    ExpansionKind Expansion, DateTime Received, MapReport Source = MapReport.Sonar)
{
    internal bool SupportsDeparture(uint world, uint zone, int instance, DateTime posted)
        => World == world && Zone == zone && Instance == instance && posted >= Received
            && posted - Received <= TimeSpan.FromSeconds(45);

    internal bool NeedsTravel(uint zone, int instance)
        => Zone != zone || (Instance != 0 && instance != 0 && Instance != instance);
}

internal sealed class TrainKillLog
{
    internal static readonly TimeSpan Freshness = TimeSpan.FromMinutes(4);
    private const int Capacity = 256;
    private readonly List<TrainKill> kills = new(Capacity);
    private long sequence;

    internal void Record(RideSite site, uint mark, ExpansionKind expansion, HuntMarkRank rank, bool dead, DateTime now)
    {
        if (!dead || rank != HuntMarkRank.A || !site.Valid) return;
        RecordMap(site.World, site.Zone, site.Instance, mark, expansion, now, MapReport.Sonar);
    }

    internal bool RecordMap(uint world, uint zone, int instance, uint mark, ExpansionKind expansion, DateTime at, MapReport source)
    {
        if (world == 0 || zone == 0 || instance is < 0 or > 9 || mark == 0 || at == default) return false;

        // A relay repeat (including one with a missing instance) cannot move an older death to the front.
        for (var i = kills.Count - 1; i >= 0; i--)
        {
            var old = kills[i];
            if (old.World == world && old.Mark == mark && old.Zone == zone && old.Source == source
                && (old.Instance == instance || old.Instance == 0 || instance == 0)
                && at - old.Received < TimeSpan.FromMinutes(45)) return false;
        }

        if (kills.Count == Capacity) kills.RemoveAt(0);
        kills.Add(new TrainKill(++sequence, world, zone, instance, mark, expansion, at, source));
        return true;
    }

    // Faloop reports a reset time, not a live position. A bare pin can be ruled out
    // only if every known A in this exact world, zone and instance has a fresh reset.
    internal bool RecentlyReset(RideSite site, uint named, DateTime now, ReadOnlySpan<HuntMark> marks)
    {
        if (!site.Valid || kills.Count == 0) return false;
        var matched = false;
        foreach (var mark in marks)
        {
            if (mark.Rank != HuntMarkRank.A || mark.TerritoryId != site.Zone || mark.NameId == 0
                || (named != 0 && mark.NameId != named)) continue;
            var reset = false;
            foreach (var kill in kills)
            {
                if (kill.Source != MapReport.Faloop || kill.Mark != mark.NameId
                    || kill.World != site.World || kill.Zone != site.Zone || kill.Instance != site.Instance
                    || kill.Received > now || now - kill.Received > Freshness) continue;
                reset = true;
                break;
            }
            if (!reset) return false;
            matched = true;
        }
        return matched;
    }

    // Scan the announced route together so the newest relevant kill wins, independent
    // of which expansion qualified the ride or appeared first in the listing.
    internal bool Latest(in Announcement plan, DateTime now, long after, out TrainKill kill,
        ExpansionKind? singleCenturio = null, bool sonar = true, bool faloop = true)
    {
        kill = default;
        if (!plan.IsTrain) return false;
        var expansion = ExpansionGroups.ToExpansionKind(plan.Group) ?? singleCenturio;
        return Latest(plan.World.Id, expansion, plan.EarliestStartAtUtc, plan.StartAtUtc, now, after, out kill,
            plan.HasMultipleGroups ? plan.Groups : ExpansionSet.None, sonar, faloop);
    }

    // A guest snapshot can arrive after a newer live report. Compare event times across
    // the entire route before testing the cursor, so a delayed snapshot cannot rewind it.
    // A null expansion denotes a Centurio announcement with no identifiable starting territory.
    internal bool Latest(uint world, ExpansionKind? expansion, DateTime earliestStart, DateTime start, DateTime now,
        long after, out TrainKill kill, ExpansionSet groups = ExpansionSet.None, bool sonar = true, bool faloop = true)
    {
        kill = default;
        if (world == 0 || now < earliestStart || TrainOrder.Expired(start, now)) return false;
        for (var i = kills.Count - 1; i >= 0; i--)
        {
            var candidate = kills[i];
            if (candidate.Source == MapReport.Sonar && !sonar || candidate.Source == MapReport.Faloop && !faloop) continue;
            if (kill.Sequence != 0 && candidate.Received <= kill.Received) continue;
            if (candidate.World != world || candidate.Received < earliestStart || candidate.Received > now
                || now - candidate.Received > Freshness) continue;
            if (groups != ExpansionSet.None)
            {
                if ((groups & ExpansionGroups.For(ExpansionGroups.FromExpansionKind(candidate.Expansion))) == 0) continue;
            }
            else if (expansion.HasValue ? candidate.Expansion != expansion.Value
                : candidate.Expansion is not (ExpansionKind.ARR or ExpansionKind.HW or ExpansionKind.SB)) continue;
            kill = candidate;
        }
        if (kill.Sequence > after) return true;
        kill = default;
        return false;
    }
}
