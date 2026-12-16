using AutoHuntTrain.Core.Conducting;
using AutoHuntTrain.Core.Localization;
using AutoHuntTrain.Core.Train;
using ECommons.DalamudServices;

namespace AutoHuntTrain.Core.Tasks;

internal sealed partial class AutoHuntController
{
    private ConductorManualBreak? spendingBreak;
    private ConductorIdentity spendingConductor;
    private ConductorContext spendingOwner;
    private long lastSpendingFlag;
    public bool SpendingBreak => spendingBreak is not null;
    public bool CanBeginSpendingBreak => !Paused && !Settling && RidesFlags && Phase == HuntPhase.Waiting
        && session is { Recorded: false, Conductor.IsSet: true } && !Plugin.Instance.ConductorBoard.Active && ConductorReadiness.KnownIdle();

    public bool BeginSpendingBreak()
    {
        if (!CanBeginSpendingBreak || session is not { } original) return false;
        spendingOwner = ConductorBoard.ReadContext();
        spendingConductor = original.Conductor;
        var bookmark = new ConductorManualBreak(original, spendingOwner, spendingConductor.Name, spendingConductor.WorldId, Environment.TickCount64);
        Pause(PauseReason.Manual);
        if (!Paused || !ReferenceEquals(session, original)) { bookmark.Revoke(); return false; }
        spendingBreak = bookmark; lastSpendingFlag = 0;
        Svc.Chat.Print($"{AhtConstants.LogPrefix} {Loc.T(L.Conductor.SpendingStarted)}");
        return true;
    }

    public void NoteSpendingFlag(FlagPost post)
    {
        if (spendingBreak is null || session is null || !Paused || !spendingConductor.Matches(post)) return;
        var context = ConductorBoard.ReadContext();
        if (!context.LoggedIn || context.Character != spendingOwner.Character || context.HomeWorld != spendingOwner.HomeWorld || context.World != spendingOwner.World)
        { spendingBreak.Revoke(); return; }
        if (post.TerritoryId == 0 || post.MapId == 0 || !float.IsFinite(post.MapX) || !float.IsFinite(post.MapY)) return;
        lastSpendingFlag = Environment.TickCount64;
    }

    public bool CanResumeSpendingBreak => spendingBreak is { } bookmark && Paused && session is { Recorded: false } original
        && !Feed.RideRules.TravelBlocked() && !Core.Ipc.LifestreamIPC.Instance.IsBusy()
        && bookmark.CanResume(original, ConductorBoard.ReadContext(), EffectiveConductor().Name, EffectiveConductor().WorldId,
            !Settling && !Plugin.Instance.PartyFinderListing.Busy && !Plugin.Instance.ConductorBoard.Active && ConductorReadiness.KnownIdle(), lastSpendingFlag, Environment.TickCount64);

    private ConductorIdentity EffectiveConductor() => Conductor.Current.IsSet ? Conductor.Current : session?.Conductor ?? ConductorIdentity.None;

    public bool ResumeSpendingBreak()
    {
        if (!CanResumeSpendingBreak || session is not { } original || spendingBreak is not { } bookmark) return false;
        var conductor = EffectiveConductor();
        if (!bookmark.ConsumeResume(original, ConductorBoard.ReadContext(), conductor.Name, conductor.WorldId,
            !Settling && !Plugin.Instance.PartyFinderListing.Busy && !Plugin.Instance.ConductorBoard.Active && ConductorReadiness.KnownIdle(), lastSpendingFlag, Environment.TickCount64)) return false;
        // Keep the consumed bookmark until this exact session/task is observed running. A refused/unknown
        // Resume cannot fall back to ordinary Resume or consume a second fresh flag.
        try { ResumeCore(); }
        catch (Exception ex) { bookmark.Revoke(); RunLog.Warning(ex, "Manual spending resume is uncertain; Stop is required before another acquisition."); return false; }
        if (!bookmark.CanReleaseAfterResume(session!, Paused, currentTask is not null && AutoHuntTrain.Core.Tasks.Automation.Instance.Running
            && ReferenceEquals(AutoHuntTrain.Core.Tasks.Automation.Instance.CurrentTask, currentTask))) return false;
        spendingBreak = null; lastSpendingFlag = 0;
        return true;
    }

    public void RevokeSpendingBreak(bool clear = false)
    {
        spendingBreak?.Revoke();
        if (clear) { spendingBreak = null; lastSpendingFlag = 0; }
    }

    private void TickSpendingBreak()
    {
        if (spendingBreak is not { } bookmark || session is not { } original) return;
        var conductor = EffectiveConductor();
        _ = bookmark.CanResume(original, ConductorBoard.ReadContext(), conductor.Name, conductor.WorldId,
            false, lastSpendingFlag, Environment.TickCount64); // Observe identity/expiry even while the user is travelling.
    }
}
