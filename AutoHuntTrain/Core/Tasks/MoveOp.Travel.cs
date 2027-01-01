using AutoHuntTrain.Core.Ipc;
using AutoHuntTrain.Core.Game.Ops;
using AutoHuntTrain.Core.Travel;
using PlayerState = ECommons.GameHelpers.Player;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Game.ClientState.Objects.Types;
using ECommons.DalamudServices;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Control;
using System.Numerics;
using System.Threading.Tasks;
using SentinelCore.Diagnostics;

namespace AutoHuntTrain.Core.Tasks;

// Routes use MappingTheRealm and the Lifestream IPC endpoints on the framework thread.
internal sealed partial class MoveOp
{
    private const float DefaultArriveMeters = 3f;
    private const uint JumpGeneralActionId = 2;
    private const uint DismountGeneralActionId = 23;
    private const uint FlyingMountRouletteGeneralActionId = 24;
    private const int InteractAttempts = 5;
    private const float InteractionDistance = 2.5f;
    private const string TalkAddon = "Talk";

    private static TrainNavigation Navmesh => TrainNavigation.Instance;

    private static IPlayerCharacter? Player => Svc.Objects.LocalPlayer;

    private async Task Navigate(Vector3 destination, MovementConfig config, Func<bool>? stopCondition)
    {
        await WaitUntil(() => PlayerState.Available, "WaitingForPlayer");
        var tolerance = Math.Max(config.Tolerance ?? 0f, Navmesh.Tolerance());
        if (WithinRange(destination, tolerance) || stopCondition?.Invoke() == true)
        {
            return;
        }

        if (config.Movement.HasFlag(MovementOptions.Mount) || config.Movement.HasFlag(MovementOptions.Fly))
        {
            await Mount(stopCondition);
        }

        var zone = Svc.ClientState.TerritoryType;
        var meshDeadline = Environment.TickCount64 + 180_000;
        var takeOff = config.Movement.HasFlag(MovementOptions.TakeOffFirst);
        while (!Navmesh.IsReady() || Navmesh.Provider.Busy)
        {
            if (Zoning || Svc.ClientState.TerritoryType != zone || stopCondition?.Invoke() == true || !CanDepart()) return;
            Status = "MappingTheRealm · " + Navmesh.Provider.Status;
            ErrorIf(Environment.TickCount64 >= meshDeadline, Status);
            await NextFrame(takeOff && Navmesh.Provider.Optimization is { Enabled: true, ImmediateTakeoff: true } ? 1 : 6);
        }
        CancelToken.ThrowIfCancellationRequested();

        if (!CanDepart() || stopCondition?.Invoke() == true) return;

        if (takeOff && !Svc.Condition[ConditionFlag.InFlight])
        {
            await TakeOff(stopCondition);
            if (!CanDepart() || Zoning || stopCondition?.Invoke() == true || !Navmesh.IsReady()) return;
        }

        // Release this operation’s path when it finishes, faults or is cancelled.
        try
        {
            var fly = Svc.Condition[ConditionFlag.InFlight] || (!takeOff && config.Movement.HasFlag(MovementOptions.Fly) && Control.CanFly && Navmesh.Provider.CanFly);
            Plugin.Signal(SignalKind.NavigationRequested);
            ErrorIf(!Navmesh.PathfindAndMoveCloseTo(destination, fly, config.Tolerance ?? DefaultArriveMeters,
                config.Movement.HasFlag(MovementOptions.Detour), config.Movement.HasFlag(MovementOptions.ObstacleFlight)),
                $"Could not start pathfinding to {destination}");
            Status = $"Moving to {destination}";
            await NextFrame();
            await WaitWhile(
                () => (Navmesh.Provider.RecoveringObstacle || !WithinRange(destination, tolerance))
                    && stopCondition?.Invoke() != true && Navmesh.IsBusy(),
                "Navigate");
            if (stopCondition?.Invoke() == true)
            {
                // Stop through the native caller that submitted this leg.
                await StopPathfinding();
            }
        }
        finally
        {
            StopOwnedPath();
        }
    }

