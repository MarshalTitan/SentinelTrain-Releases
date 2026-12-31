using AutoHuntTrain.Core.Feed;
using AutoHuntTrain.Core.Stats;
using AutoHuntTrain.Core.Tasks;
using AutoHuntTrain.Core.Marks;
using AutoHuntTrain.Core.Train;
using Xunit;

namespace CommunityFollowups.Tests;

public sealed class RideTeleportTests
{
    private static readonly DateTime Now = DateTime.UnixEpoch.AddDays(5);
    private static readonly RideSpeaker Lead = new("Train Lead", 5, 6);
    private static readonly RideSpeaker One = new("First Rider", 7, 6);
    private static readonly RideSpeaker Two = new("Second Rider", 7, 6);
    private static readonly RideSite Pin = new(6, 1192, 42, 0, -866.5f, 368);
    private static readonly Announcement Plan = new(1, Now, Now, default, ExpansionGroup.Dawntrail,
        Now, 0, 1187, 0, null, default, "");

    [Theory]
    [InlineData(100, 300, 0, 15, false, false)]
    [InlineData(100, 100, 0, 15, true, false)]
    [InlineData(490, 190, 0, 15, false, false)]
    [InlineData(490, 150, 0, 15, true, false)]
    [InlineData(490, 150, 0, 15, false, true)]
    [InlineData(690, 120, 250, 15, true, false)]
    [InlineData(390, 5, 0, 70, true, false)]
    [InlineData(1050, 120, 100, 70, true, true)]
    [InlineData(float.PositiveInfinity, 50, 0, 15, false, false)]
    [InlineData(700, float.NaN, 0, 15, false, false)]
    public void CompareTheWholeTripToTheArrivalRadius(float direct, float via, float climb,
        float radius, bool mounted, bool shortcut)
        => Assert.Equal(shortcut, RideTeleport.ShortcutWins(direct, via, climb, radius, mounted));

    [Fact]
    public void LoadingBudgetUsesOnlySuccessfulComparableTeleports()
    {
        static HuntLeg Sample(int ms) => new() { Territory = 6, EndUtc = Now, Credited = true,
            LoadMs = ms, TravelMs = ms + 500, Teleports = 1 };
        var other = Sample(40000);
        other.Territory = 7;
        var visit = Sample(30000);
        visit.VisitMs = 500;
        var dead = Sample(12000);
        dead.Deaths = 1;
        var current = Sample(24000);
        current.EndUtc = null;
        var aborted = Sample(35000);
        aborted.Credited = false;
        HuntLeg[] prior = [Sample(2000), Sample(5000), Sample(25000), visit, dead, other, current, aborted];
        Assert.Equal(5d, HuntLeg.LoadingSeconds(prior, 6));
        Assert.Equal(10d, HuntLeg.LoadingSeconds(prior, 7));
        Assert.Equal(10d, HuntLeg.LoadingSeconds(null, 6));
    }

    [Fact]
    public void EarlyPollingNeverShortensTheRequestGate()
    {
        Assert.True(TrainFlight.MayMount(true, false, false, false, true, 100, 100));
        Assert.False(TrainFlight.MayMount(true, false, false, false, true, 99, 100));
        Assert.False(TrainFlight.MayMount(false, false, false, false, true, 100, 100));
        Assert.False(TrainFlight.MayMount(true, true, false, false, true, 100, 100));
        Assert.False(TrainFlight.MayMount(true, false, true, false, true, 100, 100));
        Assert.False(TrainFlight.MayMount(true, false, false, true, true, 100, 100));
        Assert.False(TrainFlight.MayMount(true, false, false, false, false, 100, 100));
    }

    [Fact]
    public void MovingDuringPreparationCanCancelAShortcut()
    {
        Assert.True(RideTeleport.ShortcutWins(810, 240, 0, 15, true));
        Assert.False(RideTeleport.ShortcutWins(500, 240, 0, 15, true));
        Assert.False(RideTeleport.ShortcutWins(180, 240, 0, 15, true));
    }

    [Fact]
    public void OnlyChangingMapsRequiresTheWholeCorrectionWindow()
    {
        Assert.True(RideTeleport.Ready(1192, 1192, Now, Now));
        Assert.False(RideTeleport.Ready(1191, 1192, Now, Now));
        Assert.False(RideTeleport.Ready(1191, 1192, Now, Now.AddMilliseconds(2999)));
        Assert.True(RideTeleport.Ready(1191, 1192, Now, Now.AddSeconds(3)));
        Assert.True(RideTeleport.Ready(1191, 1192, Now, Now.AddSeconds(15)));
        Assert.False(RideTeleport.Ready(0, 1192, Now, Now.AddSeconds(5)));
        Assert.False(RideTeleport.Ready(1192, 1192, Now, Now.AddMilliseconds(-1)));
    }

