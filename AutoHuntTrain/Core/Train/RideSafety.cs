using AutoHuntTrain.Core.Marks;
using System.Text.RegularExpressions;

namespace AutoHuntTrain.Core.Train;

internal enum RideStop { Reject, AwaitEvidence, CrystalOnly, Approach, FollowA }

[Flags]
internal enum RankSignal { None = 0, A = 1, S = 2, Dead = 4 }

internal readonly record struct RideSite(uint World, uint Zone, uint Map, int Instance, float X, float Z)
{
    internal bool Valid => World != 0 && Zone != 0 && Map != 0 && Instance is >= 0 and <= 9
        && float.IsFinite(X) && float.IsFinite(Z);

    internal float? Distance(HuntMarkRank rank, out int spawn)
        => SpawnDistance.Nearest(Zone, 1 << (int)rank, X, Z, out spawn);
}

internal static class RideSafety
{
    internal const float Radius = 8f;
    // Conductor pins can be offset from the spawn, just like a roaming mark. Never
    // enlarge the default trust radius for arbitrary links or duplicate detection.
    internal const float StopRadius = 40f;
    internal const int ReviewSeconds = 3;
    internal const int EvidenceSeconds = 45;
    internal const float VerifyDistance = 70f;
    internal const int VerifyMs = 4_000;

    // Approach authorizes travel only to the identification radius. It never authorizes
    // a landing, a target, a pull, or kill credit.
    internal static bool CanTravel(RideStop decision) => decision is RideStop.Approach or RideStop.FollowA;

    internal static bool ReadyToPublish(TimeSpan age, bool activeConductor, bool alive)
        => age >= TimeSpan.Zero && ((activeConductor && alive) || age.TotalSeconds >= ReviewSeconds);

    // Preserve an explicitly longer late-join window. A short or disabled replay window
    // must not drop a freshly posted live flag during review or a fight.
    internal static bool CanDepart(DateTime posted, DateTime now, int lateJoinSeconds)
        => now >= posted && (now - posted).TotalSeconds <= Math.Clamp(lateJoinSeconds, 120, 600);

    internal static bool SameSpeaker(string name, uint home, string sender, uint senderHome)
        => home != 0 && home == senderHome && !string.IsNullOrWhiteSpace(name)
            && string.Equals(name, sender, StringComparison.OrdinalIgnoreCase);

    internal static RideStop Classify(RideSite site, RankSignal call, RankSignal reports, bool strict,
        bool conductor = false, bool nextMark = false)
    {
        if (!site.Valid || ((call | reports) & RankSignal.Dead) != 0) return RideStop.Reject;
        var tolerance = conductor || nextMark ? StopRadius : Radius;
        var a = site.Distance(HuntMarkRank.A, out _) <= tolerance;
        var s = site.Distance(HuntMarkRank.S, out _) <= tolerance;
        if (!a && !s) return RideStop.Reject;
        var signal = call | reports;
        // An S warning always vetoes movement, even if the post also claims an A.
        if ((signal & RankSignal.S) != 0) return s ? RideStop.CrystalOnly : RideStop.Reject;
        if ((signal & RankSignal.A) != 0) return a ? RideStop.FollowA : RideStop.Reject;
        if (!a) return RideStop.CrystalOnly;
        if (!s || !strict || (conductor && nextMark)) return RideStop.FollowA;
        // A bare pin is enough to leave with a verified conductor. Check the shared
        // spawn in local sight range instead of waiting at the crystal for a report.
        return conductor ? RideStop.Approach : RideStop.AwaitEvidence;
    }

    internal static bool InstanceMatches(int requested, int actual)
        => requested == 0 || (requested is >= 1 and <= 9 && requested == actual);

    // A correction reuses the reviewed post and its original timestamp. Settling it here
    // would cause the rider's stale-link guard to reject the corrected leg.
    internal static bool IsInstanceCorrection(LinkReview? current, int instance, LinkReview? queued, int next)
        => current is { Withdrawn: false } && ReferenceEquals(current, queued)
        && next is >= 1 and <= 9 && next != instance;

    internal static bool MayEngage(HuntMarkRank rank, uint hp, uint maxHp)
        => rank == HuntMarkRank.A && maxHp > 0 && hp > 0 && hp * 100UL <= maxHp * 95UL;
}

// Sample the rank at the boundary once. A corroborated pin stays on the current
// flight path. The ride's ordinary S, death and withdrawal checks continue independently.
internal sealed class SharedApproach(Func<RideStop> inspect)
{
    internal bool Confirmed { get; private set; }

