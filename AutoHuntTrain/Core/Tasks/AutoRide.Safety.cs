using AutoHuntTrain.Core.Ipc;
using AutoHuntTrain.Core.Marks;
using AutoHuntTrain.Core.Train;
using AutoHuntTrain.Core.Travel;
using ECommons.DalamudServices;
using System.Numerics;
using System.Threading.Tasks;
using SentinelCore.Diagnostics;

namespace AutoHuntTrain.Core.Tasks;

internal sealed partial class AutoRide
{
    private protected override bool TrainTargetAllowed(MarkSighting sighting, uint nameId, uint territory)
    {
        if (CancelToken.IsCancellationRequested || !followingFlag || atDetour || !StillOurs(followedFlag)
            || followedFlag.TerritoryId != territory || Svc.ClientState.TerritoryType != territory
            || (followedFlag.NamesInstance && LifestreamIPC.Instance.CurrentInstance() != followedFlag.Instance)
            || !HuntMarkRegistry.TryGet(nameId, out var mark) || HuntMarkRegistry.SpawnTerritoryOf(nameId) != territory
            || MarkFinder.Resolve(sighting) is not Dalamud.Game.ClientState.Objects.Types.IBattleNpc { IsTargetable: true, IsDead: false } npc
            || npc.NameId != nameId || !RideSafety.MayEngage(mark.Rank, npc.CurrentHp, npc.MaxHp))
            return false;

        // The live, pinned actor supplies local A evidence. Avoid rescanning the whole object
        // table on every combat tick, while still checking incoming S/death signals and withdrawals.
        return Inspect(followedFlag, out _, nameId) == RideStop.FollowA;
    }

    private protected override bool ReadyForNextMark()
    {
        if (conductorEnded || listener.HasPendingReview(conductor)) return false;
        if (!hasPending && !hasHeldFlag) return false;
        var next = hasPending ? pending : heldFlag;
        if (followingFlag && (next.PostedAtUtc <= followedFlag.PostedAtUtc || next.Repeats(followedFlag)
            || ReferenceEquals(next.Review, followedFlag.Review))) return false;
        // A flag can be queued just before the rider dies. Keep the correction window for Return.
        return RideSafety.ReadyToPublish(DateTime.UtcNow - next.PostedAtUtc, false, false)
            && TransferReady(next) && StillOurs(next) && RideSafety.CanTravel(Inspect(next));
    }

    private protected override bool NoFurtherFlagsExpected()
        => !hasPending && !hasHeldFlag && !listener.HasPendingReview(conductor)
            && (conductorEnded || ThanksEndReached() || AllExpectedMarksCredited(out _));

    private protected override long KnockoutQuietLimit => QuietEndMs();

    private protected override void OnReturnAfterKill() => teleportAfterReturn = true;

    internal bool MatchingDeathReport(uint name, int instance, DateTime seen)
    {
        var flag = followingFlag ? followedFlag : arrivedFlag;
        return flag.ObservedWorldId == Svc.PlayerState.CurrentWorld.RowId
            && flag.TerritoryId == Svc.ClientState.TerritoryType
            && RideSafety.InstanceMatches(flag.Instance, instance)
            && Plugin.Instance.ARanks.Reports.ConfirmedDeath(flag.Site with { Instance = instance }, name, seen, DateTime.UtcNow);
    }

    private async Task<bool> RecoverAtFlag(FlagPost flag)
    {
        Plugin.Signal(SignalKind.Recovery);
        var here = flag.ObservedWorldId == Svc.PlayerState.CurrentWorld.RowId
            && flag.TerritoryId == Svc.ClientState.TerritoryType
            && RideSafety.InstanceMatches(flag.Instance, LifestreamIPC.Instance.CurrentInstance());
        if (here && lastLocalMark.NameId == 0
            && TrySightZoneMark(flag.TerritoryId, new Vector3(flag.WorldX, 0, flag.WorldZ), out var sighted)
            && sighted.Rank == HuntMarkRank.A && (flag.Review?.NamedA is not > 0 || flag.Review.NamedA == sighted.NameId))
        {
            lastLocalMark = sighted;
            lastLocalSeen = DateTime.UtcNow;
        }
        var mark = here ? lastLocalMark : default;
        return await RecoverFromMarkKnockout(mark.NameId, mark.Sighting.GameObjectId, flag.TerritoryId, lastLocalSeen);
    }

    private long nextLegCheck;
    private bool legVetoed;
    private bool atDetour;
    private string holdStatus = string.Empty;

    // All paths, including replay, held flags and instance overrides, use the actual world of receipt.
    private static bool FreshForDeparture(in FlagPost flag)
        => RideSafety.CanDepart(flag.PostedAtUtc, DateTime.UtcNow, Plugin.Instance.Configuration.LateJoinLimitSeconds);