    private static bool WithinRange(Vector3 position, float tolerance)
        => Player is { } player && Vector3.DistanceSquared(player.Position, position) <= tolerance * tolerance;

    private static bool Zoning => Svc.Condition[ConditionFlag.BetweenAreas] || Svc.Condition[ConditionFlag.BetweenAreas51];

    private async Task TeleportToTerritory(uint territoryId, Vector3 destination, bool allowSameZoneTeleport)
    {
        if (Svc.ClientState.TerritoryType == territoryId && !allowSameZoneTeleport) return;
        if (!ZoneAetherytes.TryFindNearestOnGround(territoryId, destination, out var landing))
            throw new InvalidOperationException($"No attuned aetheryte in territory {territoryId}.");

        await StopPathfinding();
        await WaitUntil(() => !Zoning && PlayerState.Interactable && !PlayerState.IsBusy, "Waiting for teleport");
        if (!CanDepart() || (!allowSameZoneTeleport && Svc.ClientState.TerritoryType == territoryId)) return;
        Status = $"Teleporting to {landing.Aetheryte.Name}";
        Plugin.Signal(SignalKind.TeleportRequested);
        try
        {
            ErrorIf(!LifestreamIPC.Instance.Teleport(landing.Aetheryte.Id, 0), "Teleport request was rejected.");
            await WaitUntil(() => Zoning, "Waiting for teleport to begin");
            await WaitUntil(() => !Zoning && PlayerState.Interactable, "Waiting for teleport arrival");
            ErrorIf(Svc.ClientState.TerritoryType != territoryId, "Teleport arrived in a different territory.");
            Plugin.Signal(SignalKind.TeleportSucceeded);
        }
        catch
        {
            Plugin.Signal(CancelToken.IsCancellationRequested ? SignalKind.Cancelled : SignalKind.TeleportFailed);
            throw;
        }
    }

    private async Task UseAethernet(uint territoryId, Vector3 destination)
    {
        var current = Svc.ClientState.TerritoryType;
        if (Player is null || !ZoneAetherytes.TryFindEntryNode(territoryId, destination, out var target)
            || !ZoneAetherytes.TryFindBoardingNode(current, Player.Position, target.Id, out var source))
            throw new InvalidOperationException("No attuned route through this aethernet network.");
        if (source.Id == target.Id) return;
        var ipc = LifestreamIPC.Instance;
        if (ipc.ActiveAetheryte() != source.Id)
        {
            var near = Svc.Objects.FirstOrDefault(obj => obj.BaseId == source.Id
                && obj.ObjectKind == Dalamud.Game.ClientState.Objects.Enums.ObjectKind.Aetheryte);
            var position = near?.Position ?? source.Position;
            var surface = near is null ? Navmesh.NearestPointReachable(position) ?? position : position;
            await Navigate(surface, MovementConfig.Default.WithTolerance(3f + (near?.HitboxRadius ?? 0f)).RecoverGround(allowFlight: false),
                () => ipc.ActiveAetheryte() == source.Id);
        }
        if (PlayerState.Mounted) await Dismount();
        await WaitUntil(() => ipc.ActiveAetheryte() == source.Id && !ipc.IsBusy(), "Boarding the aethernet");
        if (!CanDepart() || Svc.ClientState.TerritoryType != current) return;
        ErrorIf(!ipc.RideAethernet(target.Id), $"Lifestream could not reach {target.Name}.");
        try
        {
            await NextFrame();
            await WaitUntil(() => !ipc.IsBusy() && !Zoning && Svc.ClientState.TerritoryType == territoryId
                && (current != territoryId || ipc.ActiveAetheryte() == target.Id), "Waiting for aethernet arrival");
        }
        finally
        {
            if (CancelToken.IsCancellationRequested && ipc.IsBusy()) ipc.Abort();
        }
    }

