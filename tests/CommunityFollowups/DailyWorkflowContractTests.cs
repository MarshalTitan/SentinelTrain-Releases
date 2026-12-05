using AutoHuntTrain.Core.Train;
using Xunit;

namespace CommunityFollowups;

public sealed class DailyWorkflowContractTests
{
    [Theory]
    [InlineData("2.13.9.9", false, null, true)]
    [InlineData("2.14.0.0", false, null, false)]
    [InlineData("2.14", false, null, false)]
    [InlineData("2.15.0.0", false, null, false)]
    [InlineData("2.14.0.0", true, false, true)]
    [InlineData("2.14.0.0", true, true, false)]
    [InlineData("2.14.0.0", true, null, false)]
    [InlineData("2.13.9.9", true, true, false)]
    [InlineData("2.13.9.9", true, null, false)]
    [InlineData(null, false, null, false)]
    [InlineData(null, true, false, true)]
    public void LegacyInstallMayOmitPublisherButNewOrAvailableSignalsMustProveIdle(string? version, bool available, bool? busy, bool expected)
        => Assert.Equal(expected, DailyWorkflowContract.Idle(version is null ? null : Version.Parse(version), available, busy));
}
