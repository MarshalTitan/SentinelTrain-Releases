namespace AutoHuntTrain.Core.Train;

internal enum RecoveryStep { WaitForKill, Grace, WaitForLink, AcceptRaise, Reviving, Return }

// A missing actor, elapsed time and a new flag are never evidence of death.
// The clock starts with positive evidence and resets if the exact actor is alive.
internal sealed class RideRecovery
{
    private const int RewardGraceMs = 2_000;
    private const int FinalRaiseGraceMs = 5_000;
    private long? deathAt;
    private long? acceptedAt;

    internal RecoveryStep Decide(long now, bool alive, bool confirmedDead, bool raiseOffered,
        bool reviving, bool nextReady, bool finished, long quietLimitMs = long.MaxValue)
    {
        if (alive) deathAt = null;
        else if (confirmedDead) deathAt ??= now;

        if (reviving || (acceptedAt is { } accepted && now - accepted < (raiseOffered ? 2_000 : 6_000)))
            return RecoveryStep.Reviving;
        if (raiseOffered) return RecoveryStep.AcceptRaise;
        if (deathAt is not { } killed) return RecoveryStep.WaitForKill;
        if (now - killed < RewardGraceMs) return RecoveryStep.Grace;
        if (nextReady) return RecoveryStep.Return;
        // Shout/Yell are local to the zone. Do not strand the rider at home before
        // the next reviewed destination is in hand. No flag is expected at train end.
        if (!finished && now - killed < quietLimitMs) return RecoveryStep.WaitForLink;
        return now - killed >= FinalRaiseGraceMs ? RecoveryStep.Return : RecoveryStep.Grace;
    }

    internal void RaiseSubmitted(long now) => acceptedAt = now;

    internal static bool RaisePrompt(string text)
    {
        if (text.Contains("return", StringComparison.OrdinalIgnoreCase)
            || text.Contains("home point", StringComparison.OrdinalIgnoreCase)) return false;
        return text.Contains("raise", StringComparison.OrdinalIgnoreCase)
            || text.Contains("resurrect", StringComparison.OrdinalIgnoreCase)
            || text.Contains("revive", StringComparison.OrdinalIgnoreCase);
    }
}