    internal bool ShouldHold(bool inRange)
    {
        if (Confirmed || !inRange) return false;
        Confirmed = inspect() == RideStop.FollowA;
        return !Confirmed;
    }
}

// Chat provides the receipt time only. A report can corroborate or veto a conductor's stop,
// never establish a conductor, schedule a trip, supply an attack target or award credit.
internal sealed class RideReports
{
    private readonly List<(RideSite Site, RankSignal Signal, DateTime Received, uint NameId, HuntMarkRank Rank)> entries = [];
    private static readonly TimeSpan Lifetime = TimeSpan.FromSeconds(90);

    internal bool ConfirmedDeath(RideSite stop, uint nameId, DateTime since, DateTime now)
    {
        if (!stop.Valid || nameId == 0) return false;
        foreach (var report in entries)
        {
            if (report.Signal != RankSignal.Dead || report.Rank != HuntMarkRank.A || report.NameId != nameId
                || report.Received < since || report.Received > now || now - report.Received > Lifetime) continue;
            var site = report.Site;
            if (site.World == stop.World && site.Zone == stop.Zone && site.Map == stop.Map && site.Instance == stop.Instance)
                return true;
        }
        return false;
    }

    internal void Add(RideSite site, HuntMarkRank rank, bool dead, DateTime now, uint nameId = 0)
    {
        if (!site.Valid || rank is not (HuntMarkRank.A or HuntMarkRank.S)) return;
        if (entries.Count >= 256) entries.RemoveAt(0);
        entries.Add((site, dead ? RankSignal.Dead : rank == HuntMarkRank.A ? RankSignal.A : RankSignal.S, now, nameId, rank));
    }

    internal RankSignal Near(RideSite flag, DateTime now, bool trainStop = false)
    {
        var result = RankSignal.None;
        foreach (var (site, signal, received, _, _) in entries)
        {
            if (site.World != flag.World || site.Zone != flag.Zone || site.Map != flag.Map
                || site.Instance != flag.Instance || received > now || now - received > Lifetime) continue;
            var dx = site.X - flag.X;
            var dz = site.Z - flag.Z;
            var distance = dx * dx + dz * dz;
            if (distance <= RideSafety.Radius * RideSafety.Radius
                || (trainStop && distance <= RideSafety.StopRadius * RideSafety.StopRadius
                    && SameSpawn(flag, site, signal))) result |= signal;
        }
        return result;
    }

    private static bool SameSpawn(RideSite flag, RideSite report, RankSignal signal)
    {
        var rank = signal == RankSignal.S ? HuntMarkRank.S : HuntMarkRank.A;
        return flag.Distance(rank, out var first) is <= RideSafety.StopRadius
            && report.Distance(rank, out var second) is <= RideSafety.StopRadius && first == second;
    }
}

internal readonly record struct RideSpeaker(string Name, uint Home, uint World);

// The same review follows a flag through the recent ring, instance changes, pending and held legs.
internal sealed class LinkReview
{
    internal bool Withdrawn;
    internal bool FinalMark;
    internal bool ResetReported { get; set; }
    internal TransferWarnings Warnings { get; } = new();
    internal string? TransferBlock { get; set; }
    internal bool ChatterOrStaging;
    internal RankSignal Signal;
    internal bool CrystalOnly { get; private set; }
    internal uint NamedA;

    private int deadInstances;

    internal bool KnownDead(int instance)
        => instance is < 0 or > 9 || (instance == 0 ? deadInstances != 0
            : (deadInstances & (1 | (1 << instance))) != 0);

    internal RideStop Decide(RideSite site, RankSignal reports, bool strict, bool conductor = false, bool nextMark = false)
    {
        if (Withdrawn) return RideStop.Reject;
        if (!site.Valid) return RideStop.Reject;
        if ((reports & RankSignal.Dead) != 0) deadInstances |= 1 << site.Instance;
        if (KnownDead(site.Instance)) return RideStop.Reject;
        var result = RideSafety.Classify(site, Signal, reports, strict, conductor, nextMark || (conductor && FinalMark));
        if (ChatterOrStaging && result != RideStop.CrystalOnly) return RideStop.Reject;
        if (result == RideStop.CrystalOnly) CrystalOnly = true;
        // Keep an S detour pinned through report expiry and changes of instance.
        return CrystalOnly && result != RideStop.Reject ? RideStop.CrystalOnly : result;
    }
}

