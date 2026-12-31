using System;
using System.Collections.Generic;
using System.Linq;

namespace AutoHuntTrain.Core.Stats;

// Only completed trips can inform the loading budget. Unknown wall-clock gaps, wallet reads,
// or results cannot become zero-duration trips, savings or missed marks.
[Serializable]
public sealed class HuntLeg
{
    public DateTime StartUtc { get; set; }
    public DateTime? EndUtc { get; set; }
    public uint Territory { get; set; }
    // Coarse cells remain in the existing local history. No exact positions or object IDs.
    public string? RouteCells { get; set; }
    public int? ReportAgeSeconds { get; set; }
    public string World { get; set; }="";
    public string DataCenter { get; set; }="";
    public string Expansion { get; set; }="";
    public int? TravelMs { get; set; }
    public int LoadMs { get; set; }
    public int VisitMs { get; set; }
    public int FlightMs { get; set; }
    public int GroundMs { get; set; }
    public int Teleports { get; set; }
    public long? GilDown { get; set; }
    public int Deaths { get; set; }
    public int Revivals { get; set; }
    public double? ArrivalHp { get; set; }
    public bool Tagged { get; set; }
    public bool Credited { get; set; }
    public bool Missed { get; set; }
    public string Evidence { get; set; }="";
    public int? Allied { get; set; }
    public int? Centurio { get; set; }
    public int? Nuts { get; set; }
    private bool? dead;
    private long? priceBefore;
    private long last,tracked;
    private bool loading;
    private bool port;

    internal string Method=>Teleports>0 ? "Teleport request" : FlightMs>0 ? "Direct flight" :
        GroundMs>0 ? "Ground" : "Unknown";
    internal bool Resolved=>Credited || Missed;
    internal string Reason=>!string.IsNullOrWhiteSpace(Evidence) ? Evidence :
        Deaths>0 ? "Character death observed" : VisitMs>=30000 ? "World visit over 30s" :
        LoadMs>=15000 ? "Loading over 15s" : ReportAgeSeconds>=90 ? "Report over 90s old" : "Unknown";

    internal void Teleport(long? gil)
    {
        Teleports++;
        priceBefore=gil;
        port=true;
        loading=false;
    }
    internal void Sample(long now,bool zone,bool? down,bool flying,bool moving,bool visiting,long? gil)
    {
        var delta=last==0?0:now-last;
        last=now;
        if (down!=null)
        {
            if (down==true && dead==false) Deaths++;
            if (down==false && dead==true) Revivals++;
            dead=down;
        }
        if (TravelMs!=null) return;
        if (delta>0 && delta<2000)
        {
            var ms=(int)delta;
            if (zone) LoadMs+=ms;
            else if (visiting) VisitMs+=ms;
            else if (moving && flying) FlightMs+=ms;
            else if (moving) GroundMs+=ms;
        }
        if (zone && port) { loading=true; tracked=now; }
        if (!zone && loading && port && now-tracked<=10000 && gil.HasValue)
        {
            if (priceBefore is {} before && before>=gil.Value)
                GilDown=GilDown.GetValueOrDefault()+before-gil.Value;
            port=false;
        }
    }
    internal void Arrive(DateTime now,double? hp)
    {
        var ms=(now-StartUtc).TotalMilliseconds;
        if (TravelMs==null && ms is >=0 and <7200000) TravelMs=(int)ms;
        if (hp is >0 and <=100 && ArrivalHp==null) ArrivalHp=hp;
    }
    internal static string Rate(IEnumerable<HuntLeg> legs)
    {
        int n=0,c=0;
        foreach(var r in legs) if (r.Resolved) { n++; if (r.Credited)c++; }
        return n==0?"Unknown":$"{c}/{n} · {(double)c/n:P0}";
    }

    internal void RecordCells(uint origin, float x, float z, float flagX, float flagZ)
    {
        static bool Valid(float point) => float.IsFinite(point) && Math.Abs(point) <= 4096;
        if (origin == 0 || Territory == 0 || !Valid(x) || !Valid(z) || !Valid(flagX) || !Valid(flagZ))
            return;
        static int Cell(float p) => (int)Math.Floor(p / 100.0);
        RouteCells = FormattableString.Invariant($"{origin}.{Cell(x)}.{Cell(z)}.{Territory}.{Cell(flagX)}.{Cell(flagZ)}");
    }

    internal readonly record struct Timing(string Method, int Count, int MedianMs, int LoadMedianMs);
    internal readonly record struct Comparison(Timing Usual, Timing? Faster);

    // Compare this journey only with earlier, finished and credited trips between the
    // same cells. Exclude world transfers and unobserved modes. This never selects a route.
    internal Comparison? CompareRoutes(IEnumerable<HuntLeg> history)
    {
        if (string.IsNullOrEmpty(RouteCells) || StartUtc == default || VisitMs > 0 || (Teleports > 0 && LoadMs <= 0) || Method == "Unknown")
            return null;
        var estimates = history.Where(x => x.RouteCells == RouteCells && x.Territory == Territory &&
            x.StartUtc < StartUtc && x.EndUtc is { } ended && ended <= StartUtc &&
            x.Credited && !x.Missed && x.VisitMs == 0 && x.TravelMs is > 0 and < 7200000 &&
            x.Method != "Unknown" && (x.Teleports == 0 || x.LoadMs > 0))
            .OrderByDescending(x => x.StartUtc)
            .GroupBy(x => x.Method)
            .Select(g => g.Take(15).ToArray())
            .Where(g => g.Length >= 3)
            .Select(g => new Timing(g[0].Method, g.Length, Median(g.Select(x => x.TravelMs!.Value)),
                Median(g.Select(x => x.LoadMs))))
            .OrderBy(x => x.MedianMs).ToArray();
        var basis = estimates.FirstOrDefault(x => x.Method == Method);
        if (basis.Count == 0) return null;
        var best = estimates[0];
        var difference = basis.MedianMs - best.MedianMs;
        return new Comparison(basis, difference >= Math.Max(5000, basis.MedianMs * 0.15) ? best : null);
    }

    private static int Median(IEnumerable<int> values)
    {
        var a = values.Order().ToArray();
        return (int)(((long)a[(a.Length - 1) / 2] + a[a.Length / 2]) / 2);
    }

    // A recent session median resists a single unrelated loading stall. Never infer
    // zero load time from missing evidence or combine world visits with teleports.
    internal static double LoadingSeconds(IEnumerable<HuntLeg>? legs, uint territory)
    {
        if (legs == null || territory == 0) return 10;
        var loads = legs.Where(x => x.Territory == territory && x.EndUtc.HasValue && x.Credited && !x.Missed
            && x.Deaths == 0 && x.VisitMs == 0 && x.Teleports == 1 && x.LoadMs > 0 && x.TravelMs >= x.LoadMs)
            .OrderByDescending(x => x.StartUtc).Take(7).Select(x => x.LoadMs).ToArray();
        return loads.Length < 2 ? 10 : Median(loads) / 1000d;
    }

    internal static int? Estimate(IEnumerable<HuntLeg> legs,uint territory)
    {
        var arr=legs.Where(x=>x.Credited && x.Territory==territory && x.TravelMs>0)
            .OrderByDescending(x=>x.StartUtc).Take(15).Select(x=>x.TravelMs!.Value).Order().ToArray();
        return arr.Length<2?null:(int)Math.Ceiling(Median(arr)/1000d);
    }
}
