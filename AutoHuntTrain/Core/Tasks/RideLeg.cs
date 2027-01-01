using AutoHuntTrain.Core.Ipc;
using AutoHuntTrain.Core.Localization;
using AutoHuntTrain.Core.Train;
using AutoHuntTrain.Core.Travel;
using Dalamud.Game.ClientState.Conditions;
using ECommons.DalamudServices;
using System.Numerics;
using AutoHuntTrain.Core.Stats;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using SentinelCore.Navigation;
using System.Threading.Tasks;

namespace AutoHuntTrain.Core.Tasks;

internal enum RideLegOutcome : byte
{
    Arrived,
    ZoneUnreached,
    InstanceUnreached,
    FlagUnreached,
    Cancelled,
    Faulted,
}

// One leg of a ride, run as its own task so the ride can cancel it the moment a newer flag arrives, with every
// teleport and move inside it unwinding through the leg's own cancellation.
internal sealed partial class RideLeg(FlagPost flag, string label, bool alreadyBroughtIn, bool afterReturn = false) : AutoCommon
{
    // A flag marks where the conductor stood, and the mark is pulled near it; getting closer only costs time.
    public const float ArriveWithinMeters = 15f;
    internal required Func<RideStop> CheckRank { get; init; }
    private SharedApproach? shared;

    private const int TeleportWatchdogMs = 60_000;
    private const int NavmeshWaitMs = 60_000;
    private const int TeleportWaitPollFrames = 10;
    // A teleport already casting or loading when the wait runs out is given this long to land.
    private const int TeleportUnderwayGraceMs = 30_000;
    // A wait set to never end still does after as long as a leg may travel: the train has moved on by then.
    private const int UnlimitedTeleportWaitMs = AutoRide.LegBudgetMs;
    // The walk in from a landing short of the flag is sized like any trip: a base plus the slowest plausible pace on foot.
    private const int WalkBaseMs = 10_000;
    private const float WalkMinSpeedMetersPerSecond = 3f;

    private enum TeleportWaitOutcome : byte { BroughtIn, TeleportItself, GiveUp }

    public RideLegOutcome Outcome { get; private set; } = RideLegOutcome.Cancelled;

    // Only while it waits for someone else's teleport: before the wait and after it the leg makes its own way.
    public bool AwaitsTeleport { get; private set; }

    // The task runner swallows exceptions, so a leg that blew up would otherwise look like a quiet failure.
    public Exception? Fault { get; private set; }

    // How much longer than its own budget a leg to this flag may run, since the wait for someone else's teleport is
    // not travel time.
    public static int TeleportWaitAllowanceMs(in FlagPost post)
    {
        var configuration = Plugin.Instance.Configuration;
        if (configuration.FlagTeleportMode != FlagTeleportMode.WaitForTeleport || Svc.ClientState.TerritoryType == post.TerritoryId)
        {
            return 0;
        }

        return TeleportWaitLimitMs(configuration) + TeleportUnderwayGraceMs;
    }

    protected override async Task Execute()
    {
        try
        {
            Outcome = await Follow();
            if (Outcome == RideLegOutcome.Arrived) await SpreadWaitingPosition();
            if (CancelToken.IsCancellationRequested) Outcome = RideLegOutcome.Cancelled;
        }
        catch (OperationCanceledException)
        {
            Outcome = RideLegOutcome.Cancelled;
        }
        catch (Exception exception)
        {
            Fault = exception;
            Outcome = RideLegOutcome.Faulted;
        }
    }