    [Fact]
    public void AValidSpawnInAnotherExpansionCannotRedirectTheTrain()
    {
        Assert.NotNull(RideTeleport.BlockReason(Plan, ExpansionKind.EW, RideStop.FollowA, false));
        Assert.NotNull(RideTeleport.BlockReason(Plan, null, RideStop.FollowA, false));
        Assert.NotNull(RideTeleport.BlockReason(Plan, ExpansionKind.DT, RideStop.CrystalOnly, false));
        Assert.NotNull(RideTeleport.BlockReason(null, ExpansionKind.DT, RideStop.CrystalOnly, false));
        Assert.NotNull(RideTeleport.BlockReason(null, ExpansionKind.DT, RideStop.Approach, true));
        Assert.Null(RideTeleport.BlockReason(null, ExpansionKind.DT, RideStop.Approach, false));
        var doubleRide = Plan with { ListedGroups = ExpansionSet.Shadowbringers };
        Assert.Null(RideTeleport.BlockReason(doubleRide, ExpansionKind.ShB, RideStop.FollowA, false));
        Assert.NotNull(RideTeleport.BlockReason(doubleRide, ExpansionKind.EW, RideStop.FollowA, false));
        var triple = doubleRide with { ListedGroups = ExpansionSet.Shadowbringers | ExpansionSet.Endwalker };
        foreach (var expansion in new[] { ExpansionKind.DT, ExpansionKind.EW, ExpansionKind.ShB })
            Assert.Null(RideTeleport.BlockReason(triple, expansion, RideStop.Approach, false));
        Assert.NotNull(RideTeleport.BlockReason(triple, ExpansionKind.SB, RideStop.FollowA, false));
    }

    [Theory]
    [InlineData("Do NOT take that teleport")]
    [InlineData("Don't click this flag")]
    [InlineData("Wrong zone!")]
    [InlineData("Bot check")]
    [InlineData("Bots only")]
    [InlineData("Real players stay here")]
    [InlineData("That was a trap")]
    [InlineData("Cancel your teleports")]
    [InlineData("That isn't the next map")]
    [InlineData("This pin is for auto players")]
    public void WarningOnOrAfterTheCallCancelsEvenAnExplicitNextMark(string text)
    {
        var direct = new RideCalls().Link(Lead, Now, text, Pin);
        Assert.True(direct.Withdrawn);
        var calls = new RideCalls();
        var pin = calls.Link(Lead, Now, "Next Mark", Pin);
        var copy = calls.Link(Lead, Now.AddMilliseconds(400), "", Pin);
        Assert.Same(pin, copy);
        Assert.True(calls.Speak(Lead, Now.AddMilliseconds(2700), text));
        Assert.Equal(RideStop.Reject, pin.Decide(Pin, RankSignal.A, true, true, true));
        var corrected = calls.Link(Lead, Now.AddSeconds(3), "Next Mark", Pin with { Zone = 1191 });
        Assert.False(corrected.Withdrawn);
    }

    [Theory]
    [InlineData("The next link is for bots")]
    [InlineData("Let's trick the bots")]
    [InlineData("Don't take the next teleport")]
    [InlineData("Next flag will bait the bots")]
    [InlineData("Bot check incoming")]
    [InlineData("Skip my next flag")]
    [InlineData("Don't go to the next link")]
    [InlineData("Hold the next teleport")]
    [InlineData("The next link is a detour")]
    [InlineData("Next flag will be off-route")]
    [InlineData("Detour incoming")]
    [InlineData("Next link is not our train stop")]
    public void WarningBeforeTheNextPinConsumesOnlyTheBaitAndItsCopies(string text)
    {
        var calls = new RideCalls();
        var good = calls.Link(Lead, Now, "Next mark", Pin);
        Assert.True(calls.Speak(Lead, Now.AddSeconds(1), text));
        Assert.False(good.Withdrawn);
        var bait = Pin with { Zone = 1191 };
        Assert.False(calls.Link(One, Now.AddSeconds(1), "", bait).Withdrawn);
        Assert.True(calls.Link(Lead, Now.AddSeconds(2), "", bait).Withdrawn);
        Assert.True(calls.Link(Lead, Now.AddSeconds(3), "", bait).Withdrawn);
        Assert.False(calls.Link(Lead, Now.AddSeconds(4), "", Pin).Withdrawn);
    }

