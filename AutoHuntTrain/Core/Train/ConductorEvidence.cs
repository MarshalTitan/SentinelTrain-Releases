using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace AutoHuntTrain.Core.Train;

// One instance per ride. Coordinates are world X/Z in yalms; a map link has no height.
internal sealed class ConductorEvidence
{
    internal const float SpawnTolerance = RideSafety.Radius;
    private static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan InstructionWindow = TimeSpan.FromMinutes(2);
    private readonly Dictionary<(string, uint), Candidate> candidates = new();

    private static readonly Regex Chatter = Pattern(@"\b(lfg|lfp|inv(?:ite)?\s+(?:me|pls|please)|where(?:'s| is| are)|anyone know|is this|are we|can (?:we|i)|looking for (?:a )?(?:party|group))\b|[?？]");
    private static readonly Regex Staging = Pattern(@"\b(regroup|meet (?:up|at|here)|gather (?:at|here|up)|start(?:s|ing)? (?:at|in)|start(?:ing)? (?:point|location)|aetheryte|wait (?:at|here))\b");
    private static readonly Regex NextMark = Pattern(@"\b(?:next\s+mark|(?:the\s+)?train(?:\s+is|['’]s)\s+(?:headed|heading)\s+(?:to|for))\b");
    private static readonly Regex NegativeDirection = Pattern(@"\b(?:not|ignore|disregard|skip|wrong|fake|bait|cancel(?:led|ed)?|don't|don’t)\b");
    // Limit this to present-tense announcements. Recalling a previous kill, asking
    // a question or just thanking the train is not a direction to approach a mark.
    private static readonly Regex FinalMark = Pattern(@"^[^\p{L}\p{N}]*(?:(?:this is|here is|here['’]s)\s+)?(?:(?:the|our)\s+)?(?:last|final)\s+mark\b(?:\s+of\s+(?:this|the|our)\s+train)?(?:\s*$|\s*[^\p{L}\p{N}\s])");
    private static readonly Regex CompletedOrSkipped = Pattern(@"\b(?:dead|down|gone|killed|defeated|skip|skipping|cancelled|canceled)\b");
    private static readonly Regex Directives = Pattern(@"\b(next (?:mark|stop|zone|instance|up)|(?:hold|wait) (?:pull|pulls|for pull)|(?:do not|don[’']t) (?:early )?pull|pull(?:ing)? (?:at|in|now)|switch (?:to )?instance|move (?:to|out)|train (?:starts|leaves|departs)|gather (?:at|here|up)|regroup (?:at|here)|meet (?:at|here)|starting in)\b");

    private sealed class Candidate
    {
        internal DateTime Seen, Instruction;
        internal Stop? Last;
    }

    internal readonly record struct Stop(uint Zone, int Instance, float X, float Z, int Spawn, DateTime At)
    {
        // Follow-up corrections update the same review after the three-second buffer.
        internal LinkReview? Review { get; init; }
        internal bool Usable => Review is null || (!Review.Withdrawn && !Review.CrystalOnly && !Review.KnownDead(Instance)
            && (Review.Signal & (RankSignal.S | RankSignal.Dead)) == 0);
    }
    private static Regex Pattern(string pattern) => new(pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    internal static bool CallsNextMark(string text)
        => NextMark.IsMatch(text) && !NegativeDirection.IsMatch(text) && !IsChatter(text) && !IsStaging(text);
    internal static bool CallsFinalMark(string text)
        => FinalMark.IsMatch(text) && !CompletedOrSkipped.IsMatch(text) && !IsChatter(text) && !IsStaging(text);
    internal static bool IsInstruction(string text) => !Chatter.IsMatch(text) && Directives.IsMatch(text);
    internal static bool IsStaging(string text) => Staging.IsMatch(text);
    internal static bool IsChatter(string text) => Chatter.IsMatch(text);
    private static (string, uint) Key(string name, uint home) => (name.ToUpperInvariant(), home);

    private Candidate Get(string name, uint home, DateTime at)
    {
        var key = Key(name, home);
        if (candidates.TryGetValue(key, out var c) && at - c.Seen <= Lifetime)
            return c;
        if (candidates.Count >= 32 && !candidates.ContainsKey(key))
            candidates.Remove(candidates.MinBy(x => x.Value.Seen).Key);
        return candidates[key] = new Candidate { Seen = at };
    }

    internal bool HasStop(string name, uint home, DateTime at)
        => candidates.TryGetValue(Key(name, home), out var c) && c.Last is { } stop
        && stop.Usable && at >= stop.At && at - stop.At <= Lifetime;

    internal void Hear(string name, uint home, DateTime at, string text)
    {
        if (!IsInstruction(text)) return;
        var c = Get(name, home, at);
        if (at > c.Instruction) c.Instruction = at;
        if (at > c.Seen) c.Seen = at;
    }

    internal string? Observe(string name, uint home, Stop stop, float? distance, bool namesMark, string text, bool confirmedA = false, bool recentDeparture = false)
    {
        // A train call in a link is still only one post. A matching live actor or
        // Sonar report can independently verify an explicit next-mark direction.
        var nextMark = CallsNextMark(text);
        if (!stop.Usable || home == 0 || string.IsNullOrWhiteSpace(name) || IsChatter(text) || IsStaging(text)
            || distance is not >= 0 || distance > (nextMark ? RideSafety.StopRadius : SpawnTolerance)
            || stop.Spawn < 0) return null;
        if (nextMark && confirmedA) return "next-mark instruction with independent A-rank confirmation";
        if (nextMark && recentDeparture) return "next-mark instruction heard just after an A-rank report in the same zone";

        var c = Get(name, home, stop.At);
        if (c.Last is { Usable: false }) c.Last = null;
        if (c.Last is { } newer && newer.At > stop.At) return null;
        var directed = c.Instruction != default && stop.At - c.Instruction <= InstructionWindow
            && c.Instruction - stop.At <= TimeSpan.FromSeconds(25);
        if (directed)
            return namesMark ? "separate train instruction and named A-rank stop" : "separate train instruction and verified spawn";
        if (c.Last is { } prior && stop.At > prior.At && stop.At - prior.At <= Lifetime && Distinct(prior, stop))
            return "two distinct plausible A-rank stops";
        if (c.Last is not { } last || Distinct(last, stop) || stop.At - last.At > Lifetime)
            c.Last = stop;
        if (stop.At > c.Seen) c.Seen = stop.At;
        return null;
    }

    private static bool Distinct(Stop a, Stop b)
    {
        if (a.Zone != b.Zone) return true;
        var dx = a.X - b.X;
        var dz = a.Z - b.Z;
        return a.Spawn != b.Spawn && dx * dx + dz * dz > 4 * SpawnTolerance * SpawnTolerance;
    }
}