    private async Task InteractWith(IGameObject gameObject, Func<bool>? waitUntil, UiSkipOptions skip)
    {
        if (!WithinRange(gameObject.Position, gameObject.HitboxRadius + InteractionDistance))
        {
            await Navigate(gameObject.Position, MovementConfig.Default.WithTolerance(gameObject.HitboxRadius + InteractionDistance)
                .RecoverGround(allowFlight: false), () => WithinRange(gameObject.Position, gameObject.HitboxRadius + InteractionDistance));
        }

        Status = $"Interacting with {gameObject.Name}";
        await WaitWhile(() => PlayerState.IsJumping, "WaitingToInteract");
        for (var attempt = 0; attempt < InteractAttempts; attempt++)
        {
            if (gameObject.IsTargetable && NpcInteraction.Interact(gameObject) != 0)
            {
                if (waitUntil is not null)
                {
                    await WaitUntilSkipping(waitUntil, skip);
                }

                return;
            }

            await NextFrame();
        }

        Error($"Could not interact with {gameObject.Name} after {InteractAttempts} tries");
    }

    private async Task WaitUntilSkipping(Func<bool> condition, UiSkipOptions skip)
    {
        while (!condition())
        {
            CancelToken.ThrowIfCancellationRequested();
            if (skip.HasFlag(UiSkipOptions.Talk) && AddonReady(TalkAddon))
            {
                NpcInteraction.ProgressTalk();
            }

            await NextFrame();
        }
    }

    private async Task TakeOff(Func<bool>? stopCondition)
    {
        var zone = Svc.ClientState.TerritoryType;
        var deadline = Environment.TickCount64 + 2000;
        long last = 0;
        var attempts = 0;
        Status = "Taking off";
        while (Environment.TickCount64 < deadline && !Svc.Condition[ConditionFlag.InFlight])
        {
            CancelToken.ThrowIfCancellationRequested();
            if (!CanDepart() || Zoning || Svc.ClientState.TerritoryType != zone || stopCondition?.Invoke() == true
                || !PlayerState.Mounted || Svc.Condition[ConditionFlag.InCombat] || Svc.Condition[ConditionFlag.Unconscious]
                || Svc.Condition[ConditionFlag.Swimming] || Svc.Condition[ConditionFlag.Diving]) return;
            var now = Environment.TickCount64;
            var jumping = Svc.Condition[ConditionFlag.Jumping] || Svc.Condition[ConditionFlag.Jumping61];
            if (TrainFlight.RequestJump(attempts, now - last, Control.CanFly, jumping, MountTransition) && TryGeneralAction(JumpGeneralActionId))
            {
                ++attempts;
                last = now;
            }
            await NextFrame(Navmesh.Provider.Optimization is { Enabled: true, ImmediateTakeoff: true } ? 1 : 2);
        }
        if (!Svc.Condition[ConditionFlag.InFlight])
        {
            Navmesh.Provider.Report("TakeoffFailed");
            RunLog.Debug("Ride: takeoff unavailable. Using a ground route to the flag.");
        }
    }

    // The arrival and navigation tasks share one request gate. Checking for a
    // mounted acknowledgement on each frame must not issue a mount each frame.
    private static long retryMountAt;
    private static bool MountTransition => Svc.Condition[ConditionFlag.MountOrOrnamentTransition]
        || Svc.Condition[ConditionFlag.Mounting] || Svc.Condition[ConditionFlag.Mounting71];