    [Theory]
    [InlineData("Hold pulls please")]
    [InlineData("Please do not pull early")]
    [InlineData("The train is headed to Living Memory")]
    [InlineData("Next mark!")]
    [InlineData("The next link is our train stop")]
    [InlineData("Hold pulls at the next flag")]
    [InlineData("There are lots of bots on this server")]
    public void NormalDirectionsDoNotBlockABarePin(string text)
    {
        var pin = new RideCalls().Link(Lead, Now, text, Pin);
        Assert.False(pin.Withdrawn);
        Assert.True(RideSafety.CanTravel(pin.Decide(Pin, RankSignal.None, true, true)));
        Assert.Null(RideTeleport.BlockReason(Plan, ExpansionKind.DT, RideStop.Approach, false));
    }

    [Fact]
    public void DetourOnThePinDoesNotAlsoSkipTheNextRealStop()
    {
        var calls = new RideCalls();
        Assert.True(calls.Link(Lead, Now, "Next link is a detour", Pin).Withdrawn);
        var next = calls.Link(Lead, Now.AddSeconds(1), "Next mark", Pin with { Zone = 1191 });
        Assert.False(next.Withdrawn);
        Assert.Equal(RankSignal.None, next.Signal);
    }

    [Theory]
    [InlineData("This is not part of the train")]
    [InlineData("Unrelated link")]
    [InlineData("Boss FATE up")]
    [InlineData("B-rank here")]
    [InlineData("Treasure map here")]
    public void UnrelatedLinkCannotRideOnTopOfAValidSpawn(string text)
    {
        var pin = new RideCalls().Link(Lead, Now, text, Pin);
        Assert.Equal(RideStop.Reject, pin.Decide(Pin, RankSignal.A, true, true, true));
    }

    [Fact]
    public void AWarningDuringTeleportPreparationStillRetractsThePendingDestination()
    {
        var calls = new RideCalls();
        var stop = calls.Link(Lead, Now, "Next Mark", Pin);
        Assert.True(RideTeleport.Ready(1191, 1192, Now, Now.AddSeconds(3)));
        Assert.True(RideSafety.CanTravel(stop.Decide(Pin, RankSignal.None, true, true, true)));
        Assert.True(calls.Speak(Lead, Now.AddSeconds(5), "This flag was for the bots"));
        Assert.Equal(RideStop.Reject, stop.Decide(Pin, RankSignal.A, true, true, true));
        Assert.False(calls.Link(Lead, Now.AddSeconds(6), "", Pin with { Zone = 1191 }).Withdrawn);
    }

    [Fact]
    public void IndependentLocalWarningsVetoOnlyTheSpecificLink()
    {
        var warnings = new TransferWarnings();
        bool Report(RideSpeaker speaker, string message = "Wrong zone!", uint origin = 1191, int ms = 1500)
            => warnings.Report(Lead, speaker, 1191, origin, 1192, Now, Now.AddMilliseconds(ms), message);
        Assert.False(Report(One));
        Assert.False(Report(One with { Name = "FIRST RIDER" }));
        Assert.False(Report(Two with { World = 1 }));
        Assert.False(Report(Two with { Home = 0 }));
        Assert.False(Report(Lead));
        Assert.False(Report(Two, "Wrong zone?"));
        Assert.False(Report(Two, "The next link is for bots"));
        Assert.False(Report(Two, "Choo choo!"));
        Assert.False(Report(Two, origin: 1189));
        Assert.False(Report(Two, ms: -1));
        Assert.False(Report(Two, ms: 3001));
        Assert.False(warnings.Disputed);
        Assert.True(Report(Two, "That link is bait"));
        Assert.True(warnings.Disputed);
        Assert.NotNull(RideTeleport.BlockReason(Plan, ExpansionKind.DT, RideStop.FollowA, warnings.Disputed));
        var next = new RideCalls().Link(Lead, Now.AddSeconds(4), "", Pin);
        Assert.False(next.Warnings.Disputed);
        Assert.False(next.Warnings.Report(Lead, One, 1192, 1192, 1192, Now, Now.AddSeconds(1), "Wrong zone!"));
    }
}
