using System.IO;
using System.Globalization;
using System.Numerics;
using System.Text.Json;
using AutoHuntTrain.Core.Game;
using AutoHuntTrain.Core.Marks;
using AutoHuntTrain.Core.Localization;
using AutoHuntTrain.Core.Travel;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.ClientState.Objects.Types;
using ECommons;
using ECommons.Automation;
using ECommons.DalamudServices;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using FFXIVClientStructs.FFXIV.Client.Game.Object;
using Lumina.Excel.Sheets;

namespace AutoHuntTrain.Core.Conducting;

// Framework-thread host. It never moves, changes instance, issues player searches or buys anything.
// The owning plugin supplies the common acquisition guard and calls Tick/Stop on its lifecycle.
internal sealed class ConductorBoard : IDisposable
{
    private readonly string savedInput;
    private ConductorProgress progress = new();
    private ConductorPlan? reviewed;
    private string reviewedJson = string.Empty;
    private bool disposed;
    private bool frozenAutoAdvance;
    private long lastAnnounce = long.MinValue;
    private string status = Loc.T(L.Conductor.Initial);

    public ConductorBoard(string configDirectory)
    {
        savedInput = Path.Combine(configDirectory, "conductor-reviewed-scouts.json");
        try
        {
            var file = new FileInfo(savedInput);
            if (file.Exists && file.Length <= ConductorPlan.MaximumJsonBytes) InputJson = File.ReadAllText(savedInput);
        }
        catch (Exception ex) { RunLog.Warning(ex, "Conductor: saved scout text could not be read; review required"); }
    }

    public string InputJson { get; set; } = "{\n  \"schema\": 1,\n  \"worldId\": 0,\n  \"stops\": [{ \"nameId\": 0, \"territoryId\": 0, \"instance\": 0, \"mapX\": 1.0, \"mapY\": 1.0 }]\n}";
    public bool AutoAdvance { get; set; }
    public string ChannelCommand { get; set; } = "/echo";
    public Func<bool> AcquisitionAllowed { get; set; } = static () => false;
    public bool Active => progress.Active;
    public bool ReviewRequired => reviewed is null || progress.ReviewRequired;
    public ConductorRefusal LastRefusal { get; private set; }
    public string Status => status;
    public ConductorStop? Current => progress.Current;
    public Guid? PlanId => reviewed?.Id;
    public int StopIndex => progress.Index;
    public int StopCount => reviewed?.Stops.Count ?? 0;
    public string Preview => reviewed is not { } plan ? string.Empty : string.Join('\n',
        new[] { Loc.T(L.Conductor.RouteDescription), Loc.T(L.Conductor.PreviewSummary, plan.WorldId, plan.Stops.Count, plan.EstimatedGroundDistance) }
            .Concat(plan.Stops.Select((stop, i) => Loc.T(L.Conductor.PreviewStop, i + 1, stop.Zone, InstanceSuffix(stop.Instance), stop.Name, stop.MapX, stop.MapY))));

