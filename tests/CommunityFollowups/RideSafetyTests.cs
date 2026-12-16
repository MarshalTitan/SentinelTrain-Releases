using AutoHuntTrain.Core.Feed;
using AutoHuntTrain.Core.Ipc;
using AutoHuntTrain.Core.Marks;
using AutoHuntTrain.Core.Marks.Data;
using AutoHuntTrain.Core.Train;
using System.Text.Json;
using Xunit;

namespace CommunityFollowups.Tests;

public sealed class RideSafetyTests
{
    private static readonly DateTime Now = DateTime.UnixEpoch.AddDays(1);
    private static readonly RideSpeaker Lead = new("Train Lead", 5, 6);
    private static readonly RideSite Shared = new(6, 134, 42, 1, -246.50f, -679);
    private static RideStop Decide(RideSite site, RankSignal call = RankSignal.None, RankSignal reports = RankSignal.None, bool strict = true)
        => RideSafety.Classify(site, call, reports, strict);

    [Fact]
    public void StaleOrFutureFlagsCannotStartNewTravel()
    {
        Assert.True(RideSafety.CanDepart(Now, Now.AddSeconds(4), 0));
        Assert.True(RideSafety.CanDepart(Now, Now.AddSeconds(120), 120));
        Assert.False(RideSafety.CanDepart(Now, Now.AddSeconds(121), 120));
        Assert.True(RideSafety.CanDepart(Now, Now.AddSeconds(150), 180));
        Assert.False(RideSafety.CanDepart(Now, Now.AddSeconds(601), int.MaxValue));
        Assert.False(RideSafety.CanDepart(Now, Now.AddSeconds(-1), 120));
    }

    [Fact]
    public void PinIncludesHomeWorld()
    {
        Assert.True(RideSafety.SameSpeaker("Train Lead", 5, "TRAIN LEAD", 5));
        Assert.False(RideSafety.SameSpeaker("Train Lead", 5, "Train Lead", 7));
        Assert.False(RideSafety.SameSpeaker("Train Lead", 5, "Someone Else", 5));
        Assert.False(RideSafety.SameSpeaker("Train Lead", 0, "Train Lead", 0));
    }

    [Fact]
    public void RadiusIsPlanarAndBoundedRegardlessOfSenderOrSignal()
    {
        Assert.Equal(RideStop.FollowA, Decide(Shared with { X = Shared.X + 8 }, RankSignal.A));
        Assert.Equal(RideStop.Reject, Decide(Shared with { X = Shared.X + 8.1f }, RankSignal.A, RankSignal.A));
        Assert.Equal(RideStop.Reject, Decide(Shared with { X = Shared.X + 6, Z = Shared.Z + 6 }, RankSignal.S));
        Assert.Equal(RideStop.Reject, Decide(Shared with { Zone = uint.MaxValue }, RankSignal.A));
        Assert.Equal(RideStop.Reject, Decide(Shared with { Z = float.NaN }, RankSignal.S));
        Assert.Equal(RideStop.Reject, Decide(Shared with { Instance = 10 }, RankSignal.A));
        Assert.Equal(RideStop.Reject, Decide(Shared with { World = 0 }, RankSignal.A));
        Assert.Equal(RideStop.Reject, Decide(Shared with { Map = 0 }, RankSignal.A));
    }

    [Fact]
    public void AllPublishedARankAndSRankSitesHaveTheExpectedMasks()
    {
        var a = 0;
        var s = 0;
        var shared = 0;
        Assert.Equal(47, HuntSpawnTable.TerritoryIds.Length);
        for (var zone = 0; zone < HuntSpawnTable.TerritoryIds.Length; zone++)
        {
            var start = HuntSpawnTable.PointStarts[zone];
            for (var i = start; i < start + HuntSpawnTable.PointCounts[zone]; i++)
            {
                var site = Shared with { Zone = HuntSpawnTable.TerritoryIds[zone], X = HuntSpawnTable.Coordinates[2*i], Z = HuntSpawnTable.Coordinates[2*i+1] };
                var bits = HuntSpawnTable.RankBits[i];
                if ((bits & 4) != 0)
                {
                    Assert.Equal(RideStop.FollowA, Decide(site, RankSignal.A));
                    a++;
                }
                if ((bits & 8) != 0)
                {
                    Assert.Equal(RideStop.CrystalOnly, Decide(site, RankSignal.S));
                    s++;
                }
                if ((bits & 12) == 12)
                {
                    Assert.Equal(RideStop.AwaitEvidence, Decide(site));
                    shared++;
                }
            }
        }
        Assert.Equal((878, 809, 786), (a, s, shared));
    }

