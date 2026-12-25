// The controller, feed verdicts, announcement clock, kill log and catch-up task are
// the production sources. Replace the game, IPC and travel side effects for testing.
using AutoHuntTrain;
using AutoHuntTrain.Core.Feed;
using AutoHuntTrain.Core.Ipc;
using AutoHuntTrain.Core.Marks;
using AutoHuntTrain.Core.Stats;
using AutoHuntTrain.Core.Tasks;
using AutoHuntTrain.Core.Train;
using AutoHuntTrain.Core.Travel;
using Dalamud.Game.ClientState.Conditions;
using ECommons.DalamudServices;
using System.Numerics;

namespace Dalamud.Plugin.Services { internal interface IFramework { } }

namespace Dalamud.Game.ClientState.Conditions
{
    internal enum ConditionFlag { InCombat, Unconscious, BetweenAreas, BetweenAreas51, InDutyQueue }
}

namespace ECommons.DalamudServices
{
    internal static partial class Svc
    {
        public static Plugin ClientState => Plugin.Instance;
        public static Plugin Objects => Plugin.Instance;
        public static Plugin PlayerState => Plugin.Instance;
        public static Plugin Chat => Plugin.Instance;
        public static Plugin Condition => Plugin.Instance;
    }
}

namespace AutoHuntTrain
{
    internal sealed class Plugin
    {
        public static Plugin Instance { get; set; } = new();
        public AutoHuntController Controller { get; } = new();
        public Configuration Configuration { get; } = new() { RideDawntrail = true };
        public FeedListener Feed { get; } = new();
        public ARankMonitor ARanks { get; } = new();
        public Plugin ConductorBoard => this;
        public Plugin PartyFinderListing => this;
        public bool Busy { get; set; }
        public bool Active { get; set; }
        public bool IsLoggedIn { get; set; } = true;
        public ulong ContentId { get; set; } = 11;
        public bool PlayerReady { get; set; } = true;
        public bool GuardObjectTable { get; set; }
        public int PlayerReads { get; private set; }
        public Plugin? LocalPlayer
        {
            get
            {
                if (GuardObjectTable && !Svc.Framework.InUpdate)
                    throw new InvalidOperationException("Not on main thread!");
                PlayerReads++;
                return IsLoggedIn && PlayerReady ? this : null;
            }
        }
        public bool IsCasting { get; set; }
        public bool IsDead { get; set; }
        public bool InDuty { get; set; }
        public ConditionFlag? Flag { get; set; }
        public bool this[ConditionFlag flag] => Flag == flag;
        public WorldInfo CurrentWorld { get; set; } = Worlds.Home;
        public uint TerritoryType { get; set; } = 1187;
        public int InstanceNumber { get; set; } = 1;
        public bool ProviderBusy { get; set; }
        public bool TravelBusy { get; set; }
        public bool TravelStatusKnown { get; set; } = true;
        public bool NavBusy { get; set; }
        public bool Ready { get; set; } = true;
        public void Print(string _) { }
    }
}