internal sealed class RideCalls
{
    private static readonly Regex Next = Pattern(
        @"\b(?:(?:ignore|skip|disregard|avoid|(?:do not|don['’]?t)\s+(?:follow|take|click|use|go to))\s+(?:(?:the|my|our|this)\s+)?next"
        + @"|(?:hold|cancel)\s+(?:the\s+)?next\s+(?:tp|teleport|link|flag|pin)"
        + @"|next(?:\s+(?:one|link|flag|pin|map|stop|tp|teleport|coords?))?\s+(?:(?:is|will be)\s+)?(?:an?\s+)?(?:detour|side trip|off[ -]?route|not (?:a |our |the )?train stop)"
        + @"|detour\s+(?:next|incoming|coming up))\b");
    private static readonly Regex Withdraw = Pattern(@"\b(?:ignore|disregard|bait(?:ing|ed)?|trick(?:ing|ed)?|troll(?:ing)?|fake|decoy|mislink(?:ed)?|misflag(?:ged)?|wrong (?:one|spot|map|link|flag|coords?|coordinates)|scratch that|(?:do not|don['’]?t) (?:follow|go|tp|teleport|travel)|skip(?:ping)?\s+(?:this|that|the|next))\b");
    private static readonly Regex NonDestination = Pattern(@"\b(?:not (?:the |our )?(?:last|next|final) mark|(?:that|it) was (?:the |our )?(?:last|final) mark|(?:last|final) zone|(?:already |was |is |mark |it['’]s )(?:dead|down|killed|defeated)|dead|killed|defeated|no mark here|test (?:link|flag)|cancel(?:led|ed)?)\b");
    private static readonly Regex SCall = Pattern(@"\b(?:s[ -]?ranks?|rank[ -]?ss?|s (?:detour|up|spawn)|detour|ss[ -]?rank)\b|(?:^|\s)ss?(?:$|\s|:)");
    private static readonly Regex ACall = Pattern(@"\b(?:a[ -]?ranks?|rank[ -]?a)\b|^a$");
    private static Regex Pattern(string pattern) => new(pattern, RegexOptions.CultureInvariant | RegexOptions.IgnoreCase | RegexOptions.NonBacktracking);
    private static readonly TimeSpan NextWindow = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan FollowUp = TimeSpan.FromSeconds(12);
    private readonly Dictionary<RideSpeaker, Context> speakers = [];
    internal void Clear() => speakers.Clear();

    private sealed class Context
    {
        public DateTime Seen;
        public DateTime IgnoreUntil;
        public DateTime HintUntil;
        public RideSite? LastSite;
        public DateTime LastLink;
        public LinkReview? LastReview;
        public RankSignal Hint;
        public uint NamedA;
        public readonly List<(LinkReview Review, DateTime At)> Recent = [];
    }

    private Context For(RideSpeaker speaker, DateTime now)
    {
        if (!speakers.TryGetValue(speaker, out var state))
        {
            if (speakers.Count >= 64) speakers.Remove(speakers.MinBy(x => x.Value.Seen).Key);
            speakers[speaker] = state = new Context();
        }
        state.Seen = now;
        state.Recent.RemoveAll(x => now - x.At > FollowUp);
        return state;
    }

    internal static RankSignal Rank(string text)
        => SCall.IsMatch(text.Trim()) ? RankSignal.S : ACall.IsMatch(text.Trim()) ? RankSignal.A : RankSignal.None;

