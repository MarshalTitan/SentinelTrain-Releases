using AutoHuntTrain.Core.Feed;
using AutoHuntTrain.Core.Marks;
using AutoHuntTrain.Core.Train;
using Xunit;

namespace CommunityFollowups.Tests;

public sealed class RideRecoveryTests
{
    private static readonly DateTime Now = DateTime.UnixEpoch.AddDays(1);
    private static RideSite Yak(float x, float y) => new(99, 1189, 859, 0,
        (x - 1) * 2048 / 41 - 1024, (y - 1) * 2048 / 41 - 1024);

    [Fact]
    public void OffsetNextMarkAndReportInYakTelResolveToOneSharedSpot()
    {
        var flag = Yak(26.35f, 9.75f);
        var sonar = Yak(26.42f, 9.33f);
        var review = new LinkReview();
        var text = "Next Mark →  Yak T'el (26.3, 9.7)";
        Assert.True(ConductorEvidence.CallsNextMark(text));
        Assert.InRange(flag.Distance(HuntMarkRank.A, out var spawn)!.Value, 10f, 16f);
        Assert.Equal(RideStop.Reject, review.Decide(flag, RankSignal.None, true));
        Assert.Equal(RideStop.AwaitEvidence, review.Decide(flag, RankSignal.None, true, conductor: true));
        Assert.Equal(RideStop.AwaitEvidence, review.Decide(flag, RankSignal.None, true, nextMark: true));
        Assert.Equal(RideStop.FollowA, review.Decide(flag, RankSignal.None, true, true, true));
        var reports = new RideReports();
        reports.Add(sonar, HuntMarkRank.A, false, Now);
        Assert.Equal(RankSignal.None, reports.Near(flag, Now));
        Assert.Equal(RankSignal.A, reports.Near(flag, Now, true));
        Assert.Equal(RankSignal.None, reports.Near(flag with { World = 1 }, Now, true));
        Assert.Equal(RankSignal.None, reports.Near(flag with { Instance = 1 }, Now, true));
        Assert.Equal(RankSignal.None, reports.Near(flag, Now.AddSeconds(91), true));
        var evidence = new ConductorEvidence();
        var stop = new ConductorEvidence.Stop(1189, 0, flag.X, flag.Z, spawn, Now) { Review = review };
        Assert.Null(evidence.Observe("Lead", 1, stop, 14, false, text));
        Assert.Null(evidence.Observe("Lead", 1, stop, 40.01f, false, text, true));
        Assert.NotNull(evidence.Observe("Lead", 1, stop, 33, false, text, true));
        Assert.NotNull(evidence.Observe("Lead", 1, stop, 14, false, text, true));
        reports.Add(sonar, HuntMarkRank.S, false, Now);
        Assert.Equal(RideStop.CrystalOnly, review.Decide(flag, reports.Near(flag, Now, true), true, true, true));
        Assert.Equal(RideStop.CrystalOnly, review.Decide(flag, RankSignal.A, false, true, true));
        reports.Add(sonar, HuntMarkRank.A, true, Now);
        Assert.Equal(RideStop.Reject, review.Decide(flag, reports.Near(flag, Now, true), true, true, true));
    }

    [Fact]
    public void HeritageFoundDirectionFromKnownLeadCanLeaveWithoutSonar()
    {
        var site = new RideSite(6, 1191, 1, 0, -662, 596.4f);
        var next = ConductorEvidence.CallsNextMark("Choo Choo! The train is headed to  Heritage Found (8.2, 33.4)");
        Assert.True(next);
        var review = new LinkReview();
        Assert.Equal(RideStop.AwaitEvidence, review.Decide(site, RankSignal.None, true, true));
        Assert.Equal(RideStop.FollowA, review.Decide(site, RankSignal.None, true, true, next));
        Assert.Equal(RideStop.CrystalOnly, review.Decide(site, RankSignal.S, true, true, next));
        Assert.Equal(RideStop.Reject, review.Decide(site, RankSignal.Dead, true, true, next));
    }

