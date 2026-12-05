using AutoHuntTrain.Core.Marks;
using AutoHuntTrain.Core.Travel;
using Dalamud.Game.Chat;
using Dalamud.Game.Text;
using Dalamud.Game.Text.SeStringHandling.Payloads;
using Dalamud.Plugin.Services;
using ECommons.DalamudServices;

namespace AutoHuntTrain.Core.Feed;

internal sealed class ARankMonitor : IDisposable
{
    internal ARankReportLog Log { get; } = new();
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
        if (!SonarChatText.TryDeath(before, fullText, out var name, out var worldName)
            || !Worlds.TryFind(worldName, out var world) || !world.Name.Equals(worldName, StringComparison.OrdinalIgnoreCase)) return;

        var territory = links[0].TerritoryType.RowId;
        HuntMark? found = null;
        foreach (var mark in HuntMarkRegistry.Marks)
        {
            if (mark.Rank != HuntMarkRank.A || mark.TerritoryId != territory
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

        Log.Add(new ARankReport(world.Id, world.Name, territory, instance, identified.NameId, name, DateTimeOffset.UtcNow));
    }
}
