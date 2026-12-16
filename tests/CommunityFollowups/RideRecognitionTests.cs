using AutoHuntTrain.Core.Marks;
using AutoHuntTrain.Core.Marks.Data;
using AutoHuntTrain.Core.Tasks;
using AutoHuntTrain.Core.Train;
using Xunit;

namespace CommunityFollowups.Tests;

public sealed class RideRecognitionTests
{
    private static readonly DateTime Start = new(2026, 12, 5, 0, 0, 0, DateTimeKind.Utc);
    private static ConductorEvidence.Stop Flag(int seconds, float x = 100, int spawn = 1, int instance = 0)
        => new(1187, instance, x, 0, spawn, Start.AddSeconds(seconds));

    [Fact]
    public void RandomLinkAndRepeatedShoutsCannotElectASender()
    {
        var e = new ConductorEvidence();
        Assert.Null(e.Observe("Scout", 1, Flag(0), 2, false, ""));
        Assert.Null(e.Observe("Scout", 1, Flag(2, 112, 2), 8, false, ""));
        Assert.Null(e.Observe("Scout", 1, Flag(12, 185), 62, false, ""));
        Assert.Null(e.Observe("Scout", 2, Flag(14, 235, 5), 5, false, ""));
        Assert.NotNull(e.Observe("Scout", 1, Flag(20, 210, 5), 8, false, ""));
    }

    [Theory]
    [InlineData("LFG next mark")]
    [InlineData("Where is the next mark?")]
    [InlineData("inv me")]
    public void ChatterProvidesNoDirection(string message)
    {
        var e = new ConductorEvidence();
        e.Hear("Rider", 1, Start, message);
        Assert.Null(e.Observe("Rider", 1, Flag(10), 7, false, message));
        Assert.Null(e.Observe("Rider", 1, Flag(11), 7, false, ""));
    }

    [Fact]
    public void GatheringAndOffSiteFlagsCannotBecomeEvidence()
    {
        var e = new ConductorEvidence();
        Assert.Null(e.Observe("Lead", 1, Flag(0), 0, false, "Gather at the aetheryte"));
        Assert.Null(e.Observe("Lead", 1, Flag(5), 66, true, "Next mark"));
        Assert.Null(e.Observe("Lead", 1, Flag(9), 8, false, ""));
        e.Hear("Lead", 1, Start.AddSeconds(10), "Next mark");
        Assert.Null(e.Observe("Lead", 1, Flag(11), 8.01f, true, ""));
        Assert.NotNull(e.Observe("Lead", 1, Flag(12), 8, false, ""));
    }

    [Fact]
    public void OldFlagsAndStaleCommandsExpire()
    {
        var e = new ConductorEvidence();
        e.Hear("Lead", 1, Start, "Pull in 30");
        Assert.Null(e.Observe("Lead", 1, Flag(125), 2, false, ""));
        Assert.Null(e.Observe("Lead", 1, Flag(430, 250, 4), 4, false, ""));
        Assert.Null(e.Observe("Lead", 1, Flag(100), 4, false, ""));
    }

    [Fact]
    public void SeparateInstructionCanCorroborateButNameAloneCannot()
    {
        var e = new ConductorEvidence();
        Assert.Null(e.Observe("Lead", 1, Flag(2), 2, false, ""));
        e.Hear("Lead", 1, Start.AddSeconds(10), "Hold pulls please");
        Assert.NotNull(e.Observe("Lead", 1, Flag(2), 2, false, ""));
        Assert.Null(e.Observe("Other", 2, Flag(2), 2, true, "Next mark Pkuucha"));
        Assert.Null(e.Observe("Other", 2, Flag(10), null, true, "Pkuucha"));
        Assert.Null(e.Observe("Other", 2, Flag(11), null, true, "Next mark Pkuucha"));
    }

    [Fact]
    public void ChangingOnlyInstanceCannotElectASender()
    {
        var e = new ConductorEvidence();
        Assert.Null(e.Observe("Lead", 1, Flag(0, instance: 1), 3, false, ""));
        Assert.Null(e.Observe("Lead", 1, Flag(5), 3, false, ""));
        Assert.Null(e.Observe("Lead", 1, Flag(7, instance: 2), 3, false, ""));
    }

    [Fact]
    public void SpawnLookupUsesRankMaskAndWorldCoordinateDistance()
    {
        Assert.Null(SpawnDistance.Nearest(uint.MaxValue, 4, 0, 0, out _));
        var verified = 0;
        for (var zone = 0; zone < HuntSpawnTable.TerritoryIds.Length; zone++)
        {
            var start = HuntSpawnTable.PointStarts[zone];
            for (var i = start; i < start + HuntSpawnTable.PointCounts[zone]; i++)
            {
                if ((HuntSpawnTable.RankBits[i] & 4) == 0) continue;
                var territory = HuntSpawnTable.TerritoryIds[zone];
                var x = HuntSpawnTable.Coordinates[2 * i];
                var z = HuntSpawnTable.Coordinates[2 * i + 1];
                Assert.Equal(0f, SpawnDistance.Nearest(territory, 4, x, z, out var nearest));
                Assert.True((HuntSpawnTable.RankBits[nearest] & 4) != 0);
                Assert.InRange(SpawnDistance.Nearest(territory, 4, x + 3, z + 4, out _)!.Value, 0, 5);
                verified++;
            }
        }
        Assert.True(verified >= 878);
    }

    [Fact]
    public void RecoveryRequiresSustainedReachAndHasABoundedBudget()
    {
        var r = new OpeningRecovery();
        Assert.False(r.Probe(0, true));
        Assert.False(r.Probe(3400, false));
        Assert.False(r.Probe(4000, true));
        Assert.False(r.Probe(7100, true));
        Assert.True(r.Probe(7500, true));
        Assert.True(r.Probe(11000, true));
        Assert.True(r.Probe(14500, true));
        Assert.False(r.Probe(18000, true));
    }

    [Fact]
    public void HealthyRotationAndEnemyListSkipTheBackupAndAcceptedRequestsNeverRepeat()
    {
        var r = new OpeningRecovery();
        Assert.False(r.NeedsRecovery(true, true, true, false));
        Assert.False(r.NeedsRecovery(true, true, false, false));
        Assert.True(r.NeedsRecovery(true, true, false, false));
        Assert.False(r.NeedsRecovery(false, false, false, true));
        Assert.False(r.NeedsRecovery(true, null, null, false));
        Assert.True(r.NeedsRecovery(false, null, null, false));
        Assert.True(r.NeedsRecovery(true, false, true, false));
        r.RecordAccepted();
        Assert.True(r.Sent);
    }
}
