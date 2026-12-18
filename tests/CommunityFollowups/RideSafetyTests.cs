using AutoHuntTrain.Core.Feed;
using AutoHuntTrain.Core.Ipc;
using AutoHuntTrain.Core.Marks;
using AutoHuntTrain.Core.Marks.Data;
using AutoHuntTrain.Core.Train;
using AutoHuntTrain.Core.Travel;
using System.Numerics;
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

    // The Tempest, a shared A/S spawn. The conductor's flag is offset from the spawn.
    private static readonly RideSite Tempest = new(6, 818, 42, 0, -299, -564);

    [Fact]
    public void AetheryteMarkersHaveNoHeightButStillRequireHorizontalProximity()
    {
        var marker = new Vector3(570, 0, -200);
        Assert.Equal(5f, GroundDistance.ToMapMarker(new Vector3(573, 349, -196), marker));
        Assert.Equal(40f, GroundDistance.ToMapMarker(new Vector3(570, -280, -160), marker));
        Assert.True(float.IsPositiveInfinity(GroundDistance.ToMapMarker(null, marker)));
    }

    [Fact]
    public void AnIdentifiedMarkDoesNotInterruptThePathAtTheBoundary()
    {
        var checks = 0;
        var approach = new SharedApproach(() => { ++checks; return RideStop.FollowA; });
        Assert.False(approach.ShouldHold(false));
        Assert.Equal(0, checks);
        Assert.False(approach.ShouldHold(true));
        Assert.True(approach.Confirmed);
        Assert.False(approach.ShouldHold(true));
        Assert.Equal(1, checks);
    }

    [Fact]
    public void OnlyFullAConfirmationCanClearTheBoundary()
    {
        foreach (var stop in new[] { RideStop.Approach, RideStop.AwaitEvidence, RideStop.CrystalOnly, RideStop.Reject })
        {
            var decision = stop;
            var approach = new SharedApproach(() => decision);
            Assert.True(approach.ShouldHold(true));
            Assert.False(approach.Confirmed);
        }
    }

    [Fact]
    public void OnlyLiveVerifiedRidersCanSkipTheReviewDelay()
    {
        Assert.True(RideSafety.ReadyToPublish(TimeSpan.Zero, true, true));
        Assert.False(RideSafety.ReadyToPublish(TimeSpan.Zero, false, true));
        Assert.False(RideSafety.ReadyToPublish(TimeSpan.FromSeconds(2.99), true, false));
        Assert.False(RideSafety.ReadyToPublish(TimeSpan.FromSeconds(-1), true, true));
        Assert.True(RideSafety.ReadyToPublish(TimeSpan.FromSeconds(3), false, false));
    }

    [Theory]
    [InlineData("")]
    [InlineData("Living Memory (4.2, 28.9)")]
    [InlineData("Onwards!")]
    public void LivingMemoryBarePinStartsTravelBeforeSonarAndKeepsInFlightVetoes(string text)
    {
        var point = new RideSite(6, 1192, 42, 0, -866.5f, 368);
        var calls = new RideCalls();
        var review = calls.Link(Lead, Now, text, point);
        Assert.False(RideSafety.CanTravel(review.Decide(point, RankSignal.None, true)));
        var depart = review.Decide(point, RankSignal.None, true, conductor: true);
        Assert.Equal(RideStop.Approach, depart);
        Assert.True(RideSafety.CanTravel(depart));
        Assert.Equal(RideStop.FollowA, review.Decide(point, RankSignal.A, true, true));
        calls.Speak(Lead, Now.AddSeconds(5), "S rank here");
        Assert.False(RideSafety.CanTravel(review.Decide(point, RankSignal.A, true, true)));
        Assert.False(RideSafety.CanTravel(review.Decide(point, RankSignal.None, false, true)));
        var next = calls.Link(Lead, Now.AddSeconds(35), text, point);
        Assert.True(RideSafety.CanTravel(next.Decide(point, RankSignal.None, true, true)));
        calls.Speak(Lead, Now.AddSeconds(36), "wrong link");
        Assert.Equal(RideStop.Reject, next.Decide(point, RankSignal.A, true, true));
    }

    [Fact]
    public void FinalCallDuringArrivalConfirmsTheTempestAndStillAllowsFarewell()
    {
        var calls = new RideCalls();
        var stop = calls.Link(Lead, Now, "", Tempest);
        Assert.Equal(RideStop.Approach, stop.Decide(Tempest, RankSignal.None, true, conductor: true));
        const string message = "This is the last mark of this train!! Thanks for riding!";
        Assert.False(calls.Speak(Lead, Now.AddMilliseconds(14685), message));
        Assert.Equal("thanks for", TrainEndPhrases.Find(message));
        Assert.Equal(RideStop.FollowA, stop.Decide(Tempest, RankSignal.None, true, conductor: true));
        Assert.Equal(RankSignal.None, stop.Signal);
        Assert.Equal(RideStop.Reject, stop.Decide(Tempest, RankSignal.Dead, true, conductor: true));
        var next = calls.Link(Lead, Now.AddSeconds(18), "", Tempest);
        Assert.Equal(RideStop.Approach, next.Decide(Tempest, RankSignal.None, true, conductor: true));
    }

    [Fact]
    public void DelayedSonarCanAlsoConfirmAnUnlabelledTempestStop()
    {
        var stop = new LinkReview();
        var reports = new RideReports();
        Assert.Equal(RideStop.Approach, stop.Decide(Tempest, reports.Near(Tempest, Now, true), true, true));
        var later = Now.AddSeconds(36);
        reports.Add(Tempest with { X = -289, Z = -559 }, HuntMarkRank.A, false, later);
        Assert.Equal(RideStop.FollowA, stop.Decide(Tempest, reports.Near(Tempest, later, true), true, true));
        Assert.Equal(RideStop.CrystalOnly, stop.Decide(Tempest, RankSignal.S, true, true));
        Assert.Equal(RideStop.CrystalOnly, stop.Decide(Tempest, RankSignal.A, true, true));
    }

    [Theory]
    [InlineData("Thanks for riding!")]
    [InlineData("Is this the last mark?")]
    [InlineData("Last mark was down")]
    [InlineData("This is not the last mark")]
    [InlineData("That was the final mark!")]
    [InlineData("Gather at the last mark")]
    [InlineData("Final mark! Already killed")]
    [InlineData("Last zone!")]
    [InlineData("Next mark already dead")]
    [InlineData("Do not go to this flag")]
    [InlineData("Skip this mark")]
    [InlineData("Test link")]
    public void FarewellsAndChatterDoNotAuthorizeTravel(string message)
    {
        var calls = new RideCalls();
        var stop = calls.Link(Lead, Now, message, Shared);
        calls.Speak(Lead, Now.AddSeconds(15), message);
        Assert.False(RideSafety.CanTravel(stop.Decide(Shared, RankSignal.None, true, true)));
    }

    [Fact]
    public void FinalCallIsScopedToLatestReviewSenderWorldChannelAndAge()
    {
        var calls = new RideCalls();
        var first = calls.Link(Lead, Now, "", Shared);
        var stop = calls.Link(Lead, Now.AddSeconds(5), "", Shared);
        const string message = "Final mark!";
        calls.Speak(Lead with { Home = 8 }, Now.AddSeconds(15), message);
        calls.Speak(Lead with { World = 8 }, Now.AddSeconds(15), message);
        calls.Speak(Lead with { Name = "Another" }, Now.AddSeconds(15), message);
        calls.Speak(Lead, Now.AddSeconds(15), message, allowFinalMark: false);
        Assert.False(stop.FinalMark);
        calls.Speak(Lead, Now.AddSeconds(16), message);
        Assert.False(first.FinalMark);
        Assert.Equal(RideStop.AwaitEvidence, stop.Decide(Shared, RankSignal.None, true));
        Assert.Equal(RideStop.FollowA, stop.Decide(Shared, RankSignal.None, true, true));
        var late = calls.Link(Lead, Now.AddSeconds(17), "", Shared);
        calls.Speak(Lead, Now.AddSeconds(18 + RideSafety.EvidenceSeconds), message);
        Assert.False(late.FinalMark);
    }

    [Fact]
    public void InlineAndDelayedFinalDirectionsRespectCorrectionsAndSWarnings()
    {
        var calls = new RideCalls();
        var stop = calls.Link(Lead, Now, "Last mark →", Shared);
        Assert.Equal(RideStop.FollowA, stop.Decide(Shared, RankSignal.None, true, true));
        calls.Speak(Lead, Now.AddSeconds(15), "S rank detour");
        Assert.Equal(RideStop.CrystalOnly, stop.Decide(Shared, RankSignal.A, true, true));
        var withdrawn = calls.Link(Lead, Now.AddSeconds(20), "", Shared);
        calls.Speak(Lead, Now.AddSeconds(34), "Ignore that link");
        calls.Speak(Lead, Now.AddSeconds(36), "This is the final mark!");
        Assert.Equal(RideStop.Reject, withdrawn.Decide(Shared, RankSignal.A, true, true));
    }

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
                    Assert.Equal(RideStop.Approach, RideSafety.Classify(site, RankSignal.None, RankSignal.None, true, conductor: true));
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
    [InlineData("don't go there")]
    [InlineData("skip this flag")]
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

    [Fact]
    public void CorrectedInstanceKeepsOnlyTheOriginalUnwithdrawnLink()
    {
        var link = new LinkReview();
        Assert.True(RideSafety.IsInstanceCorrection(link, 1, link, 2));
        Assert.False(RideSafety.IsInstanceCorrection(link, 1, new LinkReview(), 2));
        Assert.False(RideSafety.IsInstanceCorrection(link, 1, link, 1));
        Assert.False(RideSafety.IsInstanceCorrection(link, 1, link, 10));
        link.Withdrawn = true;
        Assert.False(RideSafety.IsInstanceCorrection(link, 1, link, 2));
        Assert.False(RideSafety.InstanceMatches(2, 0));
        Assert.False(RideSafety.InstanceMatches(2, 1));
        Assert.True(RideSafety.InstanceMatches(2, 2));
        Assert.True(RideSafety.InstanceMatches(0, 0));
    }

    [Fact]
    public void TransferRequiresAnIdentifiedOwnerAndBothClocks()
    {
        Assert.True(TrainOrder.CanResume(Now, Now, Now.AddMinutes(19), 1, 1));
        Assert.False(TrainOrder.CanResume(Now, Now, Now.AddMinutes(20), 1, 1));
        Assert.False(TrainOrder.CanResume(Now, Now, Now, 1, 2));
        Assert.False(TrainOrder.CanResume(Now, Now, Now, 0, 0));
        Assert.False(TrainOrder.CanResume(Now.AddMinutes(-91), Now, Now, 1, 1));
        Assert.False(TrainOrder.CanResume(Now.AddSeconds(1), Now, Now, 1, 1));
    }

    [Theory]
    [InlineData("ignore that link")]
    [InlineData("S rank detour")]
    public void WithdrawnOrDetourLinkCannotElectAConductor(string correction)
    {
        var evidence = new ConductorEvidence();
        var calls = new RideCalls();
        var first = new ConductorEvidence.Stop(134, 1, 10, 10, 1, Now)
            { Review = calls.Link(Lead, Now, "A rank", Shared) };
        Assert.Null(evidence.Observe(Lead.Name, Lead.Home, first, 0, true, ""));
        Assert.True(evidence.HasStop(Lead.Name, Lead.Home, Now));
        calls.Speak(Lead, Now.AddSeconds(4), correction);
        Assert.False(evidence.HasStop(Lead.Name, Lead.Home, Now.AddSeconds(5)));
        var second = new ConductorEvidence.Stop(135, 1, 50, 50, 2, Now.AddSeconds(6));
        Assert.Null(evidence.Observe(Lead.Name, Lead.Home, second, 0, true, ""));
    }

    [Fact]
    public void QuestionsAndPartyRequestsCannotConfirmSharedSites()
    {
        var calls = new RideCalls();
        var one = calls.Link(Lead, Now, "", Shared);
        calls.Link(Lead, Now.AddSeconds(1), "is this an A rank?", Shared);
        calls.Speak(Lead, Now.AddSeconds(1), "LFG A rank", RankSignal.A, 101);
        Assert.Equal(0u, one.NamedA);
        Assert.Equal(RideStop.AwaitEvidence, one.Decide(Shared, RankSignal.None, true));
        var two = calls.Link(Lead, Now.AddSeconds(2), "", Shared with { X = Shared.X + 100 });
        calls.Speak(Lead, Now.AddSeconds(3), "A rank");
        Assert.Equal(RankSignal.None, one.Signal);
        Assert.Equal(RankSignal.A, two.Signal);
    }

    [Fact]
    public void ConfirmedDeathsRemainVetoedWhenReportsAgeAndInstancesChange()
    {
        var link = new LinkReview();
        Assert.Equal(RideStop.Reject, link.Decide(Shared, RankSignal.Dead, false));
        Assert.Equal(RideStop.FollowA, link.Decide(Shared with { Instance = 2 }, RankSignal.A, true));
        Assert.Equal(RideStop.Reject, link.Decide(Shared with { Instance = 2 }, RankSignal.Dead, false));
        Assert.Equal(RideStop.Reject, link.Decide(Shared, RankSignal.A, false));
        Assert.Equal(RideStop.Reject, link.Decide(Shared with { Instance = 0 }, RankSignal.A, false));
        Assert.Equal(RideStop.FollowA, new LinkReview().Decide(Shared, RankSignal.A, true));
    }

    [Fact]
    public void PresetCleanupRecognizesOnlyOurPresets()
    {
        Assert.False(HuntCombatPreset.IsTrainPreset(null));
        Assert.False(HuntCombatPreset.IsTrainPreset("Personal preset"));
        Assert.True(HuntCombatPreset.IsTrainPreset(HuntCombatPreset.Rider));
        Assert.True(HuntCombatPreset.IsTrainPreset(HuntCombatPreset.Dodge));
    }
}
