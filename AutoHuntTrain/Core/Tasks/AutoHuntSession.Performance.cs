using AutoHuntTrain.Core.Stats;
using Dalamud.Game.ClientState.Conditions;
using ECommons.DalamudServices;
using FFXIVClientStructs.FFXIV.Client.Game;
using System.Numerics;

namespace AutoHuntTrain.Core.Tasks;

public sealed partial class AutoHuntSession
{
    internal int ObservedReports,ValidReports;
    internal List<HuntLeg> Legs { get; } = [];
    internal HuntLeg? Journey;
    internal ulong Watched;
    private Vector3? prior;
    private long nextSample;

    internal HuntLeg BeginTrip(uint territory, DateTime posted)
    {
        var now=DateTime.UtcNow;
        var leg=new HuntLeg
        {
            Territory=territory,World=WorldName,DataCenter=DataCenterName,StartUtc=now,
            ReportAgeSeconds=(int)Math.Clamp((now-posted).TotalSeconds,0,86400),
            Expansion=Expansion?.ToString() ?? Group?.ToString() ?? ""
        };
        if (Legs.Count>=200) Legs.RemoveAt(0);
        Legs.Add(leg);
        Watched=0;
        prior=null;
        Journey=leg;
        return leg;
    }

    internal void CloseTrip(HuntLeg leg)
    {
        leg.EndUtc??=DateTime.UtcNow;
        if (Journey!=leg) return;
        Journey=null;
        prior=null;
        Watched=0;
    }

    internal static unsafe long? Gil()
    {
        if (!Svc.ClientState.IsLoggedIn || Svc.Objects.LocalPlayer==null) return null;
        var inv=InventoryManager.Instance();
        if (inv==null) return null;
        var currency=inv->GetInventoryContainer(InventoryType.Currency);
        if (currency==null || !currency->IsLoaded) return null;
        return inv->GetGil();
    }

    internal static void TeleportAttempt()
    {
        try {Plugin.Instance?.Controller?.SessionSnapshot?.Journey?.Teleport(Gil());}
        catch { }
    }

    internal void Measure()
    {
        try
        {
            var now=Environment.TickCount64;
            if (Journey is not {} leg || now<nextSample || OwnerId==0 ||
                Svc.PlayerState.ContentId!=OwnerId || pauseStartedAtMs>0) return;
            nextSample=now+250;
            var loading=Svc.Condition[ConditionFlag.BetweenAreas] || Svc.Condition[ConditionFlag.BetweenAreas51];
            var p=Svc.Objects.LocalPlayer;
            var point=loading?null:p?.Position;
            var moving=point is {} current && prior is {} last && Vector3.DistanceSquared(current,last)>.04f;
            prior=point;
            leg.Sample(now,loading,loading?null:p?.IsDead,Svc.Condition[ConditionFlag.InFlight],
                moving,DataCenterTransferPending,leg.Teleports>0 && !loading && leg.TravelMs==null?Gil():null);
        }
        catch { /* Measurements cannot interrupt a ride. */ }
    }
}
