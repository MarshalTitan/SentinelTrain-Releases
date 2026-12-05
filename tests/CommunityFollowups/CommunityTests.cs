using AutoHuntTrain.Core.Marks;
using AutoHuntTrain.Core.Train;
using Xunit;

public class CommunityTests
{
    [Theory]
    [InlineData("Instance: 2", 2)] [InlineData("INSTANCE [2]", 2)]
    [InlineData("INSTANCE [12]", 0)] [InlineData("Instance: 0", 0)]
    [InlineData(" INSTANCE ALERT!!   INSTANCE  - Remember to swap instances! ", 2)]
    [InlineData(" INSTANCE ALERT!!   INSTANCE  - Remember to swap instances! ", 1)]
    [InlineData("   ", 2)]
    [InlineData("   ", 1)]
    [InlineData("Yesterday we went to instance 2 and then came back", 0)]
    [InlineData("move 2 min", 0)] [InlineData("instead of 2", 0)]
    public void ReportedMacrosAndNegativeChatter(string line, int expected)
        => Assert.Equal(expected, InstanceHints.ParseStandalone(line));

    [Fact] public void ExplicitPunctuatedCallOverridesLinkedInstance()
    {
        var hint = InstanceHints.Parse("Heritage Found (16, 24) Instance: [2]");
        Assert.Equal(2, hint.Number); Assert.Equal(1, hint.Linked);
    }

    [Theory]
    [InlineData("ShB/EW", true)] [InlineData("Endwalker + Dawntrail", true)]
    [InlineData("ARR/HW/SB", true)] [InlineData("ShB/Shadowbringers", false)]
    [InlineData("EW", false)] [InlineData("something about EW and DT", false)]
    public void OnlyKnownExplicitExpansionListsDeclareCombined(string declaration, bool expected)
        => Assert.Equal(expected, TrainCompletion.DeclaresMultiple(declaration));

    [Fact] public void CombinedTrainNeverStopsAtFirstExpansionsTwelveUnlessExplicitlyAuthorized()
    {
        Assert.Equal(0, TrainCompletion.Target(0, true, ExpansionKind.ShB, 0));
        Assert.Equal(24, TrainCompletion.Target(24, true, ExpansionKind.ShB, 3));
        Assert.Equal(12, TrainCompletion.Target(0, false, ExpansionKind.ShB, 0));
        Assert.Equal(18, TrainCompletion.Target(0, false, ExpansionKind.ShB, 3));
        Assert.Equal(0, TrainCompletion.Target(201, true, ExpansionKind.ShB, 0));
    }

    [Fact] public void OwnDepartureReopensAndCooldownRetainsLaterDeparture()
    {
        var state = new RecruitmentWindow();
        Assert.False(state.Observe(10, 8, true, true, false, 0));
        Assert.True(state.Observe(10, 7, true, false, false, 1));
        Assert.False(state.Observe(10, 6, true, false, false, 100));
        Assert.True(state.Pending);
        Assert.True(state.Observe(10, 6, true, false, false, 60_001));
        Assert.Equal(2, state.Attempts);
    }

    [Fact] public void ReplacementPartyPermanentlyRevokesOwnership()
    {
        var state = new RecruitmentWindow();
        state.Observe(10, 8, true, true, false, 0);
        Assert.False(state.Observe(11, 7, true, false, false, 1));
        Assert.True(state.Invalidated);
        Assert.False(state.Observe(10, 6, true, false, false, 100_000));
    }

    [Fact] public void UnqualifiedOrFullOrBusyPartyCannotSpendRetry()
    {
        var state = new RecruitmentWindow();
        state.Observe(10, 8, true, true, false, 0);
        Assert.False(state.Observe(10, 7, false, false, false, 1));
        Assert.False(state.Observe(10, 7, true, false, true, 1));
        Assert.Equal(0, state.Attempts);
        Assert.True(state.Observe(10, 7, true, false, false, 2));
        Assert.False(state.Observe(10, 8, true, false, false, 90_000));
        Assert.False(state.Pending);
    }

    [Fact] public void ThreeReopensAreAHardPerRunBudget()
    {
        var state = new RecruitmentWindow();
        for (var i = 0; i < 5; i++)
        {
            state.Observe(10, 8, true, true, false, i * 60_001L);
            Assert.Equal(i < 3, state.Observe(10, 7, true, false, false, i * 60_001L + 1));
        }
        Assert.Equal(3, state.Attempts);
    }

    [Fact] public void TagDispatchSurvivesPauseAndSeparatesWorldAndTerritory()
    {
        var ledger = new TagDispatchLedger();
        var target = new TagTarget(1, 2, 3);
        Assert.True(ledger.CanSend(target));
        ledger.Record(target);
        Assert.True(ledger.WasSent(target));
        Assert.False(ledger.CanSend(target));
        Assert.True(ledger.CanSend(target with { World = 2 }));
        Assert.True(ledger.CanSend(target with { Territory = 3 }));
        Assert.False(ledger.CanSend(target with { Entity = 0 }));
    }

    [Fact] public void FullTagLedgerRefusesNewDispatchInsteadOfEvictingPriorAuthorization()
    {
        var ledger = new TagDispatchLedger();
        for (ulong i = 1; i <= 1024; i++) ledger.Record(new(1, 2, i));
        Assert.False(ledger.CanSend(new(1, 2, 1025)));
        Assert.True(ledger.WasSent(new(1, 2, 1)));
    }

    [Theory]
    [InlineData(-1, 120, false)] [InlineData(0, 120, true)] [InlineData(120, 120, true)]
    [InlineData(121, 120, false)] [InlineData(301, 9999, false)] [InlineData(16, -1, false)]
    public void SReportAgeIsFiniteAndNeverAcceptsFutureReports(int age, int maximum, bool expected)
    {
        var posted = DateTime.UtcNow;
        Assert.Equal(expected, SReportWindow.IsFresh(posted, posted.AddSeconds(age), maximum));
    }
}