    [Fact]
    public void TrainHeadedToMacroCanBeOffsetWithoutTrustingArbitrarySenders()
    {
        var site = Yak(26.874f, 9.688f);
        const string text = "Choo Choo! The train is headed to Yak T'el (26.8, 9.6)";
        Assert.True(ConductorEvidence.CallsNextMark(text));
        Assert.InRange(site.Distance(HuntMarkRank.A, out var spawn)!.Value, 32.95f, 33.05f);
        var review = new LinkReview();
        Assert.Equal(RideStop.Reject, review.Decide(site, RankSignal.None, true));
        Assert.Equal(RideStop.AwaitEvidence, review.Decide(site, RankSignal.None, true, false, true));
        Assert.Equal(RideStop.FollowA, review.Decide(site, RankSignal.None, true, true, true));
        var atLimit = site with { X = 277, Z = -600 };
        Assert.Equal(RideStop.FollowA, review.Decide(atLimit, RankSignal.None, true, true, true));
        Assert.Equal(RideStop.Reject, review.Decide(atLimit with { X = 277.1f }, RankSignal.A, true, true, true));
        var evidence = new ConductorEvidence();
        var post = new ConductorEvidence.Stop(1189, 0, site.X, site.Z, spawn, Now) { Review = review };
        Assert.Null(evidence.Observe("Rider", 5, post, 33, false, text));
        Assert.Null(evidence.Observe("Scout", 5, post, 3, false, "look here", recentDeparture: true));
        Assert.NotNull(evidence.Observe("Lead", 5, post, 33, false, text, recentDeparture: true));
        Assert.NotNull(evidence.Observe("Rider", 5, post, 33, false, text, true));
        Assert.Equal(RideStop.CrystalOnly, review.Decide(site, RankSignal.S, true, true, true));
        Assert.Null(evidence.Observe("Rider", 5, post, 33, false, text, true));
    }

    [Theory]
    [InlineData("Is the train headed to this location?")]
    [InlineData("The train is headed to the aetheryte")]
    [InlineData("Ignore this, the train is heading for another zone")]
    [InlineData("Next Mark?")]
    [InlineData("lfg next mark")]
    [InlineData("regroup at next mark")]
    [InlineData("next zone")]
    public void ChatterAndStagingDoNotConfirmSharedStops(string message)
        => Assert.False(ConductorEvidence.CallsNextMark(message));

    [Fact]
    public void VerifiedStopsStillRequireSpawnReviewAndRespectWarnings()
    {
        var flag = Yak(26.35f, 9.75f);
        var calls = new RideCalls();
        var lead = new RideSpeaker("Lead", 1, 99);
        var review = calls.Link(lead, Now, "Next Mark", flag);
        Assert.Equal(RideStop.Reject, review.Decide(flag with { X = 278 }, RankSignal.A, true, true, true));
        calls.Speak(lead, Now.AddSeconds(2), "wrong link");
        Assert.Equal(RideStop.Reject, review.Decide(flag, RankSignal.A, true, true, true));
        var warning = calls.Link(lead, Now.AddSeconds(30), "Next mark S rank detour", flag);
        Assert.Equal(RideStop.CrystalOnly, warning.Decide(flag, RankSignal.A, true, true, true));
    }

    [Fact]
    public void EarlyFlagLongFightAndDisappearanceNeverUnlockReturn()
    {
        var gate = new RideRecovery();
        Assert.Equal(RecoveryStep.WaitForKill, gate.Decide(0, true, false, false, false, false, false));
        Assert.Equal(RecoveryStep.WaitForKill, gate.Decide(60_000, true, true, false, false, true, true));
        Assert.Equal(RecoveryStep.WaitForKill, gate.Decide(300_000, false, false, false, false, true, true));
        Assert.Equal(RecoveryStep.AcceptRaise, gate.Decide(301_000, true, false, true, false, true, false));
        Assert.Equal(RecoveryStep.Grace, gate.Decide(302_000, false, true, false, false, true, false));
        Assert.Equal(RecoveryStep.Grace, gate.Decide(303_999, false, false, false, false, true, false));
        Assert.Equal(RecoveryStep.Return, gate.Decide(304_000, false, false, false, false, true, false));
        Assert.Equal(RecoveryStep.WaitForKill, gate.Decide(305_000, true, false, false, false, true, false));
    }