    // A direction in a separate message can precede the link or retract the last Shout/Yell copies.
    // Speaker context never leaks into a different player's directions.
    internal bool Speak(RideSpeaker speaker, DateTime now, string text, RankSignal named = RankSignal.None,
        uint nameId = 0, bool allowFinalMark = true)
    {
        var next = Next.IsMatch(text);
        var withdraw = next || Withdraw.IsMatch(text) || RideTeleport.Warning(text);
        next |= withdraw && RideTeleport.WarnsNext(text);
        var hint = Rank(text) | named;
        // An A-rank question or party request cannot confirm a shared spawn. Keep negative warnings.
        if (ConductorEvidence.IsChatter(text))
        {
            hint &= RankSignal.S;
            nameId = 0;
        }
        // The conductor may announce the last mark while riders are loading. Attach
        // this only to their latest link, never to the next one or another speaker.
        // Return false so the same line can still start the normal farewell timer.
        if (!withdraw && allowFinalMark && ConductorEvidence.CallsFinalMark(text))
        {
            if (speakers.TryGetValue(speaker, out var prior) && prior.LastReview is { Withdrawn: false } last
                && now >= prior.LastLink && now - prior.LastLink <= TimeSpan.FromSeconds(RideSafety.EvidenceSeconds))
            {
                last.FinalMark = true;
                last.Signal |= hint & RankSignal.S;
                if (nameId != 0) last.NamedA = nameId;
            }
            return false;
        }
        if (!withdraw && !next && hint == RankSignal.None) return false;
        var state = For(speaker, now);
        if (withdraw)
        {
            state.Hint = RankSignal.None;
            state.HintUntil = default;
            state.NamedA = 0;
        }
        // "Bot check" before a new pin must not consume a previous legitimate
        // stop. Right after a pin, the same warning retracts that pin instead.
        if (next || (RideTeleport.DecoyCall(text) && now - state.LastLink > FollowUp))
        {
            state.IgnoreUntil = now + NextWindow;
            return true;
        }
        // A delayed correction must still veto a final call after the shorter
        // duplicate/retraction window. An explicit "ignore next" was handled above.
        if (state.Recent.Count == 0 && state.LastReview is { } previous
            && (withdraw || (hint & RankSignal.S) != 0) && now >= state.LastLink
            && now - state.LastLink <= TimeSpan.FromSeconds(RideSafety.EvidenceSeconds))
        {
            previous.Withdrawn |= withdraw;
            previous.Signal |= hint & RankSignal.S;
            if (previous.FinalMark || withdraw) return withdraw;
        }
        if (state.Recent.Count > 0 && (withdraw || (hint & RankSignal.S) != 0
            || now - state.Recent[^1].At <= TimeSpan.FromSeconds(RideSafety.ReviewSeconds)))
        {
            var latest = state.Recent[^1].At;
            foreach (var (review, at) in state.Recent)
            {
                if (latest - at > TimeSpan.FromSeconds(RideSafety.ReviewSeconds)) continue;
                if (!withdraw && (hint & RankSignal.S) == 0
                    && !ReferenceEquals(review, state.Recent[^1].Review)) continue;
                review.Withdrawn |= withdraw;
                review.Signal |= hint;
                if (nameId != 0) review.NamedA = nameId;
            }
        }
        else if (withdraw)
            state.IgnoreUntil = now + NextWindow;
        else
        {
            state.Hint = hint;
            state.NamedA = nameId;
            state.HintUntil = now + NextWindow;
        }
        return withdraw;
    }

    internal LinkReview Link(RideSpeaker speaker, DateTime now, string text, RideSite? site = null)
    {
        var state = For(speaker, now);
        var review = new LinkReview
        {
            Withdrawn = now <= state.IgnoreUntil || Next.IsMatch(text) || Withdraw.IsMatch(text) || RideTeleport.Warning(text)
                || NonDestination.IsMatch(text) || RideTeleport.NonTrainLink(text)
                || (TrainEndPhrases.Find(text) != null && !ConductorEvidence.CallsFinalMark(text)
                    && !ConductorEvidence.CallsNextMark(text)),
            ChatterOrStaging = ConductorEvidence.IsChatter(text) || ConductorEvidence.IsStaging(text),
            FinalMark = ConductorEvidence.CallsFinalMark(text),
            Signal = (ConductorEvidence.IsChatter(text) ? Rank(text) & RankSignal.S : Rank(text))
                | (now <= state.HintUntil ? state.Hint : RankSignal.None),
            NamedA = now <= state.HintUntil ? state.NamedA : 0
        };
        // Shout and Yell can carry the same flag. A second channel must not revive a withdrawn stop.
        if (site is { } next && state.LastSite is { } last && state.LastReview is { } prior
            && now - state.LastLink <= TimeSpan.FromSeconds(RideSafety.ReviewSeconds)
            && next.Zone == last.Zone && next.Map == last.Map
            && MathF.Abs(next.X - last.X) <= RideSafety.Radius && MathF.Abs(next.Z - last.Z) <= RideSafety.Radius)
        {
            prior.Withdrawn |= review.Withdrawn;
            prior.ChatterOrStaging &= review.ChatterOrStaging;
            prior.FinalMark |= review.FinalMark;
            prior.Signal |= review.Signal;
            if (review.NamedA != 0) prior.NamedA = review.NamedA;
            review = prior;
        }
        state.LastSite = site;
        state.LastLink = now;
        state.LastReview = review;
        // A warning on a pin applies to that pin. Only a separate direction
        // arms a future veto. The review above carries it to duplicate posts.
        state.IgnoreUntil = default;
        state.HintUntil = default;
        if (state.Recent.Count >= 32) state.Recent.RemoveAt(0);
        state.Recent.Add((review, now));
        return review;
    }
}
