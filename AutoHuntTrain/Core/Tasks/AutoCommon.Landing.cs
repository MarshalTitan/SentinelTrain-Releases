using AutoHuntTrain.Core.Ipc;
using AutoHuntTrain.Core.Travel;
using Dalamud.Game.ClientState.Conditions;
using ECommons.DalamudServices;
using System.Numerics;
using System.Threading.Tasks;

namespace AutoHuntTrain.Core.Tasks;

public abstract partial class AutoCommon
{
    private const int MaxLandingSpots = 3;
    private const float LandingRingRadiusMeters = 6f;
    private const int LandingRingPoints = 6;
    private const int LandingCandidateCount = 1 + LandingRingPoints;
    private const float LandingFloorHalfExtentMeters = 3f;
    // Probed from well above, so the floor found is the top layer under the spot and not a cave or a tunnel below it.
    private const float LandingProbeLiftMeters = 30f;
    private const float LandingArriveMeters = 1.5f;
    private const int LandingFlightWatchdogMs = 20_000;
    private const int LandingDismountWatchdogMs = 6_000;
    private const int GroundDismountWatchdogMs = 8_000;
    private const float LandingBackOffMeters = 8f;
    private const int LandingBackOffMs = 1_500;
    private const float LandsOnTheSpot = 0f;
    // A spot more than this below the mark's floor is on another level, such as the ground under a floating island.
    private const float LandingSameFloorMeters = 3f;
    private const float LandingLowerFloorPenaltyMeters = 1000f;

    private readonly Vector3[] landingSpots = new Vector3[LandingCandidateCount];
    private readonly Vector3[] unseededLandingSpots = new Vector3[LandingCandidateCount];

    protected async Task<bool> SafeDismount(string scope)
    {
        if (!Svc.Condition[ConditionFlag.Mounted])
        {
            return true;
        }

        if (!Svc.Condition[ConditionFlag.InFlight])
        {
            return await GroundDismount(scope);
        }

        var here = Svc.Objects.LocalPlayer?.Position ?? Vector3.Zero;
        return await LandAndDismount(here, LandsOnTheSpot, scope);
    }

