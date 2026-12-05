namespace AutoHuntTrain.Core.Tasks;

// Probe only after an uninterrupted interval in range of the selected mark.
// An accepted action and an enemy-list entry are signals, never kill credit.
internal sealed class OpeningRecovery
{
    private const long IntervalMs = 3500;
    private const int MaxProbes = 3;
    private long? inRangeSince;
    private int probes;
    private int emptyQueueChecks;
    internal bool Sent { get; private set; }

    internal bool Probe(long now, bool ready)
    {
        if (!ready)
        {
            inRangeSince = null;
            emptyQueueChecks = 0;
            return false;
        }
        inRangeSince ??= now;
        if (probes >= MaxProbes || now - inRangeSince.Value < IntervalMs) return false;
        inRangeSince = now;
        probes++;
        return true;
    }

    internal void RecordAccepted() => Sent = true;
    internal bool NeedsRecovery(bool enemyListed, bool? rotating, bool? queued, bool casting)
    {
        emptyQueueChecks = queued == false && !casting ? emptyQueueChecks + 1 : 0;
        return !casting && (!enemyListed || rotating == false || emptyQueueChecks >= 2);
    }
}