    private async Task<RideLegOutcome> Follow()
    {
        var territoryId = flag.TerritoryId;
        var zoneName = TerritoryNames.Of(territoryId);
        var flat = new Vector3(flag.WorldX, float.NaN, flag.WorldZ);
        var arriving = alreadyBroughtIn || Svc.ClientState.TerritoryType != territoryId || NeedsInstanceChange();
        if (Svc.ClientState.TerritoryType != territoryId)
        {
            if (!await EnterZone(territoryId, flat, zoneName))
            {
                return Unreached(RideLegOutcome.ZoneUnreached);
            }
        }
        else if (NeedsInstanceChange() && !LifestreamIPC.Instance.CanChangeInstance())
        {
            await TeleportToNearestAetheryte(territoryId, flat, zoneName);
        }

        if (flag.NamesInstance && (!await SwitchToInstance(flag.Instance, label)
            || !RideSafety.InstanceMatches(flag.Instance, LifestreamIPC.Instance.CurrentInstance())))
        {
            return Unreached(RideLegOutcome.InstanceUnreached);
        }

        if (arriving && flag.Review is { Withdrawn: false })
            await MountOnArrival(territoryId, flag.ObservedWorldId, () => flag.Review?.Withdrawn == true);
        await WaitForNavmeshReady(NavmeshWaitMs, 6);
        if (CancelToken.IsCancellationRequested)
        {
            return RideLegOutcome.Cancelled;
        }

        if (Svc.ClientState.TerritoryType != territoryId
            || Svc.PlayerState.CurrentWorld.RowId != flag.ObservedWorldId
            || flag.Review is not { Withdrawn: false }
            || (flag.NamesInstance && !RideSafety.InstanceMatches(flag.Instance, LifestreamIPC.Instance.CurrentInstance())))
            return RideLegOutcome.Cancelled;

        var destination = SnapMarkHeight(flat) ?? flat with { Y = Svc.Objects.LocalPlayer?.Position.Y ?? 0f };
        var decision = CheckRank();
        if (!RideSafety.CanTravel(decision)) return RideLegOutcome.Cancelled;
        if (decision == RideStop.Approach)
        {
            shared = new SharedApproach(CheckRank);
            Diag($"{label}: approaching a shared spawn in {zoneName}. Checking for a local A rank en route.");
        }

        var configuration = Plugin.Instance.Configuration;
        var landing = LandingDistanceMeters(configuration);
        // Even a long early landing must keep us mounted until we can identify the mark.
        if (shared != null) landing = Math.Min(landing, RideSafety.VerifyDistance);
        if (TrainFlight.LandShort(configuration.LandBeforeFlag, FlightAccess.IsAvailableIn(territoryId),
            DistanceToFlag(destination), landing))
        {
            return await LandShortAndWalk(territoryId, destination, landing, !arriving);
        }

        return await TravelTo(territoryId, destination, ArriveWithinMeters, teleportShortcut: !arriving) ? RideLegOutcome.Arrived : Unreached(RideLegOutcome.FlagUnreached);
    }

    // Use the actual link, not a floor projection or the position at chat receipt.
    // Re-evaluate from the live position when preparation or a cast wait yields.
    internal async Task TryFlagShortcut(uint territoryId, float radius)
    {
        var point = new Vector3(flag.WorldX, 0, flag.WorldZ);
        if (Svc.ClientState.TerritoryType != territoryId || Svc.Objects.LocalPlayer is not { } player
            || !ZoneAetherytes.TryFindLanding(territoryId, point, out var landing)) return;
        var mounted = Svc.Condition[ConditionFlag.Mounted];
        var provider = TrainNavigation.Instance.Provider;
        var load = HuntLeg.LoadingSeconds(Plugin.Instance?.Controller?.SessionSnapshot?.Legs, territoryId);
        int? fare = null;
        bool Faster(float direct)
        {
            bool riding = mounted || Svc.Condition[ConditionFlag.Mounted];
            if (!RideTeleport.ShortcutWins(direct, landing.GroundMeters, landing.DetourMeters, radius, riding))
                return false;
            var travel = provider.TravelPreferences;
            if (travel.UseAetherytes == false || travel.ExcludedAetheryteIds?.Contains(landing.Aetheryte.Id) == true)
                return false;
            var p = provider.Optimization;
            if (!p.Enabled) return true;
            if (!p.IntelligentTeleport) return false;
            // A veto only. Preserve the existing distance margin, link checks and
            // exact crystal identity even when this comparison favours teleport.
            fare ??= ShortcutFare(territoryId, landing.Aetheryte.Id);
            if (fare.Value < 0 || AutoHuntSession.Gil() is not long balance) return false;
            var canFly = travel.UseFlight != false && travel.UseMount != false && provider.CanFly;
            var here = TravelPolicy.Estimate(direct - radius, riding, canFly, p);
            var via = TravelPolicy.Estimate(Math.Max(0, landing.GroundMeters - radius) + landing.DetourMeters, false, canFly, p);
            return TravelPolicy.PreferTeleport(p, here, via, load, fare.Value,
                travel.MaximumCost < 0 ? int.MaxValue : travel.MaximumCost, balance, travel.MinimumGilReserve);
        }
        bool MayCast() => !CancelToken.IsCancellationRequested && Svc.ClientState.TerritoryType == territoryId
            && Svc.PlayerState.CurrentWorld.RowId == flag.ObservedWorldId && !NeedsInstanceChange()
            && flag.Review is { Withdrawn: false } && !Svc.Condition[ConditionFlag.InCombat]
            && Svc.Objects.LocalPlayer is { IsDead: false } current && Faster(GroundDistance.Between(current.Position, point))
            && ZoneAetherytes.TryFindNearestOnGround(territoryId, landing.Aetheryte.Position, out var actual)
            && actual.Aetheryte.Id == landing.Aetheryte.Id && RideSafety.CanTravel(CheckRank());

        var distance = GroundDistance.Between(player.Position, point);
        var shortcut = Faster(distance) && MayCast();
        Diag($"{label}: {(shortcut ? "teleport shortcut" : "direct flight")}, {distance:F0}m here, {landing.CostMeters:F0}m from {landing.Aetheryte.Name} before travel overhead.");
        if (shortcut)
        {
            AutoHuntSession.TeleportAttempt();
            await TeleportToAetheryte(territoryId, landing.Aetheryte, $"{label}-shortcut", MayCast);
        }
    }

