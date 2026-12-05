namespace AutoHuntTrain.Core.Conducting;

internal readonly record struct ConductorContext(bool LoggedIn, ulong Character, uint HomeWorld, uint World,
    uint Territory, int Instance, bool Ready);
internal readonly record struct ConductorObservation(ulong ObjectId, uint NameId, uint Territory, int Instance,
    float WorldX, float WorldZ, uint Hp, bool Dead);

// No native actions: it freezes review authority and tracks one exact observed mark. Missing objects are never deaths.
internal sealed class ConductorProgress
{
    private const long LifetimeMs = 3 * 60 * 60 * 1000;
    private ConductorContext owner;
    private long started;
    private ulong observed;
    private bool sawAlive;
    public ConductorPlan? Plan { get; private set; }
    public bool Active { get; private set; }
    public bool ReviewRequired { get; private set; }
    public int Index { get; private set; }
    public ConductorRefusal Refusal { get; private set; }
    public ConductorStop? Current => Plan is { } p && Index < p.Stops.Count ? p.Stops[Index] : null;

    public bool Activate(ConductorPlan plan, ConductorContext context, long now)
    {
        if (Active) return Refuse(ConductorRefusal.Active);
        if (!context.LoggedIn || context.Character == 0 || context.HomeWorld == 0 || context.World == 0) return Refuse(ConductorRefusal.IdentityChanged);
        if (context.World != plan.WorldId) return Refuse(ConductorRefusal.WrongWorld);
        if (!context.Ready) return Refuse(ConductorRefusal.Busy);
        Plan = plan; owner = context; started = now; Index = 0; observed = 0; sawAlive = false;
        ReviewRequired = false; Active = true; Refusal = ConductorRefusal.None;
        return true;
    }

    public bool Validate(ConductorContext context, long now)
    {
        if (!Active) return Refuse(ReviewRequired ? ConductorRefusal.ReviewRequired : ConductorRefusal.Completed);
        if (!context.LoggedIn || context.Character != owner.Character || context.HomeWorld != owner.HomeWorld || context.World != owner.World)
        { Revoke(ConductorRefusal.IdentityChanged); return false; }
        if (now < started || now - started > LifetimeMs) { Revoke(ConductorRefusal.Expired); return false; }
        return true;
    }

    public bool AtCurrent(ConductorContext context) => Current is { } stop && context.Territory == stop.TerritoryId && context.Instance == stop.Instance;

    public bool Observe(ConductorContext context, ConductorObservation? observation, bool autoAdvance, long now)
    {
        if (!Validate(context, now)) return false;
        if (!context.Ready || !AtCurrent(context)) { observed = 0; sawAlive = false; return false; }
        if (Current is not { } stop || observation is not { } sample || sample.ObjectId == 0 || sample.NameId != stop.NameId
            || sample.Territory != stop.TerritoryId || sample.Instance != stop.Instance
            || !float.IsFinite(sample.WorldX) || !float.IsFinite(sample.WorldZ)
            || Math.Pow((double)sample.WorldX - stop.WorldX, 2) + Math.Pow((double)sample.WorldZ - stop.WorldZ, 2) > 150 * 150)
        { observed = 0; sawAlive = false; return false; }
        if (sample.Hp > 0 && !sample.Dead)
        {
            // A replacement with the same name must itself be observed alive, and cannot complete the old object.
            observed = sample.ObjectId; sawAlive = true; return false;
        }
        if (!autoAdvance || !sawAlive || sample.ObjectId != observed || sample.Hp != 0) return false;
        return Advance();
    }

    public bool Next(ConductorContext context, bool markDefeated, long now)
    {
        if (!Validate(context, now)) return false;
        if (!context.Ready) return Refuse(ConductorRefusal.Busy);
        if (!AtCurrent(context)) return Refuse(ConductorRefusal.WrongLocation);
        // A manual Next is an explicit skip/confirmation, not a fabricated native death receipt.
        // markDefeated only describes the user's choice; automatic death progression uses Observe exclusively.
        _ = markDefeated;
        return Advance();
    }

    private bool Advance()
    {
        Index++; observed = 0; sawAlive = false; Refusal = ConductorRefusal.None;
        if (Current is null) { Active = false; Refusal = ConductorRefusal.Completed; }
        return true;
    }

    public void Stop() { Active = false; observed = 0; sawAlive = false; }
    private void Revoke(ConductorRefusal refusal) { Stop(); ReviewRequired = true; Refusal = refusal; }
    private bool Refuse(ConductorRefusal refusal) { Refusal = refusal; return false; }
}