    [Fact]
    public void WaitInShoutRangeAndPrioritizeAnOfferedOrResolvingRaise()
    {
        var gate = new RideRecovery();
        gate.Decide(1000, false, true, false, false, false, false);
        Assert.Equal(RecoveryStep.WaitForLink, gate.Decide(10_000, false, false, false, false, false, false));
        Assert.Equal(RecoveryStep.AcceptRaise, gate.Decide(11_000, false, true, true, false, true, false));
        gate.RaiseSubmitted(11_000);
        Assert.Equal(RecoveryStep.Reviving, gate.Decide(12_000, false, true, true, false, true, false));
        Assert.Equal(RecoveryStep.Reviving, gate.Decide(15_000, false, true, false, false, true, false));
        Assert.Equal(RecoveryStep.Reviving, gate.Decide(20_000, false, true, false, true, true, false));
        Assert.Equal(RecoveryStep.WaitForLink, gate.Decide(21_000, false, true, false, false, false, false));
        Assert.Equal(RecoveryStep.Return, gate.Decide(22_000, false, true, false, false, true, false));
    }

    [Fact]
    public void EndOfTrainAndQuietTimeoutStillRequireDeath()
    {
        var gate = new RideRecovery();
        Assert.Equal(RecoveryStep.WaitForKill, gate.Decide(400_000, false, false, false, false, false, true, 120_000));
        gate.Decide(401_000, false, true, false, false, false, true);
        Assert.Equal(RecoveryStep.Grace, gate.Decide(405_999, false, true, false, false, false, true));
        Assert.Equal(RecoveryStep.Return, gate.Decide(406_000, false, true, false, false, false, true));
        Assert.Equal(RecoveryStep.Return, gate.Decide(521_000, false, true, false, false, false, false, 120_000));
    }

    [Theory]
    [InlineData("Accept Raise?", true)]
    [InlineData("Accept resurrection?", true)]
    [InlineData("Return to your home point?", false)]
    [InlineData("Revive at home point?", false)]
    [InlineData("Accept teleport?", false)]
    public void OnlyRaisePromptsCanBeAnswered(string text, bool expected)
        => Assert.Equal(expected, RideRecovery.RaisePrompt(text));

    [Fact]
    public void LocalLogRequiresLiveThenDeadAndMergesTheSonarReceipt()
    {
        var watch = new LocalMarkWatch();
        Assert.False(watch.Observe(1, 2, 3, 4, false, true, 0));
        Assert.False(watch.Observe(1, 2, 3, 4, true, false, 200));
        Assert.False(watch.Observe(1, 2, 3, 5, false, true, 400));
        Assert.False(watch.Observe(1, 2, 3, 4, false, true, 3000));
        Assert.False(watch.Observe(1, 2, 3, 4, true, false, 3200));
        Assert.True(watch.Observe(1, 2, 3, 4, false, true, 3400));
        Assert.False(watch.Observe(1, 2, 3, 4, false, true, 3500));
        var log = new ARankReportLog();
        var report = new ARankReport(1, "Faerie", 2, null, 3, "Test", Now, 4, false);
        log.Add(report);
        log.Add(report with { Received = Now.AddSeconds(4), LocalActor = 0, Sonar = true });
        var row = Assert.Single(log.Recent(Now.AddMinutes(2)));
        Assert.Equal("Local + Sonar", row.Source);
        Assert.Equal(report.Received, row.Received);
        Assert.True(log.SawDeath(1, 2, 0, 3, 4, Now));
        Assert.False(log.SawDeath(1, 2, 0, 3, 5, Now));
        Assert.False(log.SawDeath(1, 2, 0, 3, 4, Now.AddSeconds(1)));
    }

    [Fact]
    public void OnlySpecificFreshDeathReportsCanConfirmThePinnedMark()
    {
        var site = Yak(26.42f, 9.33f);
        var reports = new RideReports();
        reports.Add(site, HuntMarkRank.S, true, Now, 7);
        reports.Add(site, HuntMarkRank.A, false, Now, 7);
        Assert.False(reports.ConfirmedDeath(site, 7, Now, Now));
        reports.Add(site, HuntMarkRank.A, true, Now, 7);
        Assert.True(reports.ConfirmedDeath(site, 7, Now, Now));
        Assert.False(reports.ConfirmedDeath(site, 8, Now, Now));
        Assert.False(reports.ConfirmedDeath(site, 7, Now.AddSeconds(1), Now.AddSeconds(2)));
        Assert.False(reports.ConfirmedDeath(site, 7, Now, Now.AddSeconds(91)));
        foreach (var other in new[] { site with { Zone = 1 }, site with { Map = 2 }, site with { Instance = 1 }, site with { World = 1 } })
            Assert.False(reports.ConfirmedDeath(other, 7, Now, Now));
    }
}
