using AutoHuntTrain.Core.Tasks;
using Xunit;

namespace AutoHuntTrain.Tests;

public class ObstacleRecoveryTests
{
    [Fact]
    public void ExactWalkAndPlannedFlightKeepOriginalMovement()
    {
        Assert.Equal(MovementOptions.None, MovementConfig.Default.Movement);
        var flight = MovementConfig.Everything.WithTolerance(7f);
        Assert.Equal(flight, flight.RecoverGround(allowFlight: true));
        Assert.Equal(flight, flight.RecoverGround(allowFlight: false));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GroundRecoveryKeepsToleranceAndCanRestrictTakeoff(bool mounted)
    {
        var options = mounted ? MovementOptions.Mount : MovementOptions.None;
        var leg = MovementConfig.Default.WithOptions(options).WithTolerance(3f);
        var travel = leg.RecoverGround(allowFlight: true);
        Assert.Equal(options | MovementOptions.Detour | MovementOptions.ObstacleFlight, travel.Movement);
        Assert.Equal(leg.Tolerance, travel.Tolerance);
        var walk = travel.RecoverGround(allowFlight: false);
        Assert.Equal(options | MovementOptions.Detour, walk.Movement);
        Assert.Equal(leg.Tolerance, walk.Tolerance);
    }
}
