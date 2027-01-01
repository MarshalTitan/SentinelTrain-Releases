using ECommons.DalamudServices;
using SentinelCore.Navigation;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;

namespace AutoHuntTrain.Core.Ipc;

// One MTR caller across the rider, conductor, goto, landing and catch-up helpers.
// Cross-plugin readiness considers all movement. Route cleanup is caller-only.
internal sealed class TrainNavigation : IDisposable
{
    private const float AboveEveryTerrainY = 1024f;
    public const int WaypointsUnavailable = -1;
    public static TrainNavigation Instance { get; } = new();
    public MtrNavigation Provider { get; } = new(Svc.PluginInterface, "SentinelTrain",
        () => Svc.ClientState.TerritoryType, () => Svc.Objects.LocalPlayer?.Position, "Hunt train", priority: 60) { AllowReplay = false };
    private TrainNavigation() { }

    public bool IsReady() => Provider.IsReady && !Provider.Blocked;
    public float BuildProgress() => !Provider.IsReady && Provider.Snapshot.Building ? Provider.Progress : -1f;
    public bool IsRunning() => Provider.Owns;
    public bool IsPathfinding() => Provider.IsPathfinding;
    public bool IsBusy() => Provider.Owns;
    public bool CanFollowExactPath => Provider.Compatible && !Provider.Blocked;
    public bool? KnownReady() => Provider.Compatible ? IsReady() : null;
    public bool? KnownRunning() => KnownBusy();
    public bool? KnownBusy() => Provider.Compatible ? Provider.Busy || Provider.Blocked : null;

    public Vector3? NearestPoint(Vector3 position, float halfExtentXZ = 5f, float halfExtentY = 5f)
        => Provider.Nearest(position, halfExtentXZ, halfExtentY);
    public Vector3? NearestPointReachable(Vector3 position, float halfExtentXZ = 5f, float halfExtentY = 5f)
        => Provider.NearestReachable(position, halfExtentXZ, halfExtentY);
    public Vector3? NearestStandablePoint(Vector3 position, float halfExtentXZ = 5f, float halfExtentY = 5f)
        => NearestPointReachable(position, halfExtentXZ, halfExtentY) ?? NearestPoint(position, halfExtentXZ, halfExtentY);
    public Vector3? PointOnFloor(Vector3 point, bool allowUnlandable, float halfExtentXZ)
        => Provider.Floor(point, allowUnlandable, halfExtentXZ);
    public Vector3? HighestFloor(Vector3 point, bool allowUnlandable, float halfExtentXZ)
        => PointOnFloor(point with { Y = AboveEveryTerrainY }, allowUnlandable, halfExtentXZ);
    public Task<List<Vector3>>? Pathfind(Vector3 from, Vector3 to, bool fly, CancellationToken token)
        => IsReady() ? Provider.Calculate(from, to, fly, token) : null;

    public int NumWaypoints() => Provider.Owns ? Provider.Waypoints.Count : WaypointsUnavailable;
    public Vector3? CurrentWaypoint() => Provider.Owns && Provider.Waypoints.Count != 0 ? Provider.Waypoints[0] : null;
    public List<Vector3>? CurrentPath() => Provider.Owns ? [.. Provider.Waypoints] : null;
    public bool TryMoveAlong(List<Vector3> points) => Provider.Follow(points, false);
    public void Stop() => Provider.Stop();
    public float Tolerance() => Provider.Tolerance;
    public bool PathfindAndMoveCloseTo(Vector3 destination, bool fly, float arriveWithin,
        bool detour = false, bool allowFlight = false)
        => !fly && detour
            ? Provider.MoveCloseRecoverable(destination, false, arriveWithin, allowFlight)
            : Provider.MoveClose(destination, fly, arriveWithin);
    public void MoveAlong(List<Vector3> waypoints, bool fly) => Provider.Follow(waypoints, fly);
    public void Dispose() => Provider.Dispose();
}
