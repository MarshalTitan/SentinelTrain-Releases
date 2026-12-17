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

// A report selects only a zone and, when explicit, a public instance. It cannot supply a flag or a combat target.
internal readonly record struct TrainKill(long Sequence, uint World, uint Zone, int Instance, uint Mark,
    ExpansionKind Expansion, DateTime Received)
{
    internal bool NeedsTravel(uint zone, int instance)
        => Zone != zone || (Instance != 0 && instance != 0 && Instance != instance);
}

internal sealed class TrainKillLog
{
    private const int Capacity = 256;
    private readonly List<TrainKill> kills = new(Capacity);
    private long sequence;

    internal void Record(RideSite site, uint mark, ExpansionKind expansion, HuntMarkRank rank, bool dead, DateTime now)
    {
        if (!dead || rank != HuntMarkRank.A || !site.Valid || mark == 0) return;

        // A relay repeat (including one with a missing instance) cannot move an older death to the front.
        for (var i = kills.Count - 1; i >= 0; i--)
        {
            var old = kills[i];
            if (old.World == site.World && old.Mark == mark && old.Zone == site.Zone
                && (old.Instance == site.Instance || old.Instance == 0 || site.Instance == 0)
                && now - old.Received < TimeSpan.FromMinutes(45)) return;
        }

        if (kills.Count == Capacity) kills.RemoveAt(0);
        kills.Add(new TrainKill(++sequence, site.World, site.Zone, site.Instance, mark, expansion, now));
    }

    // Scan the announced route together so the newest relevant kill wins, independent
    // of which expansion qualified the ride or appeared first in the listing.
    internal bool Latest(in Announcement plan, DateTime now, long after, out TrainKill kill,
        ExpansionKind? singleCenturio = null)
    {
        kill = default;
        if (!plan.IsTrain) return false;
        var expansion = ExpansionGroups.ToExpansionKind(plan.Group) ?? singleCenturio;
        return Latest(plan.World.Id, expansion, plan.EarliestStartAtUtc, plan.StartAtUtc, now, after, out kill,
            plan.HasMultipleGroups ? plan.Groups : ExpansionSet.None);
    }

    // The plugin knows when Sonar reported a death, not which party killed the mark.
    // A null expansion denotes a Centurio announcement with no identifiable starting territory.
    internal bool Latest(uint world, ExpansionKind? expansion, DateTime earliestStart, DateTime start, DateTime now,
        long after, out TrainKill kill, ExpansionSet groups = ExpansionSet.None)
    {
        kill = default;
        if (world == 0 || now < earliestStart || TrainOrder.Expired(start, now)) return false;
        for (var i = kills.Count - 1; i >= 0; i--)
        {
            var candidate = kills[i];
            if (candidate.Sequence <= after) break;
            if (candidate.World != world || candidate.Received < earliestStart || candidate.Received > now
                || now - candidate.Received >= TrainOrder.Lifetime) continue;
            if (groups != ExpansionSet.None)
            {
                if ((groups & ExpansionGroups.For(ExpansionGroups.FromExpansionKind(candidate.Expansion))) == 0) continue;
            }
            else if (expansion.HasValue ? candidate.Expansion != expansion.Value
                : candidate.Expansion is not (ExpansionKind.ARR or ExpansionKind.HW or ExpansionKind.SB)) continue;
            kill = candidate;
            return true;
        }
        return false;
    }
}