    [Fact]
    public void DetoursAndDeathsOverridePermissiveModeAndACalls()
    {
        Assert.Equal(RideStop.AwaitEvidence, Decide(Shared));
        Assert.Equal(RideStop.FollowA, Decide(Shared, strict: false));
        Assert.Equal(RideStop.FollowA, Decide(Shared, reports: RankSignal.A));
        Assert.Equal(RideStop.CrystalOnly, Decide(Shared, RankSignal.A, RankSignal.S, false));
        Assert.Equal(RideStop.CrystalOnly, Decide(Shared, RankSignal.S, RankSignal.A));
        Assert.Equal(RideStop.Reject, Decide(Shared, RankSignal.A, RankSignal.A | RankSignal.Dead));
    }

    [Fact]
    public void OneSWarningLatchesOnlyThatFlagThroughExpiryReplayAndInstanceChange()
    {
        var review = new LinkReview();
        Assert.Equal(RideStop.CrystalOnly, review.Decide(Shared, RankSignal.S, true));
        Assert.Equal(RideStop.CrystalOnly, review.Decide(Shared, RankSignal.A, false));
        Assert.Equal(RideStop.CrystalOnly, review.Decide(Shared with { Instance = 2 }, RankSignal.None, false));
        Assert.Equal(RideStop.FollowA, new LinkReview().Decide(Shared, RankSignal.A, true));
        review.Withdrawn = true;
        Assert.Equal(RideStop.Reject, review.Decide(Shared, RankSignal.None, false));
    }

    [Fact]
    public void LateDetourMessageCanStillVetoAnApproach()
    {
        var calls = new RideCalls();
        var flag = calls.Link(Lead, Now, "A rank", Shared);
        Assert.Equal(RideStop.FollowA, flag.Decide(Shared, RankSignal.None, true));
        calls.Speak(Lead, Now.AddSeconds(6), "S rank detour, hold pulls");
        Assert.Equal(RideStop.CrystalOnly, flag.Decide(Shared, RankSignal.A, false));
        Assert.Equal(RankSignal.S, RideCalls.Rank("S Kholusia (25, 19)"));
    }

    [Fact]
    public void ReportsCanOnlyCorroborateTheRightTimePlaceAndInstance()
    {
        var reports = new RideReports();
        reports.Add(Shared, HuntMarkRank.A, false, Now);
        Assert.Equal(RankSignal.A, reports.Near(Shared, Now.AddSeconds(90)));
        Assert.Equal(RankSignal.None, reports.Near(Shared, Now.AddSeconds(91)));
        Assert.Equal(RankSignal.None, reports.Near(Shared, Now.AddSeconds(-1)));
        foreach (var other in new[] { Shared with { World = 5 }, Shared with { Instance = 0 }, Shared with { Zone = 135 },
            Shared with { Map = 41 }, Shared with { X = Shared.X + 9 } })
            Assert.Equal(RankSignal.None, reports.Near(other, Now));
        reports.Add(Shared, HuntMarkRank.S, false, Now);
        Assert.Equal(RideStop.CrystalOnly, Decide(Shared, reports: reports.Near(Shared, Now)));
        reports.Add(Shared, HuntMarkRank.A, true, Now);
        Assert.Equal(RideStop.Reject, Decide(Shared, reports: reports.Near(Shared, Now)));
    }

    [Theory]
    [InlineData("we are trying to bait or trick the bots")]
    [InlineData("ignore that link")]
    [InlineData("wrong coords")]
    [InlineData("do not follow")]
    public void CorrectionsReachBufferedAndInFlightCopiesOnlyFromSameSpeaker(string message)
    {
        var calls = new RideCalls();
        var review = calls.Link(Lead, Now, "Next mark", Shared);
        var copy = calls.Link(Lead, Now.AddSeconds(1), "Next mark", Shared);
        calls.Speak(Lead with { Home = 7 }, Now.AddSeconds(2), message);
        calls.Speak(Lead with { World = 7 }, Now.AddSeconds(2), message);
        Assert.False(review.Withdrawn);
        Assert.True(calls.Speak(Lead, Now.AddSeconds(2.5), message));
        Assert.True(review.Withdrawn);
        Assert.True(copy.Withdrawn);
        Assert.True(calls.Link(Lead, Now.AddSeconds(15), message).Withdrawn);
    }