    private bool InRide(in FlagPost flag)
    {
        if (CancelToken.IsCancellationRequested || !Svc.ClientState.IsLoggedIn
            || flag.Review is not { Withdrawn: false } || !flag.Site.Valid || !FlagListener.Listening(flag.ChatType)
            || flag.ObservedWorldId != Svc.PlayerState.CurrentWorld.RowId
            || flag.PostedAtUtc <= session.LastSettledFlagAtUtc || flag.PostedAtUtc > DateTime.UtcNow
            || !float.IsFinite(flag.MapX) || !float.IsFinite(flag.MapY)
            || !FlagListener.ValidMap(flag.TerritoryId, flag.MapId)) return false;
        if ((!followingFlag || !ReferenceEquals(followedFlag.Review, flag.Review)) && !FreshForDeparture(flag)) return false;
        if (announcement is not { } plan) return true;
        if (plan.World.Id != flag.ObservedWorldId) return false;
        if (!session.JoinedTrain && plan.PastTrainListingAt(DateTime.UtcNow)) return false;
        return flag.PostedAtUtc >= (plan.StartIsGuessed ? plan.Order.Linked : plan.EarliestStartAtUtc - PickWindowBeforeStart);
    }

    // The timer runs from chat receipt, including time already spent fighting or
    // reviewing the speaker. It is shared by Return, self travel and party offers.
    private static bool TransferReady(in FlagPost flag)
        => RideTeleport.Ready(Svc.ClientState.TerritoryType, flag.TerritoryId, flag.PostedAtUtc, DateTime.UtcNow);

    private RideStop Inspect(in FlagPost flag) => Inspect(flag, out _);

    private RideStop Inspect(in FlagPost flag, out ZoneMarkSighting local, uint pinnedA = 0)
    {
        local = default;
        if (!InRide(flag) || flag.Review is not { } review) return RideStop.Reject;
        if (review.NamedA != 0 && HuntMarkRegistry.SpawnTerritoryOf(review.NamedA) != flag.TerritoryId)
            return RideStop.Reject;

        var site = flag.Site;
        var here = Svc.ClientState.TerritoryType == site.Zone;
        var instance = here ? LifestreamIPC.Instance.CurrentInstance() : 0;
        if (site.Instance == 0 && instance > 0) site = site with { Instance = instance };
        var trusted = conductor.IsSet && conductor.Matches(flag);
        var nextMark = ConductorEvidence.CallsNextMark(flag.Message);
        var reports = Plugin.Instance.ARanks.Reports.Near(site, DateTime.UtcNow, trusted || nextMark);
        if (pinnedA != 0)
        {
            if (review.NamedA != 0 && review.NamedA != pinnedA) return RideStop.Reject;
            reports |= RankSignal.A;
        }
        else if (here && instance == site.Instance
            && TrySightZoneMark(site.Zone, new Vector3(site.X, 0, site.Z), out local))
        {
            if (local.Rank == HuntMarkRank.S) reports |= RankSignal.S;
            else if (review.NamedA != 0 && review.NamedA != local.NameId) return RideStop.Reject;
            else reports |= RankSignal.A;
        }
        var decision = review.Decide(site, reports, Plugin.Instance.Configuration.ConfirmSharedSpawns, trusted, nextMark);
        if (!here && decision != RideStop.Reject)
        {
            review.TransferBlock = RideTeleport.BlockReason(announcement, ExpansionOf(site.Zone), decision, review.Warnings.Disputed);
            if (review.TransferBlock != null) return RideStop.Reject;
            if (trusted && announcement is { } plan)
                Plugin.Instance.ARanks.PollFaloop(plan, DateTime.UtcNow, CancelToken, activeRide: session.JoinedTrain, pendingOnly: true);
        }
        // A reset is a travel veto only. Never displace a live actor, initiate Return,
        // award credit, or treat an open window as a positive sighting. For a remote
        // unnumbered pin, only unnumbered resets match. Never merge numbered instances.
        if (trusted && !engaging && pinnedA == 0 && local.NameId == 0 && RideSafety.CanTravel(decision)
            && Plugin.Instance.ARanks.RecentlyReset(site, review.NamedA, DateTime.UtcNow)
            && (site.Instance > 0 || !here || LifestreamIPC.Instance.KnownCurrentInstance() == 0))
        {
            if (!review.ResetReported)
                Diag($"Ride: skipped {TerritoryNames.Of(site.Zone)} pin after recent Faloop resets for all matching A ranks.");
            review.ResetReported = true;
            return RideStop.Reject;
        }
        return decision;
    }

    private bool StillOurs(in FlagPost flag)
        => RefreshConductor().Matches(flag) && InRide(flag);

