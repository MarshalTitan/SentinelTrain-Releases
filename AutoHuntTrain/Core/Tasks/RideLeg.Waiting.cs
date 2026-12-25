using AutoHuntTrain.Core.Ipc;
using AutoHuntTrain.Core.Train;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Game.ClientState.Objects.Types;
using ECommons.DalamudServices;
using ECommons.GameHelpers;
using ECommons;
using FFXIVClientStructs.FFXIV.Component.GUI;
using System.Numerics;
using System.Threading.Tasks;
using System.Threading;
using CSCharacter = FFXIVClientStructs.FFXIV.Client.Game.Character.Character;
using ActionManager = FFXIVClientStructs.FFXIV.Client.Game.ActionManager;

namespace AutoHuntTrain.Core.Tasks;

internal sealed partial class RideLeg
{
    private async Task SpreadWaitingPosition()
    {
        var config = Plugin.Instance.Configuration;
        if (!config.SpreadWaitingPosition || !SafeToWait() || !NativeWorkflowPeers.Idle() || Svc.Objects.LocalPlayer is not { } player) return;
        var cid = Svc.PlayerState.ContentId; var world = Svc.PlayerState.CurrentWorld.RowId;
        var territory = Svc.ClientState.TerritoryType; var instance = LifestreamIPC.Instance.KnownCurrentInstance();
        var nav = TrainNavigation.Instance;
        if (cid == 0 || instance is null || territory != flag.TerritoryId || nav.KnownReady() != true || nav.KnownBusy() != false || !nav.CanFollowExactPath) return;
        var flat = new Vector3(flag.WorldX, player.Position.Y, flag.WorldZ);
        if (nav.NearestPoint(flat, 2, 2) is not { } goal || WaitingSpreadPolicy.Flat(goal, flat) > 2
            || MathF.Abs(goal.Y - player.Position.Y) > 1.5f || HostileNearby(goal))
        { Diag("Waiting spread: no proven same-floor waiting area clear of nearby enemies; retaining the flag approach."); return; }
        var nearby = Svc.Objects.OfType<IPlayerCharacter>()
            .Where(p => p.GameObjectId != player.GameObjectId && p.CurrentHp > 0).Select(p => p.Position).ToArray();
        var radius = Math.Clamp(config.WaitingSpreadRadiusMeters, 3, 12);
        var candidates = WaitingSpreadPolicy.Candidates(goal, nearby, cid ^ (ulong)flag.PostedAtUtc.Ticks, radius);
        var deadline = Environment.TickCount64 + 8_000;
        bool Identity() => Svc.ClientState.IsLoggedIn
            && Svc.PlayerState.ContentId == cid && Svc.PlayerState.CurrentWorld.RowId == world
            && Svc.ClientState.TerritoryType == territory && LifestreamIPC.Instance.KnownCurrentInstance() == instance;
        bool Context(bool ownMovement = false) => !CancelToken.IsCancellationRequested && SafeToWait(ownMovement) && Identity() && NativeWorkflowPeers.Idle();
        foreach (var candidate in candidates.Take(3))
        {
            if (!Context() || Environment.TickCount64 >= deadline || Svc.Objects.LocalPlayer is not { } current) return;
            if (nav.NearestPoint(candidate, 1, 1) is not { } floor
                || !WaitingSpreadPolicy.SameFloorCandidate(goal, current.Position, floor, radius) || HostileNearby(floor)) continue;
            var from = current.Position;
            using var request = CancellationTokenSource.CreateLinkedTokenSource(CancelToken);
            request.CancelAfter((int)Math.Clamp(deadline - Environment.TickCount64, 1L, 8000L));
            var query = TrainNavigation.Instance.Pathfind(from, floor, fly: false, request.Token);
            if (query is null) return;
            _ = query.ContinueWith(t => { _ = t.Exception; }, CancellationToken.None,
                TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
            while (!query.IsCompleted && Context() && Environment.TickCount64 < deadline) await NextFrame();
            if (!query.IsCompletedSuccessfully) return; // timed-out queries are read-only; never start a second one on top
            if (!WaitingSpreadPolicy.CompletePath(query.Result, from, floor)) continue;
            if (!Context() || HostileNearby(floor) || Occupied(floor) || Svc.Objects.LocalPlayer is not { } fresh
                || Vector3.Distance(fresh.Position, from) > 1.5f || nav.KnownBusy() != false) return;
            var path = query.Result.ToList();
            if (HostileOnPath(path, fresh.Position)) continue;
            var ownsPath = false;
            try
            {
                // The inspected provider consumes these exact waypoints; no second path search is performed.
                if (!Context() || nav.KnownReady() != true || nav.KnownBusy() != false || HostileOnPath(path, fresh.Position)) return;
                var sent = nav.TryMoveAlong(path);
                ownsPath = WaitingSpreadPolicy.OwnsRemainingPath(path, nav.CurrentPath());
                if (!sent || !ownsPath) return;
                Diag($"Waiting spread: following the validated complete ground polyline to {floor}, at most {radius}m from the flag.");
                var walkDeadline = Environment.TickCount64 + 12_000;
                while (nav.KnownRunning() == true && Environment.TickCount64 < walkDeadline && Context(ownMovement: true) && !Occupied(floor))
                {
                    var remaining = nav.CurrentPath();
                    if (!WaitingSpreadPolicy.OwnsRemainingPath(path, remaining)) { ownsPath = false; return; }
                    if (Svc.Objects.LocalPlayer is not { } walking || HostileOnPath(remaining!, walking.Position)) break;
                    await NextFrame();
                }
            }
            finally
            {
                // Never stop a replacement route, even after a lost MoveTo reply or a cancelled old leg.
                var stop = ownsPath && Identity() && WaitingSpreadPolicy.OwnsRemainingPath(path, nav.CurrentPath());
                ownsPath = false;
                if (stop) nav.Stop();
            }
            return;
        }
        Diag("Waiting spread: no bounded complete same-floor route was proved; retaining the existing waiting position.");
    }

    private static unsafe bool SafeToWait(bool ownMovement = false) => Svc.Objects.LocalPlayer is { IsDead: false, IsCasting: false } player
        && player.CurrentWorld.RowId == Svc.PlayerState.CurrentWorld.RowId && !GenericHelpers.IsOccupied()
        && (ownMovement || !Player.IsMoving) && ActionManager.Instance() != null && !ActionManager.Instance()->ActionQueued
        && float.IsFinite(ActionManager.Instance()->AnimationLock) && ActionManager.Instance()->AnimationLock <= 0
        && !Svc.Condition[ConditionFlag.Jumping] && !Svc.Condition[ConditionFlag.Jumping61] && !Svc.Condition[ConditionFlag.TradeOpen]
        && !new[] { "SelectYesno", "SelectOk", "InputNumeric", "InputString", "Materialize", "MaterializeDialog", "Talk", "SelectString", "Shop", "ShopExchangeCurrency", "InclusionShop" }
            .Any(name => GenericHelpers.TryGetAddonByName<AtkUnitBase>(name, out var addon) && addon->IsVisible)
        && !Svc.Condition[ConditionFlag.InCombat] && !Svc.Condition[ConditionFlag.Mounted]
        && !Svc.Condition[ConditionFlag.InFlight] && !Svc.Condition[ConditionFlag.BetweenAreas]
        && !Svc.Condition[ConditionFlag.BetweenAreas51] && !Svc.Condition[ConditionFlag.Unconscious]
        && !Svc.Condition[ConditionFlag.BoundByDuty] && !Svc.Condition[ConditionFlag.BoundByDuty56] && !Svc.Condition[ConditionFlag.BoundByDuty95];

    private static bool Occupied(Vector3 point) => Svc.Objects.LocalPlayer is not { } self || Svc.Objects.OfType<IPlayerCharacter>()
        .Any(p => p.GameObjectId != self.GameObjectId && p.CurrentHp > 0 && Vector3.Distance(p.Position, point) < 2);

    private static unsafe bool HostileNearby(Vector3 point)
    {
        foreach (var npc in Svc.Objects.OfType<IBattleNpc>())
            if (npc.Address != 0 && npc.IsTargetable && npc.CurrentHp > 0 && Vector3.Distance(point, npc.Position) - npc.HitboxRadius < 30
                && ActionManager.ClassifyTarget((CSCharacter*)npc.Address) == ActionManager.TargetCategory.Enemy) return true;
        return false;
    }

    private static unsafe bool HostileOnPath(IReadOnlyList<Vector3> path, Vector3 from)
    {
        foreach (var npc in Svc.Objects.OfType<IBattleNpc>())
        {
            if (npc.Address == 0 || !npc.IsTargetable || npc.CurrentHp == 0
                || ActionManager.ClassifyTarget((CSCharacter*)npc.Address) != ActionManager.TargetCategory.Enemy) continue;
            var previous = from;
            foreach (var point in path)
            {
                if (WaitingSpreadPolicy.SegmentDistance(npc.Position, previous, point) - npc.HitboxRadius < 30) return true;
                previous = point;
            }
        }
        return false;
    }
}
