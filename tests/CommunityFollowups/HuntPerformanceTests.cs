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
        Assert.Equal(7,HuntLeg.Estimate(records,1));
        Assert.Null(HuntLeg.Estimate(records,2));
        Assert.StartsWith("3/4",HuntLeg.Rate(records));
    }
}
