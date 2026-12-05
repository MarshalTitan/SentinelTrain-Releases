using AutoHuntTrain.Core.Ipc;
using AutoHuntTrain.Core.Travel;
using Dalamud.Game.ClientState.Conditions;
using ECommons.DalamudServices;

namespace AutoHuntTrain.Core;

internal static class CommunityDiagnostics
{
    private static long nextAt;
    public static void Dump()
    {
        if (Environment.TickCount64 < nextAt) return;
        nextAt = Environment.TickCount64 + 10_000;
        try
        {
            var p = Plugin.Instance; var c = p.Configuration; var s = p.Controller.SessionSnapshot;
            RunLog.Info($"Diagnostic snapshot {typeof(Plugin).Assembly.GetName().Version}: loggedIn={Svc.ClientState.IsLoggedIn}, homeWorld={Svc.PlayerState.HomeWorld.RowId}, currentWorld={Svc.PlayerState.CurrentWorld.RowId}, territory={Svc.ClientState.TerritoryType}, position={Svc.Objects.LocalPlayer?.Position}, phase={p.Controller.Progress.RidePhase}, paused={p.Controller.Paused}, party={Svc.Party.Length}, mounted={Svc.Condition[ConditionFlag.Mounted]}, combat={Svc.Condition[ConditionFlag.InCombat]}, casting={Svc.Condition[ConditionFlag.Casting]}, loading={Svc.Condition[ConditionFlag.BetweenAreas] || Svc.Condition[ConditionFlag.BetweenAreas51]}");
            if (Worlds.TryHome(out var home) && Worlds.TryCurrent(out var current))
                RunLog.Info($"Diagnostic DC evidence: home={home.DataCenterName} ({home.DataCenterId}), current={current.DataCenterName} ({current.DataCenterId}); current native world table, no logical/physical DC equivalence inferred.");
            RunLog.Info($"Diagnostic travel: LifestreamBusy={LifestreamIPC.Instance.IsBusy()}, currentInstance={LifestreamIPC.Instance.CurrentInstance()}, knownInstances={LifestreamIPC.Instance.NumberOfInstances()}, teleportMode={c.FlagTeleportMode}, acceptPartyTeleport={c.AcceptPartyTeleports}, openToOffers={p.Controller.OpenToTeleportOffers}, combined={s?.CombinedTrain}, explicitTarget={s?.ExpectedMarkCount}, creditedA={s?.RankACredited}");
            RunLog.Info($"Diagnostic feed: chatAlerts={c.ChatAlert}, geography={c.TrainListView}, kinds={c.FeedKind}, suspended={c.SuspendAutoJoin}, autoS={c.AutoJoinSRanks}, allowedDCs={string.Join(",", c.AllowedDataCenters)}, feedCount={p.Feed.Count}; dutyFlags={Svc.Condition[ConditionFlag.BoundByDuty]}/{Svc.Condition[ConditionFlag.BoundByDuty56]}/{Svc.Condition[ConditionFlag.BoundByDuty95]}");
            foreach (var a in ZoneAetherytes.TeleportableIn(Svc.ClientState.TerritoryType).Span)
                RunLog.Info($"Diagnostic aetheryte: {a.Id} {a.Name}, position={a.Position}, attuned={ZoneAetherytes.IsAttuned(a.Id)}, userExtraCostMeters={Math.Clamp(c.ExtraAetheryteCosts.GetValueOrDefault(a.Id), 0, 2000)}");
        }
        catch (Exception ex) { RunLog.Warning(ex, "Diagnostic snapshot unavailable; no automation state was changed."); }
    }
}
