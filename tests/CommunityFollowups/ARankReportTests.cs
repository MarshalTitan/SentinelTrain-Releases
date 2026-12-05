using AutoHuntTrain.Core.Feed;
using Xunit;

public sealed class ARankReportTests
{
    [Theory]
    [InlineData("Rank A: Stolas ", "<Faerie> was just killed", true)]
    [InlineData("Rank A: Stolas ", "<Faerie>", false)]
    [InlineData("Rank S: Stolas ", "<Faerie> was just killed", false)]
    [InlineData("Rank A: Stolas ", "<Faerie> was just killed elsewhere", false)]
    [InlineData("Rank A: Stolas ", "was just killed", false)]
    public void RequiresRankWorldAndDeath(string head, string tail, bool expected)
        => Assert.Equal(expected, SonarChatText.TryDeath(head, head + tail, out _, out _));

    [Fact]
    public void DuplicatesKeepTheirFirstReceiptAndExpireIndependently()
    {
        var log = new ARankReportLog();
        var t = DateTimeOffset.UnixEpoch;
        var a = new ARankReport(54, "Faerie", 123, null, 4, "Test", t);
        log.Add(a);
        log.Add(a with { Received = t.AddMinutes(9) });
        log.Add(a with { WorldId = 55, Received = t.AddMinutes(10) });
        log.Add(a with { Instance = 1, Received = t.AddMinutes(11) });
        Assert.Equal(3, log.Recent(t.AddMinutes(12)).Count);
        Assert.Equal(t, log.Recent(t.AddMinutes(12))[^1].Received);
        Assert.Equal(2, log.Recent(t.AddMinutes(45)).Count);
    }
}
