namespace AutoHuntTrain.Core.Train;

// Per-run ownership and retry budget. A departure during the cooldown stays
// pending; a replacement party can never inherit recruitment authorization.
internal sealed class RecruitmentWindow
{
    public long PartyId { get; private set; }
    public int LastCount { get; private set; }
    public int Attempts { get; private set; }
    public long RetryAtMs { get; private set; }
    public bool Invalidated { get; private set; }
    public bool Pending { get; private set; }

    public bool Observe(long partyId, int count, bool qualified, bool listingUp, bool busy, long nowMs)
    {
        if (!qualified || Invalidated || partyId == 0 || count is < 2 or > 8) return false;
        if (PartyId == 0) PartyId = partyId;
        if (PartyId != partyId) { Invalidated = true; Pending = false; return false; }
        if (LastCount > count && !listingUp) Pending = true;
        LastCount = count;
        if (count == 8 || listingUp) Pending = false;
        if (!Pending || busy || nowMs < RetryAtMs || Attempts >= 3) return false;
        Pending = false;
        Attempts++;
        RetryAtMs = nowMs + 60_000;
        return true;
    }
}