    private static unsafe int ShortcutFare(uint territory, uint crystal)
    {
        var telepo = Telepo.Instance();
        var entries = telepo == null ? null : telepo->UpdateAetheryteList();
        if (entries != null)
            foreach (ref var entry in *entries)
                if (entry.AetheryteId == crystal && entry.TerritoryId == territory && entry.SubIndex == 0
                    && entry.Plot == 0 && entry.Ward == 0 && !entry.IsSharedHouse && !entry.IsApartment
                    && entry.GilCost <= int.MaxValue) return (int)entry.GilCost;
        return -1;
    }

    // Called by the normal movement stop condition. Do not interrupt an ongoing
    // path when the A rank is already visible at the identification radius.
    internal bool HoldForIdentification(Vector3 target)
        => shared is { Confirmed: false } check && check.ShouldHold(WithinReach(target, RideSafety.VerifyDistance));

    internal async Task<bool> IdentifySharedStop()
    {
        var until = Environment.TickCount64 + RideSafety.VerifyMs;
        var zone = TerritoryNames.Of(flag.TerritoryId);
        while (!CancelToken.IsCancellationRequested)
        {
            var decision = CheckRank();
            if (decision == RideStop.FollowA)
            {
                shared = null;
                return true;
            }
            if (decision != RideStop.Approach) return false;
            if (Environment.TickCount64 >= until)
            {
                Diag($"{label}: no A rank identified near the shared pin in {zone}. Holding back for the next link.");
                return false;
            }
            Status = $"Checking the shared spawn in {zone} for an A rank";
            await NextFrame(4);
        }
        return false;
    }

    // Riders asked to come down short of a flag and walk in (Discord: "option to land and walk when nearing flag",
    // "Landing quicker?"): the pathfinder's quirks stay out of the crowd at the flag, and the character is on foot when
    // the mark is pulled, so the fight does not wait on a landing. The landing goes straight down from where the flight
    // stops, and a flag the walk cannot reach is ridden to as usual.
    private async Task<RideLegOutcome> LandShortAndWalk(uint territoryId, Vector3 destination, float landingMeters, bool shortcut)
    {
        if (!await TravelTo(territoryId, destination, landingMeters, teleportShortcut: shortcut))
        {
            return Unreached(RideLegOutcome.FlagUnreached);
        }

        if (WithinReach(destination, ArriveWithinMeters))
        {
            return RideLegOutcome.Arrived;
        }

        if (Svc.Condition[ConditionFlag.Mounted])
        {
            Diag($"{label}: {DistanceToFlag(destination):F0}m from the flag ({ConditionTag()}); landing here to walk the rest");
            await SafeDismount($"{label}-land");
            if (CancelToken.IsCancellationRequested)
            {
                return RideLegOutcome.Cancelled;
            }
        }

        if (!Svc.Condition[ConditionFlag.Mounted] && await WalkToFlag(destination))
        {
            Diag($"{label}: walked to {DistanceToFlag(destination):F0}m from the flag ({ConditionTag()})");
            return RideLegOutcome.Arrived;
        }

        if (CancelToken.IsCancellationRequested)
        {
            return RideLegOutcome.Cancelled;
        }

        Diag($"{label}: could not walk the last {DistanceToFlag(destination):F0}m to the flag ({ConditionTag()}); riding the rest");
        return await TravelTo(territoryId, destination, ArriveWithinMeters, teleportShortcut: false) ? RideLegOutcome.Arrived : Unreached(RideLegOutcome.FlagUnreached);
    }

