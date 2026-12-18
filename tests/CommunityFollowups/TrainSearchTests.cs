using System.Text.Json;
using AutoHuntTrain.Core.Feed;
using AutoHuntTrain.Core.Travel;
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
    public void AnUnnamedLivingMemoryPinNeedsBothRecentResetsToVetoTravel()
    {
        var site = new RideSite(6, 1192, 42, 0, -866.5f, 368);
        HuntMark[] marks = [new(1, HuntMarkRank.A, 1192, ExpansionKind.DT),
            new(2, HuntMarkRank.A, 1192, ExpansionKind.DT), new(3, HuntMarkRank.S, 1192, ExpansionKind.DT),
            new(4, HuntMarkRank.A, 1187, ExpansionKind.DT)];
        Assert.False(log.RecentlyReset(site, 0, Now, marks));
        log.RecordMap(6, 1192, 0, 2, ExpansionKind.DT, Now.AddSeconds(-90), MapReport.Faloop);
        Assert.True(log.RecentlyReset(site, 2, Now, marks));
        Assert.False(log.RecentlyReset(site, 1, Now, marks));
        Assert.False(log.RecentlyReset(site, 0, Now, marks));
        Assert.False(log.RecentlyReset(site, 2, Now.AddMinutes(-2), marks));
        Assert.False(log.RecentlyReset(site with { Instance = 1 }, 2, Now, marks));
        Assert.False(log.RecentlyReset(site with { World = 7 }, 2, Now, marks));
        Assert.False(log.RecentlyReset(site with { Zone = 1187 }, 2, Now, marks));
        log.RecordMap(6, 1192, 0, 1, ExpansionKind.DT, Now.AddSeconds(-20), MapReport.Sonar);
        Assert.False(log.RecentlyReset(site, 0, Now, marks));
        log.RecordMap(6, 1192, 0, 1, ExpansionKind.DT, Now.AddSeconds(-5), MapReport.Faloop);
        Assert.True(log.RecentlyReset(site, 0, Now, marks));
        Assert.False(log.RecentlyReset(site, 0, Now.AddMinutes(3), marks));
        Assert.False(log.RecentlyReset(site, 0, Now, []));
        Assert.False(log.RecentlyReset(site, 3, Now, marks));
    }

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
    public void GuestWindowsMatchTheWorldAndGameNamesAndUseOnlyCurrentUtcResets()
    {
        using var json = JsonDocument.Parse("""
            {"data":{"status":{"windows":[
              {"worldId2":"cuchulainn","mobId2":"cats_eye","num":1,"startedAt":"2026-12-17T19:29:22Z"},
              {"worldId2":"cuchulainn","mobId2":"sally_the_sweeper","num":1,"startedAt":"2026-12-17T19:27:37Z"},
              {"worldId2":"cuchulainn","mobId2":"arch_eta","startedAt":"2026-12-17T19:29:40Z"},
              {"worldId2":"cuchulainn","mobId2":"yilan","startedAt":"2026-12-17T19:29:49Z"},
              {"worldId2":"cuchulainn","mobId2":"unknown","startedAt":"2026-12-17T19:29:52Z"},
              {"worldId2":"other","mobId2":"queen_hawk","startedAt":"2026-12-17T19:29:54Z"},
              {"worldId2":"cuchulainn","mobId2":"queen_hawk","startedAt":"2026-12-17T19:12:33Z"},
              {"worldId2":"cuchulainn","mobId2":"queen_hawk","startedAt":"2026-12-17T19:31:33Z"},
              {"worldId2":"cuchulainn","mobId2":"queen_hawk","prevStartedAt":"2026-12-17T19:29:55Z"},
              {"worldId2":"cuchulainn","mobId2":"queen_hawk","zoneInstance":14,"startedAt":"2026-12-17T19:29:56Z"},
              {"worldId2":"cuchulainn","mobId2":"queen_hawk","startedAt":"invalid"},
              null
            ]}}}
            """);
        var now = new DateTime(2026, 12, 17, 19, 30, 0, DateTimeKind.Utc);
        var rows = FaloopWindows.Read(json.RootElement, "Cuchulainn", now);
        Assert.Equal(5, rows.Count);
        var marks = new Dictionary<string, HuntMark>
        {
            [FaloopWindows.Key("Cat's Eye")] = new(1, HuntMarkRank.A, 1192, ExpansionKind.DT),
            [FaloopWindows.Key("Sally the Sweeper")] = new(2, HuntMarkRank.A, 1192, ExpansionKind.DT),
            [FaloopWindows.Key("Arch Eta")] = new(3, HuntMarkRank.S, 1192, ExpansionKind.DT),
            [FaloopWindows.Key("Yilan")] = new(4, HuntMarkRank.A, 957, ExpansionKind.EW)
        };
        var start = now.AddMinutes(-18);
        var plan = new Announcement(1, start, start, new WorldInfo(6), ExpansionGroup.Dawntrail, start, 0, 1187, 0, null, default, "");
        Assert.True(FaloopWindows.Import(rows, marks, plan, log));
        Assert.False(FaloopWindows.Import(rows, marks, plan, log));
        Assert.True(log.Latest(plan, now, 0, out var report, sonar: false));
        Assert.Equal(1u, report.Mark);
        Assert.Equal(MapReport.Faloop, report.Source);
        Assert.Equal(now.AddSeconds(-38), report.Received);
        Assert.Equal(0, report.Instance);
        Assert.Equal(1192u, report.Zone);
        Assert.False(log.Latest(plan, now, 0, out _, faloop: false));
        Assert.False(log.Latest(plan, now, report.Sequence, out _));
        Assert.False(log.Latest(plan with { StartAtUtc = now.AddSeconds(-5) }, now, 0, out _));
    }

    [Fact]
    public void DelayedGuestSnapshotCannotUndoNewerSonarOrLocalEvidence()
    {
        Kill(Next, 2, -15);
        Assert.True(Find(out var live));
        log.RecordMap(6, 1187, 0, 1, ExpansionKind.DT, Now.AddSeconds(-45), MapReport.Faloop);
        Assert.False(Find(out _, live.Sequence));
        Assert.True(Find(out var stillLatest));
        Assert.Equal(live, stillLatest);
        log.RecordMap(6, 1189, 0, 3, ExpansionKind.DT, Now.AddSeconds(-5), MapReport.Local);
        Assert.True(Find(out var local, live.Sequence));
        Assert.True(local.SupportsDeparture(6, 1189, 0, Now));
        Assert.False(local.SupportsDeparture(7, 1189, 0, Now));
        Assert.False(local.SupportsDeparture(6, 1188, 0, Now));
        Assert.False(local.SupportsDeparture(6, 1189, 1, Now));
        Assert.False(local.SupportsDeparture(6, 1189, 0, Now.AddSeconds(-6)));
        Assert.False(local.SupportsDeparture(6, 1189, 0, Now.AddSeconds(41)));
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