    // From the air, the movement library's dismount descends straight down from wherever the flight ended; over a tent,
    // a canopy or a cliff face that hovers for good or drops the character through the world. So the landing is aimed
    // at a landable floor point first, and a descent that stops moving is cut short and tried from the next spot. With
    // a stand-off the spots ring the place at that distance, nearest the character first, so a flight toward a mark
    // touches down short of it and not on top of it.
    protected async Task<bool> LandAndDismount(Vector3 around, float standOffMeters, string scope, bool directOnly = false)
    {
        if (!Svc.Condition[ConditionFlag.Mounted])
        {
            return true;
        }

        if (!Svc.Condition[ConditionFlag.InFlight])
        {
            return await GroundDismount(scope);
        }

        Status = "Landing";
        var from = Svc.Objects.LocalPlayer?.Position ?? around;
        // A short, unobstructed vertical descent onto a verified floor needs no
        // extra path request. Preserve the stand-off and never drop to a lower layer.
        if (CanDescendHere(from, around, standOffMeters))
        {
            Diag($"{scope}: descending directly onto the verified floor.");
            if (await DescendAndDismount(scope, floorVerified: true)) return true;
            if (CancelToken.IsCancellationRequested) return false;
        }
        if (directOnly) return false;
        var spots = landingSpots;
        var found = FindLandingSpots(around, standOffMeters, from, allowUnlandable: false, markFloorFirst: false, spots);
        if (found == 0)
        {
            found = FindLandingSpots(around, standOffMeters, from, allowUnlandable: true, markFloorFirst: false, spots);
        }
        else if (standOffMeters > LandsOnTheSpot && !AnyOnFloorOf(spots, found, around))
        {
            // A mark on ground the pathfinder never seeded, such as a floating island in The Sea of Clouds, has no seeded
            // floor on its own level, and the seeded floor straight below can be a hundred metres down; the island's own
            // floor wins then.
            var unseeded = FindLandingSpots(around, standOffMeters, from, allowUnlandable: true, markFloorFirst: true, unseededLandingSpots);
            if (AnyOnFloorOf(unseededLandingSpots, unseeded, around))
            {
                Diag($"{scope}: no seeded floor on the level of {FormatPosition(around)}; landing on the unseeded floor there");
                spots = unseededLandingSpots;
                found = unseeded;
            }
        }

        if (found == 0)
        {
            Diag($"{scope}: no floor to land on around {FormatPosition(around)}; descending where the flight ended");
            return await DescendAndDismount(scope);
        }

        var attempts = Math.Min(found, MaxLandingSpots);
        for (var spotIndex = 0; spotIndex < attempts; spotIndex++)
        {
            if (CancelToken.IsCancellationRequested)
            {
                return false;
            }

            var spot = spots[spotIndex];
            var legScope = $"{scope}-land#{spotIndex + 1}";
            Diag($"{legScope}: flying {DistanceTo(spot):F0}m to a landable spot at {FormatPosition(spot)}");
            var flight = new MoveOp(move => move.MoveInZone(spot, walkMovement.WithTolerance(LandingArriveMeters), null));
            await RunCancellable(flight, LandingFlightWatchdogMs, legScope, StuckDetector.MoveStallAbort(legScope));
            if (flight.Fault is { } fault)
            {
                Diag($"{legScope}: the landing flight faulted: {fault.Message}");
            }

            if (CancelToken.IsCancellationRequested) return false;
            var verified = Svc.Objects.LocalPlayer is { } arrived && DirectlyAbove(arrived.Position, spot);
            if (await DescendAndDismount(legScope, verified))
            {
                return true;
            }

            if (CancelToken.IsCancellationRequested)
            {
                return false;
            }

            await BackOffInFlight(legScope);
        }

        Warn($"{scope}: could not land near {FormatPosition(around)} after {attempts} spot(s) ({ConditionTag()})");
        return false;
    }

    private static bool DirectlyAbove(Vector3 from, Vector3 floor)
        => GroundDistance.SquaredBetween(from, floor) <= 0.75f * 0.75f
            && from.Y - floor.Y is >= -0.25f and <= 8f;

    private static bool CanDescendHere(Vector3 from, Vector3 around, float standOff)
    {
        if (LandingFloor(TrainNavigation.Instance, from, allowUnlandable: false) is not { } floor
            || !DirectlyAbove(from, floor)) return false;
        if (standOff <= LandsOnTheSpot) return GroundDistance.SquaredBetween(around, from) <= 1;
        if (MathF.Abs(floor.Y - around.Y) > LandingSameFloorMeters) return false;
        var gap = MathF.Sqrt(GroundDistance.SquaredBetween(floor, around));
        return gap >= standOff - 2f && gap <= standOff + 5f;
    }

    private async Task<bool> DescendAndDismount(string scope, bool floorVerified = false)
    {
        if (!Svc.Condition[ConditionFlag.Mounted])
        {
            return true;
        }

        if (!Svc.Condition[ConditionFlag.InFlight])
        {
            return await GroundDismount(scope);
        }

        await DismountViaOp(scope, LandingDismountWatchdogMs, StuckDetector.AirborneFreezeAbort(scope), floorVerified);
        if (!Svc.Condition[ConditionFlag.Mounted])
        {
            return true;
        }

        Diag($"{scope}: the descent did not land ({ConditionTag()})");
        CancelDescent();
        return false;
    }

    private async Task<bool> GroundDismount(string scope)
    {
        await DismountViaOp(scope, GroundDismountWatchdogMs);
        if (!Svc.Condition[ConditionFlag.Mounted])
        {
            return true;
        }

        Diag($"{scope}: still mounted after the dismount ({ConditionTag()})");
        return false;
    }