namespace AutoHuntTrain.Core
{
    internal static class AhtConstants { public const string LogPrefix = "[test]"; }
}
namespace AutoHuntTrain.Core.Game.Watchers
{
    internal static class DutyWatcher { public static bool InContent() => Plugin.Instance.InDuty; }
}
namespace AutoHuntTrain.Core.Marks
{
    internal static class HuntMarkRegistry { public static string NameOf(uint id) => id.ToString(); }
}
namespace AutoHuntTrain.Core.Train
{
    internal readonly record struct ConductorIdentity(bool IsSet);
}
namespace AutoHuntTrain.Core.External
{
    internal static class ExternalPlugins { public static bool AllRequiredReady() => Plugin.Instance.Ready; }
}
namespace AutoHuntTrain.Core.Travel
{
    internal readonly record struct WorldInfo(uint Id, int DataCenterId = 1, int Region = 1)
    {
        public uint RowId => Id;
        public string Name => $"World {Id}";
        public string DataCenterName => $"DC {DataCenterId}";
    }
    internal static class Worlds
    {
        internal static readonly WorldInfo Home = new(6);
        public static bool TryHome(out WorldInfo world) { world = Home; return true; }
        public static bool TryCurrent(out WorldInfo world) { world = Plugin.Instance.CurrentWorld; return world.Id != 0; }
        public static bool SameDataCenter(WorldInfo a, WorldInfo b) => a.DataCenterId == b.DataCenterId;
        public static bool SameRegion(WorldInfo a, WorldInfo b) => a.Region == b.Region;
    }
    internal static class TerritoryNames { public static string Of(uint id) => $"Territory {id}"; }
}
namespace AutoHuntTrain.Core.Ipc
{
    internal static class NativeWorkflowPeers { public static bool Idle() => !Plugin.Instance.ProviderBusy; }
    internal sealed class TrainNavigation
    {
        public static TrainNavigation Instance { get; } = new();
        public bool? KnownRunning() => Plugin.Instance.NavBusy;
        public bool IsPathfinding() => false;
    }
    internal sealed class LifestreamIPC
    {
        public static LifestreamIPC Instance { get; } = new();
        public bool IsAvailable => true;
        public bool KnownIdle() => Plugin.Instance.TravelStatusKnown && !Plugin.Instance.TravelBusy;
        public bool IsBusy() => Plugin.Instance.TravelBusy;
        public int CurrentInstance() => Plugin.Instance.InstanceNumber;
    }
}
namespace AutoHuntTrain.Core.Feed
{
    internal sealed class FeedListener : List<Announcement>
    {
        public new const int Capacity = 48;
        public int NextId => Count == 0 ? 1 : this.Max(x => x.Id) + 1;
        public void RetireListedTrains() => RemoveAll(x => x.IsTrain);
        public void RetireTrains(in Announcement selected, bool includeSelected)
        {
            for (var i = 0; i < Count; i++)
                if (this[i].IsTrain && (selected.Order.NewerThan(this[i].Order) || (includeSelected && this[i].Id == selected.Id)))
                    this[i] = this[i] with { AutoJoinRetired = true };
        }
    }

    internal sealed class ARankMonitor
    {
        public TrainKillLog Kills { get; } = new();
        public Func<bool>? ReadGuest { get; set; }
        public bool PollFaloop(in Announcement plan, DateTime now, CancellationToken cancel)
            => Plugin.Instance.Configuration.UseFaloopCatchUp && ReadGuest?.Invoke() == true;
        public bool TryLatest(Announcement plan, DateTime now, long after, out TrainKill kill)
        {
            kill = default;
            var config = Plugin.Instance.Configuration;
            return plan.IsTrain && Kills.Latest(plan, now, after, out kill,
                sonar: config.UseSonarCatchUp, faloop: config.UseFaloopCatchUp);
        }
    }
}

namespace AutoHuntTrain.Core.Tasks
{
    internal sealed partial class AutoHuntController
    {
        public bool Running { get; set; }
        public bool SpendingBreak { get; set; }
        public bool Settling { get; set; }
        public bool RefuseStart { get; set; }
        public List<int> Attempts { get; } = [];
        public void Tick(long now) => TickAutoRide(now);
        private static void Diag(string _) { }
        private void Stop() => Running = false;
        private bool StartSRank(Announcement item) => throw new InvalidOperationException("Unexpected S hunt");
        private bool StartRide(Announcement next, bool automatic)
        {
            Attempts.Add(next.Id);
            if (!automatic || RefuseStart) return false;
            RememberTaken(next.Id);
            Plugin.Instance.Feed.RetireTrains(next, true);
            return Running = true;
        }
    }

