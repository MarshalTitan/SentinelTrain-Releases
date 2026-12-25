using System.Numerics;
using AutoHuntTrain.Core.Ipc;
using Dalamud.Game.ClientState.Conditions;
using ECommons.DalamudServices;

namespace Dalamud.Game.ClientState.Conditions
{
    internal enum ConditionFlag { Mounted, InFlight }
}

namespace ECommons.DalamudServices
{
    internal static class Svc
    {
        public static readonly Objects Objects = new();
        public static readonly Conditions Condition = new();
    }

    internal sealed class Objects
    {
        public Player? LocalPlayer = new();
    }

    internal sealed class Player
    {
        public Vector3 Position = Vector3.Zero;
    }

    internal sealed class Conditions
    {
        public bool Mounted;
        public bool InFlight;

        public bool this[ConditionFlag flag] => flag == ConditionFlag.Mounted ? Mounted : InFlight;
    }
}

namespace AutoHuntTrain.Core.Travel
{
    internal static class GroundDistance
    {
        public static float SquaredBetween(Vector3 from, Vector3 to) => new Vector2(from.X - to.X, from.Z - to.Z).LengthSquared();
    }
}

namespace AutoHuntTrain.Core.Ipc
{
    // A zone with a seeded floor everywhere at SeededFloorY and, when IslandRadius is above zero, an island around
    // IslandCenter at its height, seeded or not, as the floating island in The Sea of Clouds that the pathfinder never seeded.
    internal sealed class TrainNavigation
    {
        public static readonly TrainNavigation Instance = new();
        public float SeededFloorY = -93f;
        public Vector3 IslandCenter = new(0f, 17f, 0f);
        public float IslandRadius;
        public bool SeededIsland;

        public Vector3? PointOnFloor(Vector3 point, bool allowUnlandable, float halfExtent)
        {
            var onIsland = IslandRadius > 0f
                && new Vector2(point.X - IslandCenter.X, point.Z - IslandCenter.Z).Length() <= IslandRadius
                && point.Y >= IslandCenter.Y;
            if (onIsland && (allowUnlandable || SeededIsland))
            {
                return point with { Y = IslandCenter.Y };
            }

            return point.Y >= SeededFloorY ? point with { Y = SeededFloorY } : null;
        }

        public void MoveAlong(List<Vector3> waypoints, bool fly)
        {
        }

        public void Stop()
        {
        }
    }
}

namespace AutoHuntTrain.Core.Tasks
{
    internal sealed class MovementConfig
    {
        public MovementConfig WithTolerance(float tolerance) => this;
    }

    internal sealed class MoveOp(Func<MoveOp, Task> body)
    {
        public Vector3? Destination;

        public Exception? Fault => null;

        public Task Run() => body(this);

        public Task MoveInZone(Vector3 destination, MovementConfig config, Func<bool>? stopCondition)
        {
            Destination = destination;
            return Task.CompletedTask;
        }
    }

    internal static class StuckDetector
    {
        public static Func<bool> MoveStallAbort(string scope) => () => false;

        public static Func<bool> AirborneFreezeAbort(string scope) => () => false;
    }

    // Runs the production landing choice; only the flights, the descent and the log are replaced.
    public abstract partial class AutoCommon
    {
        private const uint JumpGeneralActionId = 2;
        private static readonly MovementConfig walkMovement = new();
        internal readonly CancellationTokenSource Cancellation = new();
        internal string Status = string.Empty;
        internal readonly List<Vector3> Flights = [];
        internal int LandsOnAttempt = 1;
        private int descents;

        private CancellationToken CancelToken => Cancellation.Token;

        internal Task<bool> Land(Vector3 around, float standOff, bool directOnly = false) => LandAndDismount(around, standOff, "test", directOnly);

        private async Task<bool> RunCancellable(MoveOp operation, int timeout, string scope, Func<bool> abort)
        {
            await operation.Run();
            if (operation.Destination is { } destination)
            {
                Flights.Add(destination);
            }

            return true;
        }

        internal bool Direct;
        private Task<bool> DismountViaOp(string scope, int timeout, Func<bool>? abort = null, bool floorVerified = false)
        {
            Direct = floorVerified;
            descents++;
            if (descents >= LandsOnAttempt)
            {
                Svc.Condition.Mounted = false;
                Svc.Condition.InFlight = false;
            }

            return Task.FromResult(true);
        }

        private Task DelayMs(int milliseconds) => Task.CompletedTask;

        private static void UseGeneralAction(uint action)
        {
        }

        private static float DistanceTo(Vector3 target) => Vector3.Distance(Svc.Objects.LocalPlayer?.Position ?? Vector3.Zero, target);

        private static string FormatPosition(Vector3 position) => position.ToString();

        private static string ConditionTag() => string.Empty;

        private static void Diag(string message)
        {
        }

        private static void Warn(string message)
        {
        }
    }

    internal sealed class TestRide : AutoCommon;
}
