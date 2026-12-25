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
            await Mount();
        }

        var zone = Svc.ClientState.TerritoryType;
        var meshDeadline = Environment.TickCount64 + 180_000;
        while (!Navmesh.IsReady() || Navmesh.Provider.Busy)
        {
            if (Zoning || Svc.ClientState.TerritoryType != zone || stopCondition?.Invoke() == true || !CanDepart()) return;
            Status = "MappingTheRealm · " + Navmesh.Provider.Status;
            ErrorIf(Environment.TickCount64 >= meshDeadline, Status);
            await NextFrame(6);
        }
        CancelToken.ThrowIfCancellationRequested();

        if (!CanDepart() || stopCondition?.Invoke() == true) return;

        var takeOff = config.Movement.HasFlag(MovementOptions.TakeOffFirst);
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
            ErrorIf(!Navmesh.PathfindAndMoveCloseTo(destination, fly, config.Tolerance ?? DefaultArriveMeters), $"Could not start pathfinding to {destination}");
            Status = $"Moving to {destination}";
            await NextFrame();
            await WaitWhile(
                () => !WithinRange(destination, tolerance) && stopCondition?.Invoke() != true && Navmesh.IsBusy(),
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
            await Navigate(surface, MovementConfig.Default.WithTolerance(3f + (near?.HitboxRadius ?? 0f)),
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
            await Navigate(gameObject.Position, MovementConfig.Default.WithTolerance(gameObject.HitboxRadius + InteractionDistance), () => WithinRange(gameObject.Position, gameObject.HitboxRadius + InteractionDistance));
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
            if (TrainFlight.RequestJump(attempts, now - last, Control.CanFly, jumping) && TryGeneralAction(JumpGeneralActionId))
            {
                ++attempts;
                last = now;
            }
            await NextFrame(2);
        }
        if (!Svc.Condition[ConditionFlag.InFlight])
        {
            Navmesh.Provider.Report("TakeoffFailed");
            RunLog.Debug("Ride: takeoff unavailable. Using a ground route to the flag.");
        }
    }

    internal static bool TryMountOnArrival()
        => !Zoning && PlayerState.Interactable && !PlayerState.Mounted && !PlayerState.IsBusy
            && !PlayerState.IsMoving && Player is { IsCasting: false, IsDead: false }
            && TryGeneralAction(FlyingMountRouletteGeneralActionId);

    private async Task Mount()
    {
        if (PlayerState.Mounted || !CanUseGeneralAction(FlyingMountRouletteGeneralActionId)) return;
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
            if (!PlayerState.IsBusy) TryGeneralAction(FlyingMountRouletteGeneralActionId);
            await NextFrame(6);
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
        while (PlayerState.Mounted)
        {
            if (Environment.TickCount64 >= deadline)
            {
                Navmesh.Provider.Report("LandingFailed");
                Error("Dismount failed. Verify the landing spot before retrying.");
            }
            CancelToken.ThrowIfCancellationRequested();
            TryGeneralAction(DismountGeneralActionId);
            await NextFrame(3);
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
