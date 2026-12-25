using AutoHuntTrain;
using AutoHuntTrain.Core.External;
using Xunit;

namespace CommunityFollowups.Tests;

public sealed class PluginRequirementsTests
{
    [Fact]
    public void NativeProviderHasOneUnambiguousSource()
    {
        var mtr = PluginRequirements.Catalog[ExternalPlugin.MappingTheRealm];
        Assert.Equal("MappingTheRealm", mtr.InternalName);
        Assert.Equal(mtr.InternalName, mtr.DisplayName);
        Assert.Equal("https://love.puni.sh/ment.json", mtr.RepoUrl);
        Assert.Null(mtr.Aliases);
        Assert.Contains("2.0+", mtr.Purpose);
        Assert.True(mtr.RequiredToStart);
    }

    [Fact]
    public void ReportControlsOnlyRequireTheirOwnSources()
    {
        for (var mask = 0; mask < 32; mask++)
        {
            var config = new Configuration
            {
                RideDawntrail = (mask & 1) != 0,
                SuspendAutoJoin = (mask & 2) != 0,
                UseSonarCatchUp = (mask & 4) != 0,
                SonarManualFeed = (mask & 8) != 0,
                UseFaloopCatchUp = (mask & 16) != 0
            };
            Assert.Equal((mask & 3) == 1, PluginRequirements.For(ExternalPlugin.HuntAlerts, config) is not null);
            Assert.Equal((mask & 12) != 0, PluginRequirements.For(ExternalPlugin.Sonar, config) is not null);
            Assert.False(PluginRequirements.Catalog[ExternalPlugin.Sonar].RequiredToStart);
            Assert.False(PluginRequirements.Catalog[ExternalPlugin.HuntAlerts].RequiredToStart);
            foreach (var helper in new[] { ExternalPlugin.MappingTheRealm, ExternalPlugin.BossMod, ExternalPlugin.Lifestream })
            {
                Assert.True(PluginRequirements.Catalog[helper].RequiredToStart);
                Assert.NotNull(PluginRequirements.For(helper, config));
            }
        }
    }
}
