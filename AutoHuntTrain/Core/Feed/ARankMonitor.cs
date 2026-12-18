using AutoHuntTrain.Core.Marks;
using AutoHuntTrain.Core.External;
using AutoHuntTrain.Core.Ipc;
using Dalamud.Game.ClientState.Objects.Types;
using AutoHuntTrain.Core.Travel;
using AutoHuntTrain.Core.Train;
using Dalamud.Game.Chat;
using Dalamud.Game;
using Lumina.Excel.Sheets;
using System.Threading;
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
    private readonly LocalMarkWatch local = new();
    private readonly FaloopGuest guest = new();
    private Dictionary<string, HuntMark>? englishMarks;
    private string? windowStatus;
    internal string GuestStatus => Plugin.Instance.Configuration.UseFaloopCatchUp
        ? guest.Status + windowStatus : "Faloop catch-up is off.";

    internal bool RecentlyReset(RideSite site, uint named, DateTime now)
        => Plugin.Instance.Configuration.UseFaloopCatchUp && kills.RecentlyReset(site, named, now, HuntMarkRegistry.Marks);

    internal bool PollFaloop(in Announcement plan, DateTime now, CancellationToken cancel,
        bool activeRide = false, bool pendingOnly = false)
    {
        if (!Plugin.Instance.Configuration.UseFaloopCatchUp || (pendingOnly && !guest.HasPending)) return false;
        var waiting = guest.Poll(plan, now, cancel, out var rows, activeRide);
        if (waiting) windowStatus = null;
        if (rows == null) return waiting;
        try
        {
            englishMarks ??= IndexEnglishMarks();
            if (FaloopWindows.Import(rows, englishMarks, plan, kills)) ++SightingVersion;
            windowStatus = activeRide ? " Checking shared stops against recent resets." : " No recent matching A-rank reset.";
            if (kills.Latest(plan, now, 0, out var latest, sonar: false) && latest.Source == MapReport.Faloop)
                windowStatus = $" {HuntMarkRegistry.NameOf(latest.Mark)} · {TerritoryNames.Of(latest.Zone)} · {latest.Received:HH:mm:ss} UTC.";
        }
        catch (Exception)
        {
            windowStatus = " Could not match resets to game data.";
        }
        return false;
    }

    private static Dictionary<string, HuntMark> IndexEnglishMarks()
    {
        var sheet = Svc.Data.GetExcelSheet<BNpcName>(ClientLanguage.English);
        var result = new Dictionary<string, HuntMark>(StringComparer.Ordinal);
        foreach (var mark in HuntMarkRegistry.Marks)
        {
            if (mark.Rank != HuntMarkRank.A || HuntMarkRegistry.SpawnTerritoryOf(mark.NameId) == 0) continue;
            var key = FaloopWindows.Key(GameText.NpcName(sheet, mark.NameId));
            if (key.Length > 0 && !result.TryAdd(key, mark)) result[key] = default;
        }
        return result;
    }
    internal int SightingVersion { get; private set; }
    internal string ChatStatus { get; private set; } = "Waiting for a Sonar A-rank message.";
    internal bool ReceivedDeath { get; private set; }

    internal void ClearLocalWatch() => local.Clear();

    // Called from the ledger's existing scan, including while the rider follows manually.
    // A witnessed death can corroborate the next departure. It never grants player credit.
    internal void ObserveLocal(IBattleNpc npc, uint world, uint zone, long now)
    {
        var name = npc.NameId;
        if (!HuntMarkRegistry.TryGet(name, out var mark) || mark.Rank != HuntMarkRank.A
            || HuntMarkRegistry.SpawnTerritoryOf(name) != zone) return;
        var dead = npc.IsDead || (npc.MaxHp > 0 && npc.CurrentHp == 0);
        if (local.Observe(world, zone, name, npc.GameObjectId, npc.IsTargetable && npc.CurrentHp > 0, dead, now))
            RecordLocal(world, zone, LifestreamIPC.Instance.CurrentInstance(), name, npc.GameObjectId);
    }

    internal void RecordLocal(uint world, uint zone, int instance, uint name, ulong actor)
    {
        if (actor == 0 || !Worlds.TryFindById(world, out var info) || !HuntMarkRegistry.TryGet(name, out var mark)
            || mark.Rank != HuntMarkRank.A || HuntMarkRegistry.SpawnTerritoryOf(name) != zone) return;
        if (kills.RecordMap(world, zone, Math.Max(instance, 0), name, mark.Expansion, DateTime.UtcNow, MapReport.Local))
            ++SightingVersion;
        Log.Add(new ARankReport(world, info.Name, zone, instance > 0 ? instance : null, name,
            HuntMarkRegistry.NameOf(name), DateTimeOffset.UtcNow, actor, Sonar: false));
    }

    internal bool TryLatest(in Announcement plan, DateTime now, long after, out TrainKill kill)
    {
        kill = default;
        if (!plan.IsTrain) return false;
        var settings = Plugin.Instance.Configuration;
        var expansion = ExpansionGroups.ToExpansionKind(plan.Group);
        if (!plan.CombinedTrain && !expansion.HasValue && plan.NamesTerritory)
        {
            expansion = Tasks.AutoRide.ExpansionOf(plan.TerritoryId);
            if (expansion is not (ExpansionKind.ARR or ExpansionKind.HW or ExpansionKind.SB)) return false;
        }

        return kills.Latest(plan, now, after, out kill, expansion, settings.UseSonarCatchUp, settings.UseFaloopCatchUp);
    }

    internal ARankMonitor() => Svc.Chat.ChatMessage += OnChat;
    public void Dispose()
    {
        Svc.Chat.ChatMessage -= OnChat;
        guest.Dispose();
    }

    private void OnChat(IHandleableChatMessage chat)
    {
        if (!Svc.ClientState.IsLoggedIn) return;
        var sender = FlagListener.OriginalSender(chat);
        if (sender.TextValue != "Sonar" || sender.Payloads.Any(p => p is PlayerPayload)
            || !ExternalPlugins.IsInstalled(ExternalPlugin.Sonar)) return;
        var message = FlagListener.OriginalBody(chat);
        var fullText = message.TextValue;
        if (fullText.StartsWith("Rank A: ", StringComparison.Ordinal))
            ChatStatus = "Sonar A-rank message received, but the link or mark could not be verified.";
        var links = message.Payloads.OfType<MapLinkPayload>().Take(2).ToArray();
        if (links.Length != 1) return;
        var before = string.Concat(message.Payloads.TakeWhile(p => p is not MapLinkPayload).OfType<TextPayload>().Select(p => p.Text));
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

        if (!FlagListener.ValidMap(territory, link.Map.RowId)) return;
        var channel = (XivChatType)((ushort)chat.LogKind & 0x7F);
        if (rank == HuntMarkRank.A)
        {
            var received = DateTimeOffset.UtcNow;
            ChatStatus = $"Last Sonar A rank · {received:HH:mm:ss} UTC · {(dead ? "death" : "sighting")} · {channel}";
            if (dead)
            {
                ReceivedDeath = true;
                Log.Add(new ARankReport(world.Id, world.Name, territory, instance, identified.NameId, name, received));
            }
            if (channel != XivChatType.Echo) ChatStatus += " · Use Echo for ride checks.";
        }

        if (channel != XivChatType.Echo) return;
        var site = new RideSite(world.Id, territory, link.Map.RowId, instance ?? 0, link.RawX / 1000f, link.RawY / 1000f);
        var now = DateTime.UtcNow;
        Reports.Add(site, rank, dead, now, identified.NameId);
        if (rank == HuntMarkRank.A) ++SightingVersion;
        kills.Record(site, identified.NameId, identified.Expansion, rank, dead, now);
    }
}