    private async Task<bool> WalkToFlag(Vector3 destination)
    {
        var scope = $"{label}-walk";
        var budgetMs = WalkBaseMs + (int)(DistanceToFlag(destination) / WalkMinSpeedMetersPerSecond * TimeUnits.MillisecondsPerSecond);
        var walk = new MoveOp(move => move.MoveInZone(destination, MovementConfig.Default.WithTolerance(ArriveWithinMeters)
            .RecoverGround(allowFlight: false), null));
        await RunCancellable(walk, budgetMs, scope, StuckDetector.MoveStallAbort(scope));
        if (walk.Fault is { } fault)
        {
            Diag($"{scope}: faulted: {fault.Message}");
        }

        return WithinReach(destination, ArriveWithinMeters);
    }

    private static float LandingDistanceMeters(Configuration configuration)
        => Math.Clamp(configuration.LandBeforeFlagMeters, Configuration.LandBeforeFlagMetersMin, Configuration.LandBeforeFlagMetersMax);

    private static float DistanceToFlag(Vector3 destination)
        => Svc.Objects.LocalPlayer is { } player ? Vector3.Distance(player.Position, destination) : float.MaxValue;

    private async Task<bool> EnterZone(uint territoryId, Vector3 flat, string zoneName)
    {
        bool MayLeave() => !CancelToken.IsCancellationRequested && RideSafety.CanTravel(CheckRank());
        if (!MayLeave()) return false;
        if (!afterReturn && Plugin.Instance.Configuration.FlagTeleportMode == FlagTeleportMode.WaitForTeleport)
        {
            AwaitsTeleport = true;
            var waited = await WaitToBeBroughtIn(territoryId, zoneName);
            AwaitsTeleport = false;
            if (waited != TeleportWaitOutcome.TeleportItself)
            {
                return waited == TeleportWaitOutcome.BroughtIn;
            }
        }

        Diag($"{label}: in territory {Svc.ClientState.TerritoryType}, teleporting toward the flag in {zoneName}");
        var reached = false;
        await RunWithStatusPinned(
            $"Teleporting to {zoneName}",
            async () =>
            {
                if (await HumanDelay(HumanAction.Teleport, label) && MayLeave())
                {
                    // Revalidate after preparation, at the cast, on a retry and before an aethernet hop.
                    AutoHuntSession.TeleportAttempt();
                    reached = await TeleportToTerritory(territoryId, flat, $"{label}-teleport", TeleportWatchdogMs,
                        mayDepart: MayLeave);
                }
            });
        if (reached || CancelToken.IsCancellationRequested)
        {
            return reached;
        }

        Warn($"{label}: could not reach {zoneName} (still in territory {Svc.ClientState.TerritoryType})");
        return false;
    }