    // Pressing jump in the air ends the game's own descent, which otherwise carries on after the operation is cancelled
    // and reads as player input to the pathfinder, so every path queued meanwhile would be dropped at once.
    private void CancelDescent()
    {
        if (Svc.Condition[ConditionFlag.InFlight])
        {
            UseGeneralAction(JumpGeneralActionId);
        }
    }

    // Straight up is the one direction known to be clear, since the flight came from there.
    private async Task BackOffInFlight(string scope)
    {
        if (Svc.Objects.LocalPlayer is not { } player || !Svc.Condition[ConditionFlag.InFlight])
        {
            return;
        }

        var above = player.Position with { Y = player.Position.Y + LandingBackOffMeters };
        Diag($"{scope}: backing off {LandingBackOffMeters:F0}m upward");
        TrainNavigation.Instance.MoveAlong([above], fly: true);
        await DelayMs(LandingBackOffMs);
        TrainNavigation.Instance.Stop();
    }

    // Each candidate is snapped to the highest floor under it. Landing on the spot takes the spot itself first and then
    // a ring around it; with a stand-off the ring comes first, nearest the character, and the spot itself is the last resort.
    // With markFloorFirst, ring spots below the mark's floor sort after every spot on its level.
    private static int FindLandingSpots(Vector3 around, float standOffMeters, Vector3 from, bool allowUnlandable, bool markFloorFirst, Vector3[] spots)
    {
        var navmesh = TrainNavigation.Instance;
        var standsOff = standOffMeters > LandsOnTheSpot;
        var found = 0;
        if (!standsOff && LandingFloor(navmesh, around, allowUnlandable) is { } center)
        {
            spots[found++] = center;
        }

        var radius = standsOff ? standOffMeters : LandingRingRadiusMeters;
        for (var step = 0; step < LandingRingPoints; step++)
        {
            var angle = MathF.Tau * step / LandingRingPoints;
            var candidate = around + new Vector3(MathF.Cos(angle) * radius, 0f, MathF.Sin(angle) * radius);
            if (LandingFloor(navmesh, candidate, allowUnlandable) is { } floor)
            {
                spots[found++] = floor;
            }
        }

        if (!standsOff)
        {
            return found;
        }

        SortNearestFirst(spots, found, from, around, markFloorFirst);
        if (LandingFloor(navmesh, around, allowUnlandable) is { } lastResort)
        {
            spots[found++] = lastResort;
        }

        return found;
    }

    private static void SortNearestFirst(Vector3[] spots, int count, Vector3 from, Vector3 around, bool markFloorFirst)
    {
        for (var sortedCount = 1; sortedCount < count; sortedCount++)
        {
            var spot = spots[sortedCount];
            var order = LandingOrder(spot, from, around, markFloorFirst);
            var slot = sortedCount;
            while (slot > 0 && LandingOrder(spots[slot - 1], from, around, markFloorFirst) > order)
            {
                spots[slot] = spots[slot - 1];
                slot--;
            }

            spots[slot] = spot;
        }
    }

    private static float LandingOrder(Vector3 spot, Vector3 from, Vector3 around, bool markFloorFirst)
    {
        var order = GroundDistance.SquaredBetween(from, spot);
        return !markFloorFirst || OnFloorOf(spot, around) ? order : order + LandingLowerFloorPenaltyMeters * LandingLowerFloorPenaltyMeters;
    }

    private static bool OnFloorOf(Vector3 spot, Vector3 around) => spot.Y >= around.Y - LandingSameFloorMeters;

    private static bool AnyOnFloorOf(Vector3[] spots, int count, Vector3 around)
    {
        for (var spotIndex = 0; spotIndex < count; spotIndex++)
        {
            if (OnFloorOf(spots[spotIndex], around))
            {
                return true;
            }
        }

        return false;
    }

    private static Vector3? LandingFloor(TrainNavigation navmesh, Vector3 point, bool allowUnlandable)
        => navmesh.PointOnFloor(point with { Y = point.Y + LandingProbeLiftMeters }, allowUnlandable, LandingFloorHalfExtentMeters);
}
