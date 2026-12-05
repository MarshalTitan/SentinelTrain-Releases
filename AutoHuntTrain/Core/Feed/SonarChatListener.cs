using AutoHuntTrain.Core.Marks;
using AutoHuntTrain.Core.Travel;
using Dalamud.Game.Text;
using Dalamud.Game.Chat;
using Dalamud.Game.Text.SeStringHandling.Payloads;
using Dalamud.Plugin.Services;
using ECommons.DalamudServices;
using System.Numerics;

namespace AutoHuntTrain.Core.Feed;

// Sonar has no registered relay IPC in the inspected primary source. Its exact typed chat links support a narrower
// manual feed. Chat omits source report age: these entries MUST NEVER authorize automatic travel or kill receipts.
internal sealed class SonarChatListener(Action<HuntAlertMessage> accept) : IDisposable
{
    public void Start() => Svc.Chat.ChatMessage += OnChat;
    public void Dispose() => Svc.Chat.ChatMessage -= OnChat;
    private void OnChat(IHandleableChatMessage chat)
    {
        if (!Plugin.Instance.Configuration.SonarManualFeed || !Svc.ClientState.IsLoggedIn
            || ((ushort)chat.LogKind & 0x7F) != (ushort)XivChatType.Echo || chat.Sender.TextValue != "Sonar"
            || !Svc.PluginInterface.InstalledPlugins.Any(p => p.IsLoaded && p.InternalName == "SonarPlugin" && p.Version.ToString() == "15.757.0.1")) return;
        var links = chat.Message.Payloads.OfType<MapLinkPayload>().ToArray();
        if (links.Length != 1) return;
        var link = links[0];
        var before = string.Concat(chat.Message.Payloads.TakeWhile(p => p is not MapLinkPayload).OfType<TextPayload>().Select(p => p.Text));
        if (!SonarChatText.TryName(before, out var name) || !SonarChatText.TryWorld(chat.Message.TextValue, out var worldName)
            || !Worlds.TryFind(worldName, out var world) || !world.Name.Equals(worldName, StringComparison.OrdinalIgnoreCase)) return;
        HuntMark? match = null;
        foreach (var mark in HuntMarkRegistry.Marks)
        {
            if (mark.Rank != HuntMarkRank.S || mark.TerritoryId != link.TerritoryType.RowId
                || !HuntMarkRegistry.NameOf(mark.NameId).Equals(name, StringComparison.OrdinalIgnoreCase)) continue;
            if (match is not null) return;
            match = mark;
        }
        if (match is not { } found) return; // No inferred SS, B, FATE or fuzzy creature identity.
        var instance = 0;
        for (var i = 1; i <= 9; i++)
            if (chat.Message.TextValue.Contains((char)((int)SeIconChar.Instance1 + i - 1))) { if (instance != 0) return; instance = i; }
        var kind = found.Expansion switch { ExpansionKind.ARR => "ARR", ExpansionKind.HW => "HW", ExpansionKind.SB => "SB", ExpansionKind.ShB => "SHB", ExpansionKind.EW => "EW", _ => "DT" };
        var now = DateTimeOffset.UtcNow;
        accept(new HuntAlertMessage("Sonar chat: source report time unavailable; manual S-Hunt only. " + chat.Message.TextValue,
            "srank", kind, world.Id, Svc.PlayerState.CurrentWorld.RowId, 0, 0, now, now.ToUnixTimeSeconds(),
            0, link.TerritoryType.RowId, instance, new Vector2(link.XCoord, link.YCoord), found.NameId));
    }
}
