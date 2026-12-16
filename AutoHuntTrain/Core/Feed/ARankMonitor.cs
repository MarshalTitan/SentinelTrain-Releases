using AutoHuntTrain.Core.Marks;
using AutoHuntTrain.Core.Travel;
using AutoHuntTrain.Core.Train;
using Dalamud.Game.Chat;
using Dalamud.Game.Text;
using Dalamud.Game.Text.SeStringHandling.Payloads;
using Dalamud.Plugin.Services;
using ECommons.DalamudServices;

namespace AutoHuntTrain.Core.Feed;

internal sealed class ARankMonitor : IDisposable
{
    internal RideReports Reports { get; } = new();
    internal ARankReportLog Log { get; } = new();
    private readonly TrainKillLog kills = new();

    internal bool TryLatest(in Announcement plan, DateTime now, long after, out TrainKill kill)
    {
        kill = default;
        if (!plan.IsTrain || !Plugin.Instance.Configuration.UseSonarCatchUp) return false;
        var expansion = ExpansionGroups.ToExpansionKind(plan.Group);
        if (!expansion.HasValue && plan.NamesTerritory)
        {
            expansion = Tasks.AutoRide.ExpansionOf(plan.TerritoryId);
            if (expansion is not (ExpansionKind.ARR or ExpansionKind.HW or ExpansionKind.SB)) return false;
        }

        return kills.Latest(plan.World.Id, expansion, plan.EarliestStartAtUtc, plan.StartAtUtc, now, after, out kill);
    }

    internal ARankMonitor() => Svc.Chat.ChatMessage += OnChat;
    public void Dispose() => Svc.Chat.ChatMessage -= OnChat;

    private void OnChat(IHandleableChatMessage chat)
    {
        if (!Svc.ClientState.IsLoggedIn || chat.Sender.TextValue != "Sonar"
            || !Svc.PluginInterface.InstalledPlugins.Any(p => p.InternalName == "SonarPlugin" && p.IsLoaded)) return;
        var message = chat.Message;
        var links = message.Payloads.OfType<MapLinkPayload>().Take(2).ToArray();
        if (links.Length != 1) return;
        var before = string.Concat(message.Payloads.TakeWhile(p => p is not MapLinkPayload).OfType<TextPayload>().Select(p => p.Text));
        var fullText = message.TextValue;
        if (!SonarChatText.TryReport(before, fullText, out var name, out var worldName, out var rankS, out var dead)
            || !Worlds.TryFind(worldName, out var world) || !world.Name.Equals(worldName, StringComparison.OrdinalIgnoreCase)) return;

        var link = links[0];
        var territory = link.TerritoryType.RowId;
        var rank = rankS ? HuntMarkRank.S : HuntMarkRank.A;
        HuntMark? found = null;
        foreach (var mark in HuntMarkRegistry.Marks)
        {
            if (mark.Rank != rank || HuntMarkRegistry.SpawnTerritoryOf(mark.NameId) != territory
                || !HuntMarkRegistry.NameOf(mark.NameId).Equals(name, StringComparison.OrdinalIgnoreCase)) continue;
            if (found.HasValue) return;
            found = mark;
        }

        if (found is not { } identified) return;
        int? instance = null;
        for (int i = 1; i <= 9; ++i)
        {
            if (!fullText.Contains((char)((int)SeIconChar.Instance1 + i - 1))) continue;
            if (instance.HasValue) return;
            instance = i;
        }

        // Keep the regional death history independent of the stricter rider input.
        if (dead && rank == HuntMarkRank.A)
            Log.Add(new ARankReport(world.Id, world.Name, territory, instance, identified.NameId, name, DateTimeOffset.UtcNow));

        if (((ushort)chat.LogKind & 0x7F) != (ushort)XivChatType.Echo
            || chat.Sender.Payloads.Any(p => p is PlayerPayload) || !FlagListener.ValidMap(territory, link.Map.RowId)) return;
        var site = new RideSite(world.Id, territory, link.Map.RowId, instance ?? 0, link.RawX / 1000f, link.RawY / 1000f);
        var now = DateTime.UtcNow;
        Reports.Add(site, rank, dead, now);
        kills.Record(site, identified.NameId, identified.Expansion, rank, dead, now);
    }
}
