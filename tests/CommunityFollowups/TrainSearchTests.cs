using AutoHuntTrain.Core.Marks;
using AutoHuntTrain.Core.Train;
using Xunit;

namespace CommunityFollowups.Tests;

public sealed class TrainSearchTests
{
    private static readonly DateTime Now = DateTime.UnixEpoch.AddDays(10);
    private static readonly TrainOrder Older = new(Now.AddMinutes(-12), Now.AddMinutes(-12), 1);
    private static readonly TrainOrder Newest = new(Now.AddMinutes(-3), Now.AddMinutes(-3), 2);
    private static readonly RideSite First = new(6, 1187, 10, 1, 1, 1);
    private static readonly RideSite Next = new(6, 1188, 11, 2, 1, 1);
    private readonly TrainKillLog log = new();

    private void Kill(RideSite site, uint id, int seconds, ExpansionKind expansion = ExpansionKind.DT)
        => log.Record(site, id, expansion, HuntMarkRank.A, true, Now.AddSeconds(seconds));

    private bool Find(out TrainKill result, long after = 0)
        => log.Latest(6, ExpansionKind.DT, Newest.Posted, Newest.Posted, Now, after, out result);

    [Fact]
    public void ThreeMinutePostWinsOverTwelveEvenWhenFeedSortedByDeparture()
    {
        foreach (var order in new[] { new[] { Older, Newest }, new[] { Newest, Older } })
        {
            var queue = new TrainQueue();
            TrainOrder? winner = null;
            foreach (var entry in order)
                if (queue.Consider(entry)) winner = entry;
            Assert.Equal(Newest, winner);
            Assert.True(queue.Consider(Newest));
            Assert.False(queue.Consider(Older));
        }
    }

    [Fact]
    public void LateDeliveryCannotReviveAnOlderPostAndTiesAreDeterministic()
    {
        var queue = new TrainQueue();
        Assert.True(queue.Consider(Newest));
        Assert.False(queue.Consider(Older with { Received = Now, Id = 8 }));
        Assert.True(queue.Consider(Newest with { Received = Now, Id = 9 }));
        Assert.False(queue.Consider(Newest with { Received = Now, Id = 8 }));
        Assert.False((Newest with { Posted = Now.AddDays(1), Received = Now.AddSeconds(-1) })
            .NewerThan(new TrainOrder(Now, Now, 1)));
    }

    [Theory]
    [InlineData(true, false, false, true)]
    [InlineData(false, false, false, false)]
    [InlineData(true, true, false, false)]
    [InlineData(true, false, true, false)]
    public void OnlyUncommittedAutomaticSearchIsReplaced(bool automatic, bool joined, bool pending, bool expected)
    {
        Assert.Equal(expected, Newest.CanReplace(Older, automatic, joined, pending));
        Assert.False(Older.CanReplace(Newest, automatic, joined, pending));
        Assert.False(Newest.CanReplace(Newest, automatic, joined, pending));
    }

    [Fact]
    public void ListingExpiresAtTwentyMinutesEvenWithFreshDeaths()
    {
        var start = Now.AddMinutes(-20);
        Kill(First, 1, -2);
        Assert.False(TrainOrder.Expired(start, Now.AddTicks(-1)));
        Assert.True(TrainOrder.Expired(start, Now));
        Assert.True(log.Latest(6, ExpansionKind.DT, start, start, Now.AddTicks(-1), 0, out _));
        Assert.False(log.Latest(6, ExpansionKind.DT, start, start, Now, 0, out _));
    }

    [Fact]
    public void NoKillOrOnlyOldKillsLeavesStartIntact()
    {
        Assert.False(Find(out _));
        Kill(First, 1, -181);
        Kill(Next, 2, 1);
        Assert.False(Find(out _));
        Assert.False(log.Latest(6, ExpansionKind.DT, Now.AddMinutes(1), Now.AddMinutes(1), Now, 0, out _));
    }

    [Fact]
    public void FiltersWorldExpansionAndRankBeforeSelectingLatestMap()
    {
        Kill(First, 1, -90);
        Kill(Next with { World = 7 }, 2, -80);
        Kill(Next, 3, -75, ExpansionKind.EW);
        log.Record(Next, 4, ExpansionKind.DT, HuntMarkRank.S, true, Now);
        log.Record(Next, 5, ExpansionKind.DT, HuntMarkRank.A, false, Now);
        Kill(Next with { Map = 0 }, 6, -20);
        Assert.True(Find(out var selected));
        Assert.Equal(First.Zone, selected.Zone);
        Assert.False(Find(out _, selected.Sequence));
    }

    [Fact]
    public void SubsequentReportsFollowOnlyTheNewestUnconsumedMap()
    {
        Kill(First, 1, -120);
        Assert.True(Find(out var old));
        Kill(First, 2, -90);
        Kill(Next, 3, -60);
        Kill(First, 1, -1);
        Assert.True(Find(out var current, old.Sequence));
        Assert.Equal(Next.Zone, current.Zone);
        Assert.True(current.NeedsTravel(First.Zone, 1));
        Assert.False(Find(out _, current.Sequence));
    }

    [Fact]
    public void SameZoneDoesNotRepeatTeleportOrGuessInstances()
    {
        Kill(First, 1, -110);
        Kill(First, 2, -80);
        Assert.True(Find(out var latest));
        Assert.Equal(2u, latest.Mark);
        Assert.False(latest.NeedsTravel(First.Zone, 1));
        Assert.False(latest.NeedsTravel(First.Zone, 0));
        Assert.True(latest.NeedsTravel(First.Zone, 2));
        Assert.False((latest with { Instance = 0 }).NeedsTravel(First.Zone, 2));
    }

    [Fact]
    public void DuplicateMissingInstanceDoesNotRedateKillAndRealInstancesRemainDistinct()
    {
        Kill(First, 1, -500);
        Kill(First with { Instance = 0 }, 1, -65);
        Assert.False(Find(out _));
        Kill(First with { Instance = 2 }, 1, -45);
        Assert.True(Find(out var latest));
        Assert.Equal(2, latest.Instance);
    }

    [Fact]
    public void UnspecifiedCenturioRouteOnlyUsesCenturioExpansions()
    {
        Kill(First, 1, -100, ExpansionKind.SB);
        Kill(Next, 2, -60);
        Assert.True(log.Latest(6, null, Older.Posted, Older.Posted, Now, 0, out var selected));
        Assert.Equal(ExpansionKind.SB, selected.Expansion);
        Assert.False(log.Latest(6, ExpansionKind.HW, Older.Posted, Older.Posted, Now, 0, out _));
    }
}
