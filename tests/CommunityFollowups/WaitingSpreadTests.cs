using AutoHuntTrain.Core.Train;
using System.Numerics;
using Xunit;

public sealed class WaitingSpreadTests
{
    [Fact] public void OnlyTheExactRemainingSuffixCanBeStopped()
    {
        Vector3[] path = [Vector3.Zero, new(3, 0, 0), new(8, 0, 0)];
        Assert.True(WaitingSpreadPolicy.OwnsRemainingPath(path, path));
        Assert.True(WaitingSpreadPolicy.OwnsRemainingPath(path, path[1..]));
        Assert.False(WaitingSpreadPolicy.OwnsRemainingPath(path, [new(3, 0, 1), new(8, 0, 0)]));
        Assert.False(WaitingSpreadPolicy.OwnsRemainingPath(path, []));
        Assert.False(WaitingSpreadPolicy.OwnsRemainingPath(path, null));
    }
    [Fact] public void AnEnemyBesideAMiddleSegmentIsNearEvenWhenTheDestinationIsClear()
    {
        Assert.Equal(2, WaitingSpreadPolicy.SegmentDistance(new(5, 0, 2), Vector3.Zero, new(10, 0, 0)));
        Assert.Equal(5, WaitingSpreadPolicy.SegmentDistance(new(15, 0, 0), Vector3.Zero, new(10, 0, 0)));
    }
    [Fact]
    public void CandidatesStayBoundedAndDoNotStackOnVisiblePlayers()
    {
        Vector3[] players = [Vector3.Zero, new(2, 0, 1)];
        var candidates = WaitingSpreadPolicy.Candidates(Vector3.Zero, players, 51, 8);
        Assert.NotEmpty(candidates);
        Assert.All(candidates, c => { Assert.InRange(c.Length(), 2, 8.1f); Assert.All(players, p => Assert.True(Vector3.Distance(p, c) >= 2)); });
    }
    [Fact] public void DifferentCharactersDoNotUseAnIdenticalFirstCandidate()
        => Assert.NotEqual(WaitingSpreadPolicy.Candidates(Vector3.Zero, [], 1, 8)[0], WaitingSpreadPolicy.Candidates(Vector3.Zero, [], 61, 8)[0]);
    [Fact] public void ACliffOrDisconnectedFinalJumpCannotBecomeACompleteRoute()
    {
        var goal = new Vector3(8, 0, 0);
        Assert.False(WaitingSpreadPolicy.CompletePath([Vector3.Zero, new(1, 0, 0), goal], Vector3.Zero, goal));
        Assert.False(WaitingSpreadPolicy.CompletePath([Vector3.Zero, new(4, 10, 0), goal, goal], Vector3.Zero, goal));
        Assert.True(WaitingSpreadPolicy.CompletePath([Vector3.Zero, new(4, 0, 0), goal, goal], Vector3.Zero, goal));
    }
    [Fact] public void UnknownOrOverlongRoutesDoNotAuthorizeMovement()
    {
        var goal = new Vector3(8, 0, 0);
        Assert.False(WaitingSpreadPolicy.CompletePath(null, Vector3.Zero, goal));
        Assert.False(WaitingSpreadPolicy.CompletePath([new(float.NaN, 0, 0), goal, goal], Vector3.Zero, goal));
        Assert.False(WaitingSpreadPolicy.CompletePath([Vector3.Zero, new(100, 0, 0), goal, goal], Vector3.Zero, goal));
    }
    [Theory]
    [InlineData(8, 0, true)] [InlineData(8, 4, false)] [InlineData(30, 0, false)] [InlineData(0, 0, false)]
    public void CandidateMustBeOnTheSameNearbyFloor(float x, float y, bool allowed)
        => Assert.Equal(allowed, WaitingSpreadPolicy.SameFloorCandidate(Vector3.Zero, Vector3.Zero, new(x, y, 0), 8));
}
