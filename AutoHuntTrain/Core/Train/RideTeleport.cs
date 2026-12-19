using AutoHuntTrain.Core.Feed;
using AutoHuntTrain.Core.Marks;
using System.Text.RegularExpressions;

namespace AutoHuntTrain.Core.Train;

// Changing zones loses the current Shout channel. Check the train listing, not the
// rider's auto-join filters. A manual ride may have no listing to compare against.
internal static class RideTeleport
{
    // Compare the distance left to the arrival radius. Use the normal 300m cast/load
    // allowance, with a 60m margin for losing a mount that's already moving.
    internal static bool ShortcutWins(float direct, float fromCrystal, float detour, float radius, bool mounted)
    {
        if (!float.IsFinite(direct) || !float.IsFinite(fromCrystal) || !float.IsFinite(detour)
            || !float.IsFinite(radius) || direct <= radius || fromCrystal < 0 || detour < 0 || radius < 0)
            return false;
        var saving = direct - radius - MathF.Max(0, fromCrystal - radius) - detour;
        return saving > (mounted ? 360f : 300f);
    }

    internal static bool Ready(uint here, uint destination, DateTime posted, DateTime now)
        => here != 0 && destination != 0 && now >= posted
            && (here == destination || now - posted >= TimeSpan.FromSeconds(RideSafety.ReviewSeconds));

    internal static string? BlockReason(Announcement? plan, ExpansionKind? destination,
        RideStop decision, bool disputed)
    {
        if (disputed) return "two riders warned about this link";
        if (decision == RideStop.CrystalOnly) return "S detour or S-only spawn";
        if (!destination.HasValue) return "unknown train expansion";
        if (plan is { } route && !route.Includes(ExpansionGroups.FromExpansionKind(destination.Value)))
            return "outside the announced " + route.RouteLabel + " route";
        return null;
    }

    private static Regex Pattern(string pattern) => new(pattern, RegexOptions.IgnoreCase
        | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);

    // Explicit directions only. A generic mention of automation, a question about
    // the party, or an instruction not to pull cannot establish a false destination.
    private static readonly Regex Caution = Pattern(
        @"\b(?:(?:do not|don['’]?t|never)\s+(?:(?:take|use|click)\s+(?:(?:this|that|the|my|next)\s+){0,3}(?:tp|teleport|flag|link|pin)|tp|teleport|go there|follow (?:this|that|the) (?:link|flag|pin))"
        + @"|(?:wrong|fake|bait|false|troll|decoy|bogus|bad)\s+(?:map|zone|location|flag|link|pin|tp|teleport|coords?)"
        + @"|(?:ignore|skip|disregard)\s+(?:that|this|the last|the previous)\s+(?:link|flag|pin|tp|teleport)"
        + @")\b");
    private static readonly Regex Retraction = Pattern(
        @"\b(?:(?:that|this|it)(?:['’]s| is| was)\s+(?:a\s+)?(?:bait|trap|decoy|fake|troll)"
        + @"|(?:flag|link|pin|tp|teleport)\s+(?:is |was )?(?:a )?(?:bait|trap|decoy|fake|troll)"
        + @"|(?:hold|cancel|stop)\s+(?:the |your )?(?:teleports?|tps?)|stay (?:here|in (?:this|the current) (?:zone|map))"
        + @"|(?:not|isn['’]?t)\s+(?:the |our |a )?(?:real (?:link|flag|pin)|train stop|next (?:zone|map|mark|stop))"
        + @")\b");
    private static readonly Regex Decoy = Pattern(
        @"\b(?:(?:bot|bots|botter|botters|auto(?:mated)? players?)\s+(?:check|test|bait|trap|only|go (?:here|there|to)|follow this)"
        + @"|(?:for|bait(?:ing)?|trick(?:ing)?|troll(?:ing)?|send(?:ing)?|lose|losing)\s+(?:the |all |any )?(?:bots?|botters?|auto(?:mated)? players?))\b");

    private static readonly Regex Unrelated = Pattern(
        @"\b(?:off[ -]?(?:route|train)|side trip|unrelated (?:flag|link|pin)|unrelated to (?:this |the )?train"
        + @"|not (?:part of |on |for )?(?:this |the |our )?train|(?:treasure|treasure hunt) map|b[ -]?rank|rank[ -]?b"
        + @"|(?:special|boss|rare) fate|fate (?:up|spawn|here)|(?:minion|treasure) hunt)\b");

    private static readonly Regex Upcoming = Pattern(
        @"\b(?:next (?:one|post|pin|link|flag|tp|teleport|map|zone|mark) (?:is|will|for|to|as)|(?:avoid|ignore|skip|disregard|follow|click|take|use) (?:this |the |my )?next|(?:let['’]?s|going to|gonna|about to|time to)\s+(?:bait|trick|troll|send|lose)|(?:posting|sending|making) (?:a |the )?(?:fake|decoy|bait)|bot (?:check|test|trap) (?:next|incoming|coming up))\b");

    internal static bool NonTrainLink(string text) => Unrelated.IsMatch(text);
    internal static bool DecoyCall(string text) => Decoy.IsMatch(text);

    internal static bool Warning(string text) => Caution.IsMatch(text) || Retraction.IsMatch(text) || Decoy.IsMatch(text);
    internal static bool WarnsNext(string text) => Upcoming.IsMatch(text);
}

// Warnings can only veto a particular cross-zone post. No player names or chat
// are persisted. The same character in two channels counts once.
internal sealed class TransferWarnings
{
    private RideSpeaker? first;
    internal bool Disputed { get; private set; }

    internal bool Report(RideSpeaker lead, RideSpeaker witness, uint origin, uint here, uint destination,
        DateTime posted, DateTime now, string text)
    {
        if (Disputed || origin == 0 || here != origin || destination == origin || destination == 0
            || lead.World == 0 || witness.World != lead.World || witness.Home == 0
            || string.IsNullOrWhiteSpace(witness.Name)
            || RideSafety.SameSpeaker(lead.Name, lead.Home, witness.Name, witness.Home)
            || now < posted || now - posted > TimeSpan.FromSeconds(RideSafety.ReviewSeconds)
            || ConductorEvidence.IsChatter(text) || !RideTeleport.Warning(text) || RideTeleport.WarnsNext(text))
            return false;
        if (first is not { } prior)
        {
            first = witness;
            return false;
        }
        if (RideSafety.SameSpeaker(prior.Name, prior.Home, witness.Name, witness.Home)) return false;
        return Disputed = true;
    }
}