    private bool StopLeg()
    {
        if (IsMarkKnockedOut()) return true;
        if (!hasLegFlag) return false;
        if (legVetoed || legFlag.Review is not { Withdrawn: false }) return true;
        var now = Environment.TickCount64;
        if (now < nextLegCheck) return false;
        nextLegCheck = now + MarkHealthSampleMs;
        if (announcement is { } plan && session.JoinedTrain)
            Plugin.Instance.ARanks.PollFaloop(plan, DateTime.UtcNow, CancelToken, activeRide: true, pendingOnly: true);
        if (!StillOurs(legFlag) || !RideSafety.CanTravel(Inspect(legFlag))) legVetoed = true;
        return legVetoed;
    }

    // S detours may park at a crystal on this map. Never change Shout zones for one.
    private async Task CheckAtCrystal(FlagPost flag, string label)
    {
        if (Svc.ClientState.TerritoryType != flag.TerritoryId) return;
        var zone = TerritoryNames.Of(flag.TerritoryId);
        var point = new Vector3(flag.WorldX, 0, flag.WorldZ);
        atDetour = true;
        holdStatus = "Holding for the next verified train link";
        progress.ClearFlag();
        offeredTerritoryId = 0;
        progress.SetRidePhase(RidePhase.Travelling);
        Diag($"{label}: {zone} S detour. Only a direct aetheryte is allowed.");
        if (!ZoneAetherytes.TryFindNearest(flag.TerritoryId, point, out var crystal)
            || !StillOurs(flag) || hasPending || conductorEnded
            || !await TravelToPlannedAetheryte(crystal.Id, label, anywhereInZone: false,
                mayDepart: () => Svc.ClientState.TerritoryType == flag.TerritoryId && !hasPending && !conductorEnded
                    && StillOurs(flag) && Inspect(flag) != RideStop.Reject)
            || CancelToken.IsCancellationRequested || Svc.ClientState.TerritoryType != flag.TerritoryId)
        {
            Diag($"{label}: no confirmed direct landing in {zone}. Waiting for another flag.");
            return;
        }
        if (!StillOurs(flag) || hasPending || conductorEnded) return;
        if (flag.NamesInstance && (!await SwitchToInstance(flag.Instance, label,
                () => !hasPending && !conductorEnded && StillOurs(flag) && Inspect(flag) != RideStop.Reject)
            || !RideSafety.InstanceMatches(flag.Instance, LifestreamIPC.Instance.CurrentInstance()))) return;
        bool CurrentStop() => !CancelToken.IsCancellationRequested && !hasPending && !conductorEnded
            && Svc.ClientState.TerritoryType == flag.TerritoryId && StillOurs(flag)
            && (!flag.NamesInstance || RideSafety.InstanceMatches(flag.Instance, LifestreamIPC.Instance.CurrentInstance()));
        if (!CurrentStop()) return;
        await MountOnArrival(flag.TerritoryId, flag.ObservedWorldId, () => !CurrentStop());
        if (!CurrentStop()) return;
        progress.SetRidePhase(RidePhase.WaitingForFlag);
        if (!await WaitUntilTimed(() => !CurrentStop() || AtAetheryteMarker(crystal.Position), 10_000, label)
            || !CurrentStop()) return;
        holdStatus = $"S detour · waiting at {crystal.Name} for the next train link";
        Diag($"{label}: S detour in {zone}. Staying at {crystal.Name} for the next link.");
        CountFlag(flag);
    }

    private async Task HandleFlag(FlagPost flag)
    {
        var decision = Inspect(flag);
        if (decision == RideStop.Reject || !StillOurs(flag)) return;
        if (!RideSafety.CanTravel(decision))
        {
            if (decision == RideStop.CrystalOnly) await CheckAtCrystal(flag, "ride-crystal");
            if (!CancelToken.IsCancellationRequested)
            {
                if (!hasPending || !RideSafety.IsInstanceCorrection(flag.Review, flag.Instance, pending.Review, pending.Instance))
                    session.LastSettledFlagAtUtc = flag.PostedAtUtc;
                BeginWaiting();
            }
            return;
        }
        if (CancelToken.IsCancellationRequested || hasPending || !FreshForDeparture(flag) || !StillOurs(flag)
            || !RideSafety.CanTravel(Inspect(flag)))
        {
            if (!CancelToken.IsCancellationRequested) BeginWaiting();
            return;
        }
        // Fire the guest check without waiting for network I/O. StopLeg consumes the
        // result while travelling. The same 30-second throttle covers catch-up and rides.
        if (announcement is { } plan && session.JoinedTrain)
            Plugin.Instance.ARanks.PollFaloop(plan, DateTime.UtcNow, CancelToken, activeRide: true);
        atDetour = false;
        legVetoed = false;
        nextLegCheck = 0;
        await FollowFlag(flag);
    }
}
