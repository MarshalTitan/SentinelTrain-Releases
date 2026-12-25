using AutoHuntTrain.Core.Ipc;
using AutoHuntTrain.Core.Train;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.ClientState.Objects.Types;
using ECommons;
using ECommons.DalamudServices;
using ECommons.UIHelpers.AddonMasterImplementations;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Component.GUI;
using System.Threading.Tasks;

namespace AutoHuntTrain.Core.Tasks;

public abstract partial class AutoCommon
{
    private const int MarkReviveCommand = 200;
    private const int MarkReviveReturn = 8;
    private const int MarkReviveAccept = 5;
    private const int MarkRevivePollMs = 200;
    private const int MarkWeaknessSettleMs = 1_000;

    private protected virtual bool ReadyForNextMark() => false;
    private protected virtual bool NoFurtherFlagsExpected() => true;
    private protected virtual long KnockoutQuietLimit => long.MaxValue;
    private protected virtual void OnReturnAfterKill() { }

    private protected async Task<bool> RecoverFromMarkKnockout(uint nameId = 0, ulong actor = 0,
        uint zone = 0, DateTime observed = default, Func<bool>? credited = null)
    {
        BossModIPC.Instance.ClearActive();
        TrainNavigation.Instance.Stop();
        MarkPhase = HuntPhase.Waiting;
        var recovery = new RideRecovery();
        var world = Svc.PlayerState.CurrentWorld.RowId;
        var instance = LifestreamIPC.Instance.CurrentInstance();
        var monitor = Plugin.Instance.ARanks;
        var nextReturn = 0L;
        var returnAttempts = 0;
        var returned = false;
        var notedDeath = false;
        RecoveryStep? previous = null;
        while (!CancelToken.IsCancellationRequested)
        {
            if (!Svc.ClientState.IsLoggedIn || (TagSession is { } session && session.OwnerId != Svc.PlayerState.ContentId))
                return false;
            if (ReviveZoning() || Svc.Objects.LocalPlayer is null)
            {
                Status = "Waiting for revival and zone loading";
                await DelayMs(MarkRevivePollMs);
                continue;
            }
            if (!IsMarkKnockedOut())
            {
                await DelayMs(MarkWeaknessSettleMs);
                if (CancelToken.IsCancellationRequested) return false;
                if (ReviveZoning() || IsMarkKnockedOut() || Svc.Objects.LocalPlayer is not { CurrentHp: > 0 }) continue;
                if (returned) OnReturnAfterKill();
                Diag($"Hunt: back on our feet in territory {Svc.ClientState.TerritoryType}.");
                return true;
            }

            var now = Environment.TickCount64;
            var samePlace = world != 0 && world == Svc.PlayerState.CurrentWorld.RowId
                && zone != 0 && Svc.ClientState.TerritoryType == zone && instance == LifestreamIPC.Instance.CurrentInstance();
            var pin = samePlace && actor != 0 && nameId != 0;
            var npc = pin ? Svc.Objects.SearchById(actor) as IBattleNpc : null;
            var exact = npc != null && npc.NameId == nameId && npc.GameObjectId == actor;
            var dead = exact && (npc!.IsDead || (npc.MaxHp > 0 && npc.CurrentHp == 0));
            var alive = exact && !dead;
            if (dead && !notedDeath)
            {
                monitor.RecordLocal(world, zone, instance, nameId, actor);
                notedDeath = true;
            }
            var confirmed = pin && !alive && (dead || credited?.Invoke() == true
                || monitor.Log.SawDeath(world, zone, instance, nameId, actor, observed)
                || (this is AutoRide ride && ride.MatchingDeathReport(nameId, instance, observed)));
            var offer = RevivalOffer();
            var step = recovery.Decide(now, alive, confirmed, offer == Offer.Raise,
                offer == Offer.Resolving, samePlace && ReadyForNextMark(), samePlace && NoFurtherFlagsExpected(), samePlace ? KnockoutQuietLimit : long.MaxValue);
            if (step != previous)
            {
                Status = step switch
                {
                    RecoveryStep.AcceptRaise => "Accepting Raise",
                    RecoveryStep.Reviving => "Waiting for resurrection",
                    RecoveryStep.Grace => "Mark down · waiting for Raise and rewards",
                    RecoveryStep.WaitForLink => "Mark down · waiting for Raise or next flag",
                    RecoveryStep.Return => "Mark down · returning home",
                    _ => "Return locked · waiting for Raise or confirmed kill",
                };
                Diag($"Hunt: {Status}.");
                previous = step;
            }
            if (step == RecoveryStep.AcceptRaise && AcceptOfferedRaise()) recovery.RaiseSubmitted(now);
            if (step == RecoveryStep.Return && now >= nextReturn && returnAttempts < 3
                && !CancelToken.IsCancellationRequested && !ReviveZoning() && IsMarkKnockedOut()
                && RevivalOffer() == Offer.None)
            {
                returned |= SendMarkReviveCommand(MarkReviveReturn);
                ++returnAttempts;
                nextReturn = now + 3_000;
            }
            if (returnAttempts == 3 && now >= nextReturn && step == RecoveryStep.Return)
                Status = "Return did not complete · waiting for Raise or manual Return";

            await DelayMs(MarkRevivePollMs);
        }
        return false;
    }

    private static bool ReviveZoning()
        => Svc.Condition[ConditionFlag.BetweenAreas] || Svc.Condition[ConditionFlag.BetweenAreas51];

    private enum Offer { None, Raise, Resolving }

    private static unsafe Offer RevivalOffer()
    {
        var agent = AgentRevive.Instance();
        if (agent != null)
        {
            if (agent->State == ReviveState.Reviving) return Offer.Resolving;
            if (agent->ResurrectionTimeLeft > 0 && agent->ResurrectingPlayerId is not (0 or 0xE0000000))
                return Offer.Raise;
        }
        return RaiseDialog() != null ? Offer.Raise : Offer.None;
    }

    private static unsafe AtkUnitBase* RaiseDialog()
    {
        if (!GenericHelpers.TryGetAddonByName<AtkUnitBase>(ReturnPromptAddonName, out var addon)
            || !GenericHelpers.IsAddonReady(addon) || !addon->IsVisible) return null;
        var prompt = new AddonMaster.SelectYesno(addon);
        return prompt.Addon->PromptText != null && RideRecovery.RaisePrompt(prompt.Text) ? addon : null;
    }

    private unsafe bool AcceptOfferedRaise()
    {
        if (CancelToken.IsCancellationRequested || ReviveZoning() || !IsMarkKnockedOut()) return false;
        var dialog = RaiseDialog();
        if (dialog == null) return RevivalOffer() == Offer.Raise && SendMarkReviveCommand(MarkReviveAccept);
        var prompt = new AddonMaster.SelectYesno(dialog) { RespectDisabledButtons = true };
        if (prompt.Addon->YesButton == null || !prompt.Addon->YesButton->IsEnabled) return false;
        prompt.Yes();
        return true;
    }

    private protected Task<bool> EnsureStanding()
        => IsMarkKnockedOut() ? RecoverFromMarkKnockout() : Task.FromResult(true);

    private bool SendMarkReviveCommand(int operation)
    {
        try
        {
            if (GameMain.ExecuteCommand(MarkReviveCommand, operation)) return true;
            Diag($"Hunt: the revive command ({operation}) was not accepted");
        }
        catch (Exception exception)
        {
            Warn($"Hunt: the revive command ({operation}) failed: {exception.Message}");
        }
        return false;
    }
}
