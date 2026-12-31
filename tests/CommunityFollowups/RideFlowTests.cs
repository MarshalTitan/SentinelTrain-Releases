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

    private static Announcement Route(int id, int age, string declaration)
    {
        Assert.True(ExpansionGroups.TryParse(declaration, out var primary, out var groups));
        return Train(id, age) with
        {
            Group = primary, ListedGroups = groups,
            CombinedTrain = TrainCompletion.DeclaresMultiple(declaration)
        };
    }

    private void WaitForShadowbringers()
    {
        game.Configuration.DisableAutoJoin();
        game.Configuration.RideShadowbringers = true;
        game.TerritoryType = 130;
    }

    [Theory]
    [InlineData("Shadowbringers", true)]
    [InlineData("ShB / EW", true)]
    [InlineData("Dawntrail, Shadowbringers", true)]
    [InlineData("DT + EW + ShB", true)]
    [InlineData("ShB,Endwalker,Dawntrail", true)]
    [InlineData("Endwalker & SHB & DT", true)]
    [InlineData("EW; DT", false)]
    [InlineData("Stormblood", false)]
    [InlineData("DT", false)]
    public void StandbyMatchesAnyAnnouncedExpansionAndStartsExactlyOnce(string declaration, bool match)
    {
        WaitForShadowbringers();
        var listing = Route(1, 2, declaration) with { World = new WorldInfo(7) };
        game.Feed.Add(listing);
        Assert.Equal(match, Controller.HasTrainBeforeStandby());
        Controller.Tick(1000);
        Controller.Tick(2000);
        Assert.Equal(match ? 1 : 0, Controller.Attempts.Count);
        Assert.Equal(match, Controller.Running);
        Assert.True(game.Configuration.RideShadowbringers);
        Assert.False(game.Configuration.RideEndwalker || game.Configuration.RideDawntrail);
        Assert.Equal(match, game.Feed[0].AutoJoinRetired);
    }

    [Fact]
    public void CombinedRideSurvivesStandbyAndKeepsEveryDeclaredExpansion()
    {
        WaitForShadowbringers();
        var route = Route(2, 3, "DT, EW, ShB");
        game.Feed.Add(Route(1, 8, "ShB"));
        game.Feed.Add(route);
        game.Feed.Add(Route(3, 1, "DT, EW"));
        Controller.Settling = true;
        Controller.Tick(1000);
        Assert.Equal(route.Id, Controller.QueuedTrain?.Id);
        Assert.Empty(Controller.Attempts);
        Controller.Settling = false;
        Controller.Tick(2000);
        Assert.Equal(new[] { 2 }, Controller.Attempts);
        Assert.True(route.CombinedTrain);
        foreach (var kind in new[] { ExpansionKind.DT, ExpansionKind.EW, ExpansionKind.ShB })
            Assert.True(route.Includes(ExpansionGroups.FromExpansionKind(kind)));
        Assert.False(route.Includes(ExpansionGroup.Centurio));
        Assert.Equal(ExpectedMarks.Unknown, TrainCompletion.Target(0, route.CombinedTrain, ExpansionKind.DT, 0));
        Assert.Equal("ShB + EW + DT", route.RouteLabel);
        Assert.True(route.SameTrainAs(route with { Group = ExpansionGroup.Shadowbringers }, TimeSpan.Zero));
    }

    [Fact]
    public void OnlyExplicitGroupsCountAndExistingTravelRulesRemainInEffect()
    {
        WaitForShadowbringers();
        var route = Route(1, 2, "EW, ShB");
        var chat = "Kind: Hunt Train\nHunt: EW\n\nWe did ShB last time.";
        Assert.Equal(ExpansionSet.Endwalker, ExpansionGroups.FromHeader(chat, ExpansionGroup.Endwalker));
        Assert.Equal(ExpansionSet.None, ExpansionGroups.FromHeader(chat, ExpansionGroup.Shadowbringers));
        Assert.Equal(route.Groups, ExpansionGroups.FromHeader("Kind: Hunt Train\r\nHunt: EW, ShB\r\n\r\n", route.Group));
        Assert.False(game.Configuration.MatchesAnnouncement(route with { Kind = AnnouncementKind.SRank }));
        Assert.False(game.Configuration.MatchesAnnouncement(Train(9, 2) with { Message = "Shadowbringers" }));
        Assert.False(Route(3, 2, "ShB/Shadowbringers").CombinedTrain);
        game.Feed.Add(route);
        game.Configuration.SuspendAutoJoin = true;
        Controller.Tick(1000);
        game.Configuration.SuspendAutoJoin = false;
        game.Configuration.SnoozeUntilUtc = DateTime.UtcNow.AddMinutes(1);
        Controller.Tick(2000);
        game.Configuration.SnoozeUntilUtc = null;
        game.Feed[0] = route with { World = new WorldInfo(7, 2) };
        Controller.Tick(3000);
        Assert.Empty(Controller.Attempts);
        game.Feed[0] = route;
        Controller.Tick(4000);
        Assert.Equal(new[] { 1 }, Controller.Attempts);
    }

    [Fact]
    public void CombinedCatchUpUsesLatestDeathOnTheAnnouncedRouteOnly()
    {
        WaitForShadowbringers();
        var route = Route(1, 3, "EW, ShB");
        void Record(uint zone, ExpansionKind expansion, int age, uint world = 6)
            => game.ARanks.Kills.Record(new RideSite(world, zone, 42, 1, 1, 1), zone,
                expansion, HuntMarkRank.A, true, DateTime.UtcNow.AddSeconds(-age));
        Record(956, ExpansionKind.EW, 15);
        Assert.True(game.ARanks.TryLatest(route, DateTime.UtcNow, 0, out var first));
        Assert.Equal(956u, first.Zone);
        Record(818, ExpansionKind.ShB, 10);
        Record(1187, ExpansionKind.DT, 5);
        Record(957, ExpansionKind.EW, 2, world: 7);
        Assert.True(game.ARanks.TryLatest(route, DateTime.UtcNow, first.Sequence, out var next));
        Assert.Equal(818u, next.Zone);
        Assert.False(game.ARanks.TryLatest(route, DateTime.UtcNow, next.Sequence, out _));
    }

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

    [Theory]
    [InlineData(20f)]
    [InlineData(30f)]
    [InlineData(80f)]
    public void ShortFlagTripsTakeOffWhereAvailableWithoutChangingCombatMovement(float yards)
    {
        Assert.True(TrainFlight.PreferFlight(true, true, false, yards));
        Assert.False(TrainFlight.PreferFlight(false, true, false, yards));
        Assert.False(TrainFlight.PreferFlight(true, false, false, yards));
        Assert.False(TrainFlight.LandShort(true, true, yards, 80));
        Assert.True(TrainFlight.LandShort(true, true, 250, 40));
    }

    [Fact]
    public void LongGroundRoutesRespectTheSameFlightPreferenceAsTheInitialProbe()
    {
        Assert.False(TrainFlight.AfterGroundProbe(true, true, false, 500f));
        Assert.False(TrainFlight.AfterGroundProbe(true, true, false, null));
        Assert.True(TrainFlight.AfterGroundProbe(true, true, true, 500f));
        Assert.False(TrainFlight.AfterGroundProbe(true, true, true, 80f));
        Assert.False(TrainFlight.AfterGroundProbe(false, true, true, 500f));
        Assert.True(TrainFlight.AfterGroundProbe(true, false, false, 500f));
        Assert.True(TrainFlight.PreferFlight(true, false, true, 20f));
    }

    [Fact]
    public void OnlyTemporaryMountRestrictionsCanInterruptAPlannedWalk()
    {
        Assert.False(TrainFlight.ResumeMount(false, true, true, 30, 35));
        Assert.False(TrainFlight.ResumeMount(false, true, true, 100, 35));
        Assert.False(TrainFlight.ResumeMount(true, false, true, 100, 35));
        Assert.False(TrainFlight.ResumeMount(true, true, true, 35, 35));
        Assert.False(TrainFlight.ResumeMount(true, true, false, 100, 35));
        Assert.True(TrainFlight.ResumeMount(true, true, true, 100, 35));
    }

    [Fact]
    public void TakeoffSupportsDoubleJumpWithBoundedInputs()
    {
        Assert.False(TrainFlight.RequestJump(0, 0, true, false, changingMount: true));
        Assert.True(TrainFlight.RequestJump(0, 0, true, false));
        Assert.False(TrainFlight.RequestJump(1, 50, true, true));
        Assert.False(TrainFlight.RequestJump(1, 250, true, false));
        Assert.True(TrainFlight.RequestJump(1, 250, true, true));
        Assert.False(TrainFlight.RequestJump(2, 250, true, true));
        Assert.False(TrainFlight.RequestJump(0, 250, false, true));
    }

    [Fact]
    public async Task LateRideWaitsForGuestDataSkipsTheStartAndMountsAfterArrival()
    {
        var plan = Train(1, 8);
        game.TerritoryType = 100;
        game.Configuration.UseSonarCatchUp = false;
        var ride = new AutoRide();
        var reads = 0;
        game.ARanks.ReadGuest = () =>
        {
            if (++reads == 1) return true;
            game.ARanks.Kills.RecordMap(6, 1189, 0, 7, ExpansionKind.DT, DateTime.UtcNow.AddSeconds(-15), MapReport.Faloop);
            return false;
        };
        Assert.True(await ride.ReachStart(plan));
        Assert.Equal(new uint[] { 1189 }, ride.Visits);
        Assert.Equal(ride.Visits, ride.MountedOnArrival);
        Assert.Empty(ride.Switches);
        Assert.False(await ride.CatchUp(plan));
        Assert.Single(ride.Visits);
        ride.session.JoinedTrain = true;
        game.ARanks.ReadGuest = () => throw new InvalidOperationException("Polling during a joined ride");
        Assert.False(await ride.CatchUp(plan));
    }

    [Fact]
    public async Task LiveConductorLinkWinsWhileWaitingForTheGuestReply()
    {
        game.TerritoryType = 100;
        var ride = new AutoRide();
        game.ARanks.ReadGuest = () => { ride.hasPending = true; return true; };
        Assert.True(await ride.ReachStart(Train(1, 8)));
        Assert.Empty(ride.Visits);
        Assert.Empty(ride.MountedOnArrival);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task GuestOfflineOrDisabledKeepsTheAnnouncedStart(bool enabled)
    {
        game.Configuration.UseFaloopCatchUp = enabled;
        game.TerritoryType = 100;
        var ride = new AutoRide();
        game.ARanks.ReadGuest = () => { Assert.True(enabled); return false; };
        if (!enabled)
            game.ARanks.Kills.RecordMap(6, 1189, 0, 7, ExpansionKind.DT, DateTime.UtcNow.AddSeconds(-20), MapReport.Faloop);
        Assert.True(await ride.ReachStart(Train(1, 5) with { Instance = 2 }));
        Assert.Equal(new uint[] { 1187 }, ride.Visits);
        Assert.Equal(new[] { 2 }, ride.Switches);
        Assert.Equal(new uint[] { 1187 }, ride.MountedOnArrival);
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