    public bool TryReview(string json)
    {
        if (disposed || Active) return Refuse(ConductorRefusal.Active);
        InputJson = json;
        reviewed = null;
        ConductorPlan? plan;
        try
        {
            if (!ConductorPlan.TryReview(json, world => Worlds.TryFindById(world, out _), Resolve, out plan, out var reason)) return Refuse(reason);
        }
        catch (Exception ex) { RunLog.Warning(ex, "Conductor: live scout validation is unavailable"); return Refuse(ConductorRefusal.InvalidStop); }
        reviewed = plan; reviewedJson = json; progress = new(); LastRefusal = ConductorRefusal.None;
        status = Loc.T(L.Conductor.Reviewed);
        // Only reviewed source text is saved. Neither an active lease nor automatic progression is restored on load.
        string? temporary = null;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(savedInput)!);
            temporary = savedInput + "." + Guid.NewGuid().ToString("N") + ".tmp";
            File.WriteAllText(temporary, json);
            File.Move(temporary, savedInput, true);
        }
        catch (Exception ex) { RunLog.Warning(ex, "Conductor: reviewed route is usable this session but could not be saved"); }
        finally
        {
            if (temporary is not null)
                try { File.Delete(temporary); } catch { /* A leftover text file never reactivates a route. */ }
        }
        return true;
    }

    public bool Activate()
    {
        if (disposed || reviewed is null || ReviewRequired || InputJson != reviewedJson) return Refuse(ConductorRefusal.ReviewRequired);
        try
        {
            if (!AcquisitionAllowed() || Plugin.Instance.Controller.Running || Plugin.Instance.Configuration.IsAutoJoinActive()
                || Plugin.Instance.PartyFinderListing.Busy) return Refuse(ConductorRefusal.Busy);
        }
        catch (Exception ex) { RunLog.Warning(ex, "Conductor: acquisition state is unknown"); return Refuse(ConductorRefusal.Busy); }
        if (!progress.Activate(reviewed, Context(), Environment.TickCount64)) return Refuse(progress.Refusal);
        frozenAutoAdvance = AutoAdvance; LastRefusal = ConductorRefusal.None; UpdateGuide();
        return true;
    }

    public void Stop()
    {
        progress.Stop();
        status = Loc.T(L.Conductor.Stopped);
    }

    public void Tick()
    {
        if (disposed || !Active) return;
        var context = Context();
        if (!progress.Validate(context, Environment.TickCount64)) { Refuse(progress.Refusal); return; }
        progress.Observe(context, Observe(context), frozenAutoAdvance && AutoAdvance, Environment.TickCount64);
        if (progress.Refusal == ConductorRefusal.Completed) { LastRefusal = progress.Refusal; status = Loc.T(L.Conductor.Completed); }
        else UpdateGuide();
    }

    public bool Next(bool markDefeated = false)
    {
        if (disposed || !progress.Next(Context(), markDefeated, Environment.TickCount64)) return Refuse(progress.Refusal);
        LastRefusal = progress.Refusal;
        if (progress.Active) UpdateGuide(); else status = Loc.T(L.Conductor.Completed);
        return true;
    }

    // Only this explicit button invokes chat. Tick and automatic progression never announce anything.
    public unsafe bool Announce()
    {
        if (disposed || !progress.Validate(Context(), Environment.TickCount64)) return Refuse(progress.Refusal);
        var context = Context();
        if (!context.Ready || Current is not { } stop) return Refuse(ConductorRefusal.Busy);
        var text = ConductorRelayText.Build(ChannelCommand, stop.Name, stop.Instance);
        if (text is null) return Refuse(ConductorRefusal.InvalidChannel);
        var now = Environment.TickCount64;
        if (lastAnnounce != long.MinValue && (now < lastAnnounce || now - lastAnnounce < 1000)) return Refuse(ConductorRefusal.Throttled);
        // Consume this explicit attempt before calling any external/native adapter. Failed replies are not retried.
        lastAnnounce = now;
        if (!MapFlag.TrySetFlag(stop.TerritoryId, new Vector2(stop.MapX, stop.MapY))) return Refuse(ConductorRefusal.DispatchFailed);
        var agent = AgentMap.Instance();
        if (Context() != context || !progress.Validate(context, now) || Current != stop || agent is null || agent->FlagMarkerCount != 1) return Refuse(ConductorRefusal.IdentityChanged);
        ref var flag = ref agent->FlagMapMarkers[0];
        if (flag.TerritoryId != stop.TerritoryId || flag.MapId != Svc.Data.GetExcelSheet<TerritoryType>().GetRowOrDefault(stop.TerritoryId)?.Map.RowId
            || Math.Abs(flag.XFloat - stop.WorldX) > 0.02f || Math.Abs(flag.YFloat - stop.WorldZ) > 0.02f)
            return Refuse(ConductorRefusal.DispatchFailed);
        try
        {
            Chat.SendMessage(Chat.SanitiseText(text));
            status = Loc.T(L.Conductor.Announced);
            LastRefusal = ConductorRefusal.None;
            return true;
        }
        catch (Exception ex) { RunLog.Warning(ex, "Conductor: announcement reply failed; no automatic retry"); return Refuse(ConductorRefusal.DispatchFailed); }
    }

    public unsafe bool CaptureTarget()
    {
        if (disposed || Active) return Refuse(ConductorRefusal.Active);
        var context = Context();
        if (!context.Ready || Svc.Targets.Target is not IBattleNpc npc || !HuntCandidate(npc) || npc.CurrentHp == 0 || npc.IsDead
            || !HuntMarkRegistry.TryGet(npc.NameId, out var mark) || mark.Rank != HuntMarkRank.A || mark.TerritoryId != context.Territory
            || Svc.Data.GetExcelSheet<TerritoryType>().GetRowOrDefault(context.Territory)?.Map.ValueNullable is not { } map
            || map.SizeFactor == 0) return Refuse(ConductorRefusal.InvalidStop);
        var scale = map.SizeFactor / 100f;
        float Project(float value, int offset) => 41f / scale * ((value + offset) * scale + 1024f) / 2048f + 1;
        InputJson = JsonSerializer.Serialize(new
        {
            schema = 1, worldId = context.World,
            stops = new[] { new { nameId = npc.NameId, territoryId = context.Territory, instance = context.Instance,
                mapX = Project(npc.Position.X, map.OffsetX), mapY = Project(npc.Position.Z, map.OffsetY) } },
        }, new JsonSerializerOptions { WriteIndented = true });
        reviewed = null; reviewedJson = string.Empty;
        status = Loc.T(L.Conductor.Captured);
        return true;
    }

    // Inspection only: no callback, confirmation, purchase, travel or inferred icon-to-currency mapping.
    public unsafe string CurrencyPreview()
    {
        if (disposed || !Svc.ClientState.IsLoggedIn || !GenericHelpers.TryGetAddonByName<FFXIVClientStructs.FFXIV.Component.GUI.AtkUnitBase>("ShopExchangeCurrency", out var addon)
            || !GenericHelpers.IsAddonReady(addon) || !addon->IsVisible) return Loc.T(L.Conductor.OpenCurrencyShop);
        var shop = AgentShop.Instance();
        if (shop is null || !shop->IsAgentActive() || shop->ItemReceiveCount is < 1 or > 60 || shop->ItemCostCount is < 1 or > 180
            || shop->ItemCostCount < shop->ItemReceiveCount * 3 || shop->ItemReceive == null || shop->ItemCost == null)
            return Loc.T(L.Conductor.CurrencyUnavailable);
        var lines = new List<string> { Loc.T(L.Conductor.CurrencyReadOnly) };
        for (var i = 0; i < Math.Min(shop->ItemReceiveCount, 20); i++)
        {
            ref var item = ref shop->ItemReceive[i];
            if (item.ItemId == 0 || item.ItemCount == 0) continue;
            var costs = new List<string>();
            for (var slot = 0; slot < 3; slot++)
            {
                ref var cost = ref shop->ItemCost[i * 3 + slot];
                if (cost.ItemId != 0 && cost.ItemCount > 0) costs.Add(Loc.T(L.Conductor.CurrencyCost, cost.ItemId, cost.ItemCount));
            }
            if (costs.Count > 0) lines.Add(Loc.T(L.Conductor.CurrencyRow, item.ItemId, item.ItemCount, string.Join(" + ", costs)));
        }
        return string.Join('\n', lines);
    }

    private static ConductorStop? Resolve(ConductorScout scout)
    {
        if (!HuntMarkRegistry.TryGet(scout.NameId, out var mark) || mark.Rank != HuntMarkRank.A || mark.TerritoryId != scout.TerritoryId
            || Svc.Data.GetExcelSheet<TerritoryType>().GetRowOrDefault(scout.TerritoryId)?.Map.ValueNullable is not { } map
            || map.SizeFactor == 0 || scout.MapX > 1 + 4100f / map.SizeFactor || scout.MapY > 1 + 4100f / map.SizeFactor
            || !MapCoordinates.TryToWorld(scout.TerritoryId, new Vector2(scout.MapX, scout.MapY), out var point)) return null;
        return new(scout.NameId, scout.TerritoryId, scout.Instance, scout.MapX, scout.MapY, point.X, point.Z,
            HuntMarkRegistry.NameOf(scout.NameId), TerritoryNames.Of(scout.TerritoryId));
    }

    internal static ConductorContext ReadContext() => Context();
    private static unsafe ConductorContext Context()
    {
        var state = UIState.Instance();
        var instance = state is null ? -1 : (int)state->PublicInstance.InstanceId;
        return new(Svc.ClientState.IsLoggedIn, Svc.PlayerState.ContentId, Svc.PlayerState.HomeWorld.RowId, Svc.PlayerState.CurrentWorld.RowId,
            Svc.ClientState.TerritoryType, instance, Svc.Objects.LocalPlayer is not null && instance is >= 0 and <= 9
                && !GenericHelpers.IsOccupied() && !Svc.Condition[ConditionFlag.BoundByDuty] && !Svc.Condition[ConditionFlag.BoundByDuty56]
                && !Svc.Condition[ConditionFlag.BoundByDuty95]);
    }

    private ConductorObservation? Observe(ConductorContext context)
    {
        if (!progress.AtCurrent(context) || Current is not { } stop) return null;
        ConductorObservation? found = null;
        foreach (var gameObject in Svc.Objects)
        {
            if (gameObject is not IBattleNpc npc || !HuntCandidate(npc) || npc.NameId != stop.NameId || npc.GameObjectId == 0
                || Vector2.DistanceSquared(new(npc.Position.X, npc.Position.Z), new(stop.WorldX, stop.WorldZ)) > 150 * 150) continue;
            if (found is not null) return null; // More than one candidate never chooses an arbitrary corpse.
            found = new(npc.GameObjectId, npc.NameId, context.Territory, context.Instance, npc.Position.X, npc.Position.Z, npc.CurrentHp, npc.IsDead);
        }
        return found;
    }

    private static unsafe bool HuntCandidate(IBattleNpc npc)
    {
        if (npc.Address == IntPtr.Zero) return false;
        var native = (FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject*)npc.Address;
        return native->BattleNpcSubKind == BattleNpcSubKind.Combatant && native->FateId == 0;
    }

    private void UpdateGuide()
    {
        if (Current is { } stop) status = Loc.T(L.Conductor.Guide, progress.Index + 1, StopCount, stop.Name, stop.Zone, InstanceSuffix(stop.Instance), stop.MapX, stop.MapY);
    }
    private static string InstanceSuffix(int instance) => instance > 0 ? Loc.T(L.Conductor.InstanceSuffix, instance) : string.Empty;
    private bool Refuse(ConductorRefusal reason) { LastRefusal = reason; status = Loc.T(L.Conductor.Refused, Loc.T(L.Conductor.Reasons[(int)reason])); return false; }
    public void Dispose() { disposed = true; progress.Stop(); }
}