    internal enum RidePhase { CatchingUp, Journey }
    internal sealed partial class AutoRide
    {
        internal sealed class Ride
        {
            internal bool AutomaticTrain { get; set; } = true;
            internal bool JoinedTrain { get; set; }
            internal bool CompletedByStopCondition { get; set; }
            internal bool Superseded { get; set; }
            internal bool SearchExpired { get; set; }
            internal bool ArrivedAtTrain { get; set; }
            internal RideOutcome? Outcome { get; set; }
            internal long LastSonarKill { get; set; }
            internal uint SonarZone { get; set; }
            internal DateTime SonarListeningSince { get; set; }
            internal DateTime LastInstanceCallUtc { get; set; }
        }
        internal Ride session { get; } = new();
        internal bool hasPending, reviewing, hasInstanceRequest, instanceRequestHandled;
        private bool hasHeldFlag => false;
        private bool followingFlag => false;
        private bool atDetour => false;
        private bool conductorEnded => false;
        private ConductorIdentity conductor => default;
        private Announcement? announcement => null;
        private CancellationToken CancelToken => default;
        private AutoRide listener => this;
        private AutoRide progress => this;
        private long lastFlagAtMs { get; set; }
        private string Status { get; set; } = "";
        private const int ZoneTeleportWatchdogMs = 60000;
        public Action? BeforeDeparture { get; set; }
        public Action? OnPreparation { get; set; }
        public bool Attuned { get; set; } = true;
        public List<uint> Visits { get; } = [];
        public List<int> Switches { get; } = [];
        public List<uint> MountedOnArrival { get; } = [];
        private Task MountOnArrival(uint zone, uint world, Func<bool>? interrupted = null)
        {
            if (interrupted?.Invoke() != true && Svc.PlayerState.CurrentWorld.RowId == world)
                MountedOnArrival.Add(zone);
            return Task.CompletedTask;
        }
        public Task<bool> CatchUp(Announcement plan) => TryCatchUpFromSonar(plan);
        public bool EndSearch(Announcement plan) => EndSearchIfDue(plan, true);
        private bool InstanceRequestLive() => hasInstanceRequest;
        private bool HasPendingReview(ConductorIdentity _) => reviewing;
        private static void TakeGivenStart() { }
        private void SetStartTerritory(uint zone) { }
        private const string JourneyLabel = "journey";
        private const int WaitPollFrames = 10;
        private int polls;
        private Task NextFrame(int frames)
        {
            if (++polls > 10) throw new InvalidOperationException("Stalled startup");
            return Task.CompletedTask;
        }
        private void EndOnJourney(Announcement plan, string group, JourneyOutcome reason)
            => session.CompletedByStopCondition = true;
        public Task<bool> ReachStart(Announcement plan) => ReachListeningMap(plan);
        public bool Poll(long now) => SearchPollDue(now);
        private Task<bool> TravelToStartZone(Announcement plan)
            => TeleportToTerritory(plan.TerritoryId, default, JourneyLabel, 60000, 2, () => StartStillCurrent(plan));
        private Task<bool> TravelToPlannedAetheryte(uint id, string label, bool anywhereInZone, Func<bool> mayDepart)
            => TeleportToTerritory(1187, default, label, 60000, 2, mayDepart);
        private static void Diag(string _) { }
        private static void Warn(string _) { }
        private static void BeginWaiting() { }
        private void SetRidePhase(RidePhase phase) { }
        private void SetCatchUp(uint zone, int a, int b, bool listening) { }
        private Task HoldWhileTyping(string _) => Task.CompletedTask;
        private Task<bool> HumanDelayBeforeTeleport(uint zone, string label)
        {
            BeforeDeparture?.Invoke();
            return Task.FromResult(true);
        }
        private Task<bool> TeleportToTerritory(uint zone, Vector3 destination, string label, int timeout,
            int attempts, Func<bool> mayDepart)
        {
            OnPreparation?.Invoke();
            if (!mayDepart()) return Task.FromResult(false);
            if (destination != Vector3.Zero) throw new InvalidOperationException("Kill coordinates used for movement");
            Visits.Add(zone);
            if (Attuned) Svc.ClientState.TerritoryType = zone;
            return Task.FromResult(Attuned);
        }
        public Action? AtCrystal { get; set; }
        private Task<bool> SwitchToInstance(int instance, string label, Func<bool> mayDepart)
        {
            AtCrystal?.Invoke();
            if (!mayDepart()) return Task.FromResult(false);
            Switches.Add(instance);
            Plugin.Instance.InstanceNumber = instance;
            return Task.FromResult(true);
        }
    }
}