    // The player, a party member's teleport or another plugin brings the character in, and the ride casts its own
    // teleport only once the wait runs out; a wait set to never end gives the leg up instead. Landing at the gateway of
    // a zone owning no aetheryte also ends it, and the aethernet ride in is then all that is left.
    private async Task<TeleportWaitOutcome> WaitToBeBroughtIn(uint territoryId, string zoneName)
    {
        var configuration = Plugin.Instance.Configuration;
        var teleportsAfter = TeleportWaitSeconds(configuration) > 0;
        var limitMs = TeleportWaitLimitMs(configuration);
        var limitSeconds = limitMs / TimeUnits.MillisecondsPerSecond;
        var startedAt = Environment.TickCount64;
        var deadline = startedAt + limitMs;
        var gatewayTerritoryId = ZoneAetherytes.TryFindGateway(territoryId, out var gateway) ? gateway.TerritoryId : 0u;
        Status = Loc.T(L.Ride.WaitingForTeleport, zoneName);
        Diag(teleportsAfter
            ? $"{label}: in territory {Svc.ClientState.TerritoryType}, waiting up to {limitSeconds}s for a teleport into {zoneName} before teleporting itself"
            : $"{label}: in territory {Svc.ClientState.TerritoryType}, waiting up to {limitSeconds}s for a teleport into {zoneName}; the ride does not teleport itself");
        while (!CancelToken.IsCancellationRequested)
        {
            var here = Svc.ClientState.TerritoryType;
            if (here == territoryId)
            {
                Diag($"{label}: brought into {zoneName} {SecondsSince(startedAt)}s into the wait ({ConditionTag()}); no teleport within the zone on the way to the flag");
                return TeleportWaitOutcome.BroughtIn;
            }

            if (gatewayTerritoryId != 0 && here == gatewayTerritoryId)
            {
                Diag($"{label}: brought to {gateway.Name}, the way into {zoneName}, {SecondsSince(startedAt)}s into the wait; riding its aethernet in from there");
                return TeleportWaitOutcome.TeleportItself;
            }

            var now = Environment.TickCount64;
            if (now >= deadline && (!TeleportUnderway() || now >= deadline + TeleportUnderwayGraceMs))
            {
                if (!teleportsAfter)
                {
                    Warn($"{label}: nobody brought the character into {zoneName} within {limitSeconds}s (now in territory {here}, {ConditionTag()}); the leg is given up");
                    return TeleportWaitOutcome.GiveUp;
                }

                Diag($"{label}: no teleport into {zoneName} within {limitSeconds}s (now in territory {here}, {ConditionTag()}); teleporting itself");
                return TeleportWaitOutcome.TeleportItself;
            }

            await NextFrame(TeleportWaitPollFrames);
        }

        Diag($"{label}: the wait for a teleport into {zoneName} was cut after {SecondsSince(startedAt)}s");
        return TeleportWaitOutcome.GiveUp;
    }

    private static int TeleportWaitSeconds(Configuration configuration)
        => Math.Clamp(configuration.FlagTeleportWaitSeconds, 0, Configuration.FlagTeleportWaitSecondsMax);

    private static int TeleportWaitLimitMs(Configuration configuration)
    {
        var seconds = TeleportWaitSeconds(configuration);
        return seconds == 0 ? UnlimitedTeleportWaitMs : seconds * TimeUnits.MillisecondsPerSecond;
    }

    private static bool TeleportUnderway()
        => Svc.Condition[ConditionFlag.Casting]
        || Svc.Condition[ConditionFlag.BetweenAreas]
        || Svc.Condition[ConditionFlag.BetweenAreas51];

    private bool NeedsInstanceChange()
        => flag.NamesInstance && LifestreamIPC.Instance.CurrentInstance() != flag.Instance;

    // The instance is switched at an aetheryte, and the one nearest the flag is also the best place to start from.
    private async Task TeleportToNearestAetheryte(uint territoryId, Vector3 flat, string zoneName)
    {
        if (!ZoneAetherytes.TryFindNearest(territoryId, flat with { Y = 0f }, out var aetheryte))
        {
            Diag($"{label}: no attuned aetheryte in {zoneName} to switch instances at; walking to the nearest one instead");
            return;
        }

        Diag($"{label}: instance {flag.Instance} named while in instance {LifestreamIPC.Instance.CurrentInstance()}; teleporting to {aetheryte.Name} to switch");
        if (!await HumanDelay(HumanAction.Teleport, label))
        {
            return;
        }

        AutoHuntSession.TeleportAttempt();
        await TeleportToAetheryte(territoryId, aetheryte, $"{label}-aetheryte");
    }

    private RideLegOutcome Unreached(RideLegOutcome outcome)
        => CancelToken.IsCancellationRequested ? RideLegOutcome.Cancelled : outcome;
}