    [Fact]
    public void IgnoreNextConsumesOneStopIncludingCrossChannelCopyAndExpires()
    {
        var calls = new RideCalls();
        calls.Speak(Lead, Now, "please ignore the next link");
        Assert.False(calls.Link(Lead with { Home = 2 }, Now, "A").Withdrawn);
        Assert.True(calls.Link(Lead, Now.AddSeconds(1), "A", Shared).Withdrawn);
        Assert.True(calls.Link(Lead, Now.AddSeconds(2), "A", Shared).Withdrawn);
        Assert.False(calls.Link(Lead, Now.AddSeconds(3), "A", Shared with { X = 0 }).Withdrawn);
        calls.Speak(Lead, Now.AddSeconds(5), "ignore next");
        Assert.False(calls.Link(Lead, Now.AddSeconds(26), "A").Withdrawn);
    }

    [Fact]
    public void RankHintsCanPrecedeOrFollowAndAreScopedToOneStop()
    {
        var calls = new RideCalls();
        calls.Speak(Lead, Now, "S-rank detour");
        Assert.Equal(RankSignal.S, calls.Link(Lead, Now.AddSeconds(2), "").Signal);
        var later = calls.Link(Lead, Now.AddSeconds(29), "");
        Assert.Equal(RankSignal.None, later.Signal);
        calls.Speak(Lead, Now.AddSeconds(30), "rank S");
        Assert.Equal(RankSignal.S, later.Signal);
        Assert.Equal(RankSignal.A, RideCalls.Rank("A-rank up"));
    }

    [Fact]
    public void OnlyALivingAAtOrBelowNinetyFivePercentIsEligible()
    {
        Assert.True(RideSafety.MayEngage(HuntMarkRank.A, 95, 100));
        Assert.True(RideSafety.MayEngage(HuntMarkRank.A, 3_800_000_000, 4_000_000_000));
        Assert.False(RideSafety.MayEngage(HuntMarkRank.A, 3_800_000_001, 4_000_000_000));
        Assert.False(RideSafety.MayEngage(HuntMarkRank.A, 100, 100));
        Assert.False(RideSafety.MayEngage(HuntMarkRank.A, 0, 100));
        Assert.False(RideSafety.MayEngage(HuntMarkRank.A, 1, 0));
        Assert.False(RideSafety.MayEngage(HuntMarkRank.S, 10, 100));
        Assert.False(RideSafety.MayEngage(HuntMarkRank.B, 10, 100));
    }

    [Fact]
    public void RiderPresetsCannotAcquireAnotherEnemyAndTagPresetOnlyDodges()
    {
        foreach (var preset in new[] { HuntCombatPreset.Dodge, HuntCombatPreset.Rider })
        {
            using var doc = JsonDocument.Parse(HuntCombatPreset.GetSerialized(preset));
            var modules = doc.RootElement.GetProperty("Modules");
            Assert.False(modules.TryGetProperty("BossMod.Autorotation.MiscAI.AutoTarget", out _));
            Assert.True(modules.TryGetProperty(HuntCombatPreset.MovementModule, out _));
            if (preset == HuntCombatPreset.Dodge) Assert.Single(modules.EnumerateObject().ToArray());
        }
    }

    [Theory]
    [InlineData("Rank A: Stolas ", "<Faerie>", false, false)]
    [InlineData("Rank S: Sphatika ", "<Faerie>", true, false)]
    [InlineData("Rank S: Sphatika ", "<Faerie> was just killed", true, true)]
    public void ExactSonarReportFormat(string prefix, string suffix, bool s, bool dead)
    {
        Assert.True(SonarChatText.TryReport(prefix, prefix + suffix, out _, out var world, out var rankS, out var death));
        Assert.Equal(("Faerie", s, dead), (world, rankS, death));
        Assert.False(SonarChatText.TryReport("Rank SS: Ker ", "Rank SS: Ker <Faerie>", out _, out _, out _, out _));
    }
}
