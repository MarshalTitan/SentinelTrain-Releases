using AutoHuntTrain;
using AutoHuntTrain.Core;
using ECommons.DalamudServices;
using AutoHuntTrain.Core.Feed;
using AutoHuntTrain.Core.Marks;
using AutoHuntTrain.Core.Tasks;
using AutoHuntTrain.Core.Train;
using AutoHuntTrain.Core.Travel;
using Dalamud.Game.ClientState.Conditions;
using Xunit;

namespace CommunityFollowups.Tests;

// One xUnit class owns the simulated game for all the controller and travel tests.
public sealed class RideFlowTests
{
    private readonly Plugin game = new();
    public RideFlowTests() => Plugin.Instance = game;
    private AutoHuntController Controller => game.Controller;

    private static Announcement Train(int id, int minutes)
    {
        var posted = DateTime.UtcNow.AddMinutes(-minutes);
        return new Announcement(id, posted, posted, Worlds.Home, ExpansionGroup.Dawntrail,
            posted, 0, 1187, 0, null, default, "");
    }

    private void Death(uint zone, uint mark, int seconds = 1, int instance = 1, uint world = 6)
        => game.ARanks.Kills.Record(new RideSite(world, zone, 42, instance, 1, 1),
            mark, ExpansionKind.DT, HuntMarkRank.A, true, DateTime.UtcNow.AddSeconds(-seconds));