    internal static unsafe bool TryMountOnArrival()
    {
        var prefs = Navmesh.Provider.TravelPreferences;
        var now = Environment.TickCount64;
        if (!TrainFlight.MayMount(prefs.UseMount != false, Zoning, Svc.Condition[ConditionFlag.InCombat],
            MountTransition, PlayerState.Interactable && !PlayerState.Mounted && !PlayerState.IsBusy
            && !PlayerState.IsMoving && Player is { IsCasting: false, IsDead: false }, now, retryMountAt)) return false;
        var manager = ActionManager.Instance();
        if (manager == null) return false;
        retryMountAt = now + 200;
        var state = FFXIVClientStructs.FFXIV.Client.Game.UI.PlayerState.Instance();
        var sent = prefs.UseMountRoulette != true && prefs.MountId is uint id && id > 0
            && state != null && state->IsMountUnlocked(id) && manager->GetActionStatus(ActionType.Mount, id) == 0
            ? manager->UseAction(ActionType.Mount, id)
            : prefs.UseMountRoulette != false && TryGeneralAction(FlyingMountRouletteGeneralActionId);
        if (sent) retryMountAt = now + 2000;
        return sent;
    }

    private async Task Mount(Func<bool>? stopCondition)
    {
        var prefs = Navmesh.Provider.TravelPreferences;
        if (PlayerState.Mounted || prefs.UseMount == false || (prefs.UseMountRoulette == false && !(prefs.MountId > 0))
            || (!(prefs.MountId > 0) && !CanUseGeneralAction(FlyingMountRouletteGeneralActionId))) return;
        Status = "Mounting";
        Plugin.Signal(SignalKind.MountRequested);
        var deadline = Environment.TickCount64 + 15_000;
        while (!PlayerState.Mounted)
        {
            if (Environment.TickCount64 >= deadline || !CanDepart() || Zoning)
            {
                Navmesh.Provider.Report("MountFailed");
                return;
            }
            CancelToken.ThrowIfCancellationRequested();
            if (stopCondition?.Invoke() == true || Svc.Condition[ConditionFlag.InCombat]) return;
            TryMountOnArrival();
            await NextFrame(Navmesh.Provider.Optimization is { Enabled: true, FastMounting: true } ? 1 : 6);
        }
        Plugin.Signal(SignalKind.Mounted);
    }

    private async Task Dismount(bool floorVerified = false)
    {
        if (!PlayerState.Mounted) return;
        if (!floorVerified && Svc.Condition[ConditionFlag.InFlight] && Player is { } player && Navmesh.NearestPointReachable(player.Position) is { } ground)
            await Navigate(ground, MovementConfig.Everything, null);
        Status = "Dismounting";
        var deadline = Environment.TickCount64 + 12_000;
        long retryAt = 0;
        while (PlayerState.Mounted || MountTransition)
        {
            if (Environment.TickCount64 >= deadline)
            {
                Navmesh.Provider.Report("LandingFailed");
                Error("Dismount failed. Verify the landing spot before retrying.");
            }
            CancelToken.ThrowIfCancellationRequested();
            if (!MountTransition && Environment.TickCount64 >= retryAt)
                retryAt = Environment.TickCount64 + (TryGeneralAction(DismountGeneralActionId) ? 750 : 200);
            await NextFrame(Navmesh.Provider.Optimization is { Enabled: true, FastDismount: true } ? 1 : 3);
        }
        Plugin.Signal(SignalKind.Dismounted);
    }

    private static unsafe bool CanUseGeneralAction(uint id)
    {
        var manager = ActionManager.Instance();
        return manager != null && manager->GetActionStatus(ActionType.GeneralAction, id) == 0;
    }

    private static unsafe bool TryGeneralAction(uint id)
    {
        var manager = ActionManager.Instance();
        return manager != null && manager->GetActionStatus(ActionType.GeneralAction, id) == 0
            && manager->UseAction(ActionType.GeneralAction, id);
    }

    private async Task StopPathfinding()
    {
        CancelToken.ThrowIfCancellationRequested();
        Navmesh.Stop();
        if (!Navmesh.IsPathfinding())
        {
            return;
        }

        await WaitWhile(Navmesh.IsPathfinding, "StopPathfinding");
        Navmesh.Stop();
    }

    private static void StopOwnedPath() => TrainNavigation.Instance.Stop();

    private static bool AddonReady(string addonName) => NpcInteraction.IsAddonReady(addonName);
}
