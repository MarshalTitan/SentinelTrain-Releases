using AutoHuntTrain.Core.Stats;
using Xunit;

public sealed class HuntPerformanceTests
{
    [Fact]
    public void TimingRequiresLoadedEvidenceAndExcludesSamplingGaps()
    {
        var t=new HuntLeg();
        t.Sample(200,false,false,false,true,false,null);
        t.Teleport(400);
        t.Sample(500,true,null,false,false,false,null);
        t.Sample(5500,false,true,false,false,false,100);
        t.Sample(6000,false,false,true,true,false,100);
        Assert.Equal(300L, t.GilDown);
        Assert.Equal(300,t.LoadMs);
        Assert.Equal(500,t.FlightMs);
        Assert.Equal(1,t.Deaths);
        Assert.Equal(1,t.Revivals);
        var a=new HuntLeg();
        a.Teleport(null);
        a.Sample(200,true,null,false,false,false,null);
        a.Sample(500,false,false,false,false,false,10);
        Assert.Null(a.GilDown);
    }

    [Fact]
    public void EstimatesExcludeMissesOtherTerritoriesAndUnknownResults()
    {
        HuntLeg[] records=[new(){Territory=1,Credited=true,TravelMs=6001},new(){Territory=1,TravelMs=4000},
            new(){Territory=2,Credited=true,TravelMs=9000},new(){Territory=1,Missed=true,TravelMs=3000},
            new(){Territory=1,Credited=true,TravelMs=5000}];
        Assert.Equal(6,HuntLeg.Estimate(records,1));
        Assert.Null(HuntLeg.Estimate(records,2));
        Assert.StartsWith("3/4",HuntLeg.Rate(records));
    }

    private static HuntLeg Trip(int sequence, int time, bool teleport = false)
    {
        var start = DateTime.UnixEpoch.AddMinutes(sequence);
        var leg = new HuntLeg { Territory = 2, Credited = true, StartUtc = start, EndUtc = start.AddSeconds(30),
            TravelMs = time, Teleports = teleport ? 1 : 0, FlightMs = 3000, LoadMs = teleport ? 2500 : 0 };
        leg.RecordCells(1, 20, 30, -10, -200);
        return leg;
    }

    [Fact]
    public void ComparisonExcludesUnknownMissedFutureAndMismatchedRoutes()
    {
        var leg = Trip(7, 10000, true);
        var history = new[] { Trip(1, 12000, true), Trip(2, 12000, true), Trip(3, 12000, true),
            Trip(4, 12000, true), Trip(5, 12000, true), Trip(6, 12000, true), Trip(8, 1000, true) };
        history[1].Missed = true;
        history[2].VisitMs = 100;
        history[3].RouteCells = null;
        history[4].EndUtc = null;
        history[5].RecordCells(1, 20, 30, 10, -200);
        Assert.Null(leg.CompareRoutes(history));
        Assert.Null(new HuntLeg { Territory = 2 }.CompareRoutes(history));
        var invalid = new HuntLeg { Territory = 2 };
        invalid.RecordCells(1, float.NaN, 30, -10, -200);
        Assert.Null(invalid.RouteCells);
    }

    [Fact]
    public void ComparisonRequiresThreeCreditsPerMethodAndMeaningfulTimeDifference()
    {
        var leg = Trip(8, 11000, true);
        var history = new List<HuntLeg> { Trip(1, 21000, true), Trip(2, 24000, true),
            Trip(3, 22000, true), Trip(4, 9000), Trip(5, 10000) };
        var partial = leg.CompareRoutes(history);
        Assert.True(partial.HasValue);
        Assert.Null(partial.Value.Faster);
        history.Add(Trip(6, 15000));
        history.Add(Trip(7, 13000));
        var match = leg.CompareRoutes(history)!.Value;
        Assert.Equal(22000, match.Usual.MedianMs);
        Assert.Equal(2500, match.Usual.LoadMedianMs);
        Assert.Equal(11500, match.Faster!.Value.MedianMs);
        Assert.Equal("Direct flight", match.Faster.Value.Method);
        history[0].TravelMs = history[1].TravelMs = 15000;
        Assert.Null(leg.CompareRoutes(history)!.Value.Faster);
    }
}