    [Fact]
    public void TransientBlocksHoldOnlyNewestAndNeverBacktrack()
    {
        game.Feed.Add(Train(1, 12));
        game.ProviderBusy = true;
        Controller.Tick(1000);
        Assert.Equal(1, Controller.QueuedTrain?.Id);
        game.Feed.Add(Train(2, 3));
        Controller.Tick(2000);
        Assert.Equal(2, Controller.QueuedTrain?.Id);
        game.ProviderBusy = false;
        var now = 2000L;
        Action<bool>[] blocks = [
            b => game.NavBusy = b, b => game.TravelBusy = b, b => game.Ready = !b,
            b => game.TravelStatusKnown = !b, b => game.ContentId = b ? 0UL : 11UL,
            b => game.InDuty = b, b => game.IsCasting = b, b => game.IsDead = b,
            b => game.Busy = b, b => game.Active = b, b => Controller.Settling = b,
            b => Controller.SpendingBreak = b, b => Controller.Running = b,
        ];
        foreach (var block in blocks)
        {
            block(true);
            Controller.Tick(now += 1000);
            Assert.Equal(2, Controller.QueuedTrain?.Id);
            block(false);
        }
        foreach (var flag in Enum.GetValues<ConditionFlag>())
        {
            game.Flag = flag;
            Controller.Tick(now += 1000);
            Assert.Equal(2, Controller.QueuedTrain?.Id);
            Assert.NotEqual(RideVerdict.Rideable, RideRules.EvaluateManual(game.Feed[1], out _));
        }
        game.Flag = null;
        Assert.Empty(Controller.Attempts);
        Controller.Tick(now += 1000);
        Assert.Equal(new[] { 2 }, Controller.Attempts);
        Controller.Running = false;
        game.Feed.RemoveAt(1);
        game.Feed.Add(Train(3, 8));
        Controller.Tick(now + 1000);
        Assert.Null(Controller.QueuedTrain);
        Assert.Single(Controller.Attempts);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void LastMomentRefusalRetriesOnlyThatTrainAfterTenSeconds(bool replace)
    {
        game.Feed.Add(Train(1, 3));
        Controller.RefuseStart = true;
        Controller.Tick(1000);
        Controller.RefuseStart = false;
        Controller.Tick(2000);
        Assert.Single(Controller.Attempts);
        if (replace) game.Feed.Add(Train(2, 1));
        Controller.Tick(3000);
        Assert.Equal(replace ? 2 : 1, Controller.Attempts.Count);
        Controller.Tick(11000);
        Assert.Equal(new[] { 1, replace ? 2 : 1 }, Controller.Attempts);
    }

    [Fact]
    public void StoppingAQueuedTrainWaitsForANewAnnouncement()
    {
        game.TravelBusy = true;
        game.Feed.Add(Train(1, 12));
        Controller.Tick(1000);
        Controller.StopByPlayer();
        game.TravelBusy = false;
        Controller.Tick(2000);
        Assert.Empty(Controller.Attempts);
        game.Feed.Add(Train(2, 3));
        Controller.Tick(3000);
        Assert.Equal(new[] { 2 }, Controller.Attempts);
    }

    [Fact]
    public void UnavailableNewerListingsDoNotOverrideTheEligibleTrain()
    {
        game.Feed.Add(Train(1, 12));
        game.Feed.Add(Train(2, 3) with { ManualOnly = true });
        game.Feed.Add(Train(3, 2) with { Group = ExpansionGroup.Endwalker });
        game.Feed.Add(Train(4, 1) with { World = new WorldInfo(7, 2) });
        game.Feed.Add(Train(5, 1) with { World = new WorldInfo(8, 2, 2) });
        game.Configuration.SnoozeUntilUtc = DateTime.UtcNow.AddMinutes(1);
        Controller.Tick(1000);
        Assert.Null(Controller.QueuedTrain);
        game.Configuration.SnoozeUntilUtc = null;
        game.Configuration.SetDataCenterAllowed("DC 1", true);
        game.Configuration.SetDataCenterAllowed("DC 2", true);
        game.Configuration.AllowCrossDataCenterRides = true;
        Controller.Tick(2000);
        Assert.Equal(new[] { 1 }, Controller.Attempts);
    }

    [Fact]
    public void OnlyUncommittedAutomaticSearchIsReplaceable()
    {
        var plan = Train(1, 12);
        game.Feed.Add(Train(2, 3));
        var ride = new AutoRide();
        ride.session.AutomaticTrain = false;
        Assert.False(ride.EndSearch(plan));
        ride.session.AutomaticTrain = true;
        ride.reviewing = true;
        Assert.False(ride.EndSearch(plan));
        ride.reviewing = false;
        ride.hasPending = true;
        Assert.False(ride.EndSearch(plan));
        ride.hasPending = false;
        game.Flag = ConditionFlag.InCombat;
        Assert.False(ride.EndSearch(plan));
        game.Flag = null;
        Assert.True(ride.EndSearch(plan));
        Assert.True(ride.session.Superseded);
        var joined = new AutoRide();
        joined.session.JoinedTrain = true;
        Assert.False(joined.EndSearch(Train(1, 21)));
        var expired = new AutoRide { reviewing = true };
        Assert.True(expired.EndSearch(Train(1, 20)));
        Assert.True(expired.session.SearchExpired);
    }

    [Fact]
    public async Task StartThenLatestMapUntilAConductorTakesOver()
    {
        var plan = Train(1, 3);
        var ride = new AutoRide();
        Death(1188, 1, seconds: 240);
        Death(1189, 2, world: 7);
        Assert.False(await ride.CatchUp(plan));
        Assert.Empty(ride.Visits);
        Death(1188, 3);
        Death(1189, 4);
        Assert.True(await ride.CatchUp(plan));
        Assert.Equal(1189u, ride.session.SonarZone);
        Assert.False(await ride.CatchUp(plan));
        Death(1190, 5);
        Assert.True(await ride.CatchUp(plan));
        Death(1191, 6);
        ride.session.JoinedTrain = true;
        Assert.False(await ride.CatchUp(plan));
        Assert.Equal(new uint[] { 1189, 1190 }, ride.Visits);
    }

    [Fact]
    public async Task RecheckAtDepartureCancelsStaleMapAndHonorsIncomingLink()
    {
        var plan = Train(1, 3);
        var ride = new AutoRide();
        Death(1188, 1);
        ride.BeforeDeparture = () => Death(1189, 2);
        ride.OnPreparation = () => Death(1190, 3);
        Assert.False(await ride.CatchUp(plan));
        Assert.Empty(ride.Visits);
        ride.BeforeDeparture = null;
        ride.OnPreparation = () => ride.hasPending = true;
        Assert.False(await ride.CatchUp(plan));
        Assert.Empty(ride.Visits);
        ride.hasPending = false;
        ride.OnPreparation = null;
        Assert.True(await ride.CatchUp(plan));
        Assert.Equal(new uint[] { 1190 }, ride.Visits);
    }

    [Fact]
    public async Task InstanceCallOverridesOldDeathsButNotTheNextMap()
    {
        var plan = Train(1, 3);
        var ride = new AutoRide { hasInstanceRequest = true };
        Death(1187, 1, seconds: 30, instance: 2);
        Assert.False(await ride.CatchUp(plan));
        ride.instanceRequestHandled = true;
        ride.session.LastInstanceCallUtc = DateTime.UtcNow.AddSeconds(-15);
        Assert.False(await ride.CatchUp(plan));
        Death(1187, 2, instance: 3);
        Assert.True(await ride.CatchUp(plan));
        Assert.Equal(new[] { 3 }, ride.Switches);
        Assert.Empty(ride.Visits);
        Death(1190, 3, instance: 3);
        Assert.True(await ride.CatchUp(plan));
        Assert.Equal(new uint[] { 1190 }, ride.Visits);
    }

    [Fact]
    public async Task DisabledWrongWorldUnsafeAndUnattunedCannotCauseLoops()
    {
        var ride = new AutoRide { Attuned = false };
        var plan = Train(1, 3);
        Death(1188, 1);
        game.Configuration.UseSonarCatchUp = false;
        Assert.False(await ride.CatchUp(plan));
        game.Configuration.UseSonarCatchUp = true;
        game.CurrentWorld = new WorldInfo(7);
        Assert.False(await ride.CatchUp(plan));
        game.CurrentWorld = Worlds.Home;
        game.Flag = ConditionFlag.InCombat;
        Assert.False(await ride.CatchUp(plan));
        game.Flag = null;
        Assert.Empty(ride.Visits);
        Assert.False(await ride.CatchUp(plan));
        Assert.False(await ride.CatchUp(plan));
        Assert.Single(ride.Visits);
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(0, true)]
    [InlineData(1, false)]
    [InlineData(1, true)]
    public async Task OnlyDepartForStartIfThereIsStillNoKill(int crystal, bool lateKill)
    {
        game.TerritoryType = 100;
        var ride = new AutoRide();
        var plan = Train(1, 3) with { AetheryteId = (uint)crystal, Instance = 2 };
        if (lateKill) ride.OnPreparation = () => Death(1189, 1);
        Assert.True(await ride.ReachStart(plan));
        Assert.Equal(new[] { lateKill ? 1189u : 1187u }, ride.Visits);
        Assert.Equal(lateKill ? 1 : 2, game.InstanceNumber);
    }

    [Fact]
    public async Task NewTrainDuringPreparationPreventsObsoleteDeparture()
    {
        var ride = new AutoRide();
        ride.OnPreparation = () => game.Feed.Add(Train(2, 3));
        Assert.False(await ride.ReachStart(Train(1, 12)));
        Assert.True(ride.session.Superseded);
        Assert.Empty(ride.Visits);
    }

    [Fact]
    public async Task ALinkDuringPreparationWinsOverTheStartAndTheKill()
    {
        var ride = new AutoRide();
        ride.OnPreparation = () => { Death(1190, 1); ride.hasPending = true; };
        Assert.True(await ride.ReachStart(Train(1, 3)));
        Assert.True(ride.hasPending);
        Assert.Empty(ride.Visits);
    }

    [Fact]
    public void HotLoadWaitsForAFrameworkTickAndCompletesLoginBeforeAutomation()
    {
        game.GuardObjectTable = true;
        var calls = new List<string>();
        using (new FrameworkUpdates(id => calls.Add($"login {id}"), () => calls.Add("tick")))
        {
            Assert.Empty(calls);
            Assert.Equal(0, game.PlayerReads);
            Svc.Framework.Tick();
            Svc.Framework.Tick();
            Assert.Equal(new[] { "login 11", "tick", "tick" }, calls);
            Assert.Equal(1, game.PlayerReads);
        }
        Svc.Framework.Tick();
        Assert.Equal(3, calls.Count);
    }

    [Fact]
    public void LoginWaitsForAllCharacterDataAndLogoutCancelsAnIncompleteLogin()
    {
        game.GuardObjectTable = true;
        game.IsLoggedIn = false;
        var characters = new List<ulong>();
        var ticks = 0;
        using var updates = new FrameworkUpdates(characters.Add, () => ticks++);
        Svc.Framework.Tick();
        game.IsLoggedIn = true;
        game.ContentId = 0;
        Svc.Framework.Tick();
        game.ContentId = 11;
        game.CurrentWorld = default;
        Svc.Framework.Tick();
        Assert.Equal(0, game.PlayerReads);
        game.CurrentWorld = Worlds.Home;
        game.PlayerReady = false;
        Svc.Framework.Tick();
        updates.Reset();
        game.IsLoggedIn = false;
        Svc.Framework.Tick();
        Assert.Empty(characters);
        Assert.Equal(0, ticks);
        game.IsLoggedIn = game.PlayerReady = true;
        game.ContentId = 22;
        Svc.Framework.Tick();
        Svc.Framework.Tick();
        updates.Reset();
        game.ContentId = 33;
        Svc.Framework.Tick();
        Assert.Equal(new ulong[] { 22, 33 }, characters);
        Assert.Equal(3, ticks);
    }

    [Fact]
    public void SavedTravelRequiresTheRightOwnerPurposeAndClock()
    {
        var trip = JourneyPlan.ToWorld("Destination", 0, 0, 0) with { CharacterId = 11 };
        var now = trip.StartedAtUtc;
        Assert.True(trip.CanResume(11, now, false));
        Assert.False(trip.CanResume(22, now, false));
        Assert.False((trip with { CharacterId = 0 }).CanResume(11, now, false));
        Assert.False(trip.CanResume(11, now.AddTicks(-1), false));
        Assert.False(trip.CanResume(11, now.AddMinutes(91), false));
        Assert.False(trip.CanResume(11, now, true));
        var ride = trip with { ForRide = true };
        Assert.False(ride.CanResume(11, now, false));
        Assert.True(ride.CanResume(11, now, true));
        Assert.False((ride with { ReturnTrip = true }).CanResume(11, now, true));
        Assert.False((trip with { World = "" }).CanResume(11, now, false));
    }

    [Fact]
    public async Task NewerSonarMapWinsWhilePreparingAnInstanceSwitch()
    {
        var plan = Train(1, 3);
        var ride = new AutoRide();
        Death(1187, 1, instance: 2);
        ride.AtCrystal = () => Death(1189, 2);
        Assert.False(await ride.CatchUp(plan));
        Assert.Empty(ride.Switches);
        Assert.Equal(0u, ride.session.SonarZone);
        ride.AtCrystal = null;
        Assert.True(await ride.CatchUp(plan));
        Assert.Equal(new uint[] { 1189 }, ride.Visits);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ConductorLinkCancelsPendingStartOrSonarInstanceChange(bool sonar)
    {
        var plan = Train(1, 3) with { Instance = 2 };
        var ride = new AutoRide();
        if (sonar) Death(1187, 1, instance: 2);
        ride.AtCrystal = () => ride.hasPending = true;
        Assert.True(await ride.ReachStart(plan));
        Assert.True(ride.hasPending);
        Assert.Empty(ride.Switches);
        Assert.Equal(1, game.InstanceNumber);
    }

    [Fact]
    public void SearchScansAreThrottled()
    {
        var ride = new AutoRide();
        Assert.True(ride.Poll(1000));
        Assert.False(ride.Poll(1499));
        Assert.True(ride.Poll(1500));
    }
}
