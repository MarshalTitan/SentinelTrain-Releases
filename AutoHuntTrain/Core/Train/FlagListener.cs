using AutoHuntTrain.Core.Travel;
using AutoHuntTrain.Core.Marks;
using Dalamud.Game.Chat;
using Dalamud.Game.Text;
using Dalamud.Game.Text.SeStringHandling;
using Dalamud.Game.Text.SeStringHandling.Payloads;
using Dalamud.Plugin.Services;
using ECommons.DalamudServices;
using Lumina.Excel.Sheets;

namespace AutoHuntTrain.Core.Train;

// One map flag heard in chat. World X and Z come straight from the link; the height is unknown until the zone's mesh
// is asked. Instance is 0 when neither the text nor the link named one, and InstanceFromLink says only the link did.
public readonly record struct FlagPost(
    DateTime PostedAtUtc,
    string SenderName,
    uint SenderWorldId,
    XivChatType ChatType,
    uint TerritoryId,
    uint MapId,
    float WorldX,
    float WorldZ,
    float MapX,
    float MapY,
    int Instance,
    bool InstanceFromLink,
    string Message)
{
    internal LinkReview? Review { get; init; }
    internal RideSite Site => new(ObservedWorldId, TerritoryId, MapId, Instance, WorldX, WorldZ);
    public uint ObservedWorldId { get; init; }
    internal uint ObservedTerritoryId { get; init; }
    internal int ObservedInstance { get; init; }

    // Conductors post each flag twice within a moment, in Shout and in Yell for one, and again minutes later for
    // latecomers or by mistake (issue #10); a copy lands within half a map unit of the first. The ride only compares a
    // post with the stop it is following, waiting on or last reached, and a train never flags those spots again, so
    // the check needs no time window.
    private const float RepeatMapTolerance = 0.5f;

    public bool NamesInstance => Instance > 0;

    public bool NamesInstanceInText => NamesInstance && !InstanceFromLink;

    public bool Repeats(in FlagPost earlier)
        => TerritoryId == earlier.TerritoryId
        && Instance == earlier.Instance
        && MathF.Abs(MapX - earlier.MapX) <= RepeatMapTolerance
        && MathF.Abs(MapY - earlier.MapY) <= RepeatMapTolerance;
}

// A chat line with no map link, heard only while someone listens for them.
public readonly record struct SpokenLine(string SenderName, uint SenderWorldId, XivChatType ChatType, string Text);

// Hears every map flag posted in the hunt channels on the current world and keeps the last few, so a conductor can
// be picked from the players who post flags and a ride can pick up the flag posted just before it started. Chat
// arrives on the framework thread, and so does every reader.
internal sealed class FlagListener : IDisposable
{
    public const int Capacity = 32;

    private const uint OpenWorldIntendedUse = 1;
    // A raw link coordinate is the world coordinate times this.
    private const float RawCoordinateScale = 1000f;
    // Older chat APIs packed the source and target into the high bits of the kind; masking them off costs nothing.
    private const ushort ChatKindMask = 0x7F;

    // Hub zones with no open-world use where trains are still called and flagged.
    private static readonly uint[] hubTerritoryIds = [1024, 682, 739, 759, 635, 659, 478];

    private readonly RideCalls calls = new();
    private readonly Queue<FlagPost> reviewing = new();
    private FlagPost? transfer;
    internal ConductorIdentity RidingConductor { get; set; } = ConductorIdentity.None;
    private readonly FlagPost[] posts = new FlagPost[Capacity];
    private readonly IChatGui.OnHandleableChatMessageDelegate onChatMessage;
    private int start;
    private int count;
    private int version;
    private uint checkedTerritoryId = uint.MaxValue;
    private bool checkedTerritoryIsHunt;

    public event Action<FlagPost>? Posted;

    // Lines without a map link in Shout, Yell, Say and party chat, from any zone.
    public event Action<SpokenLine>? Spoken;

    public FlagListener()
    {
        onChatMessage = OnChatMessage;
        Svc.Chat.ChatMessage += onChatMessage;
    }

    public void Dispose()
    {
        Svc.Chat.ChatMessage -= onChatMessage;
        Reset();
    }

    internal void Reset()
    {
        Svc.Framework.Update -= PublishReviewed;
        reviewing.Clear();
        transfer = null;
        calls.Clear();
        Array.Clear(posts);
        start = count = 0;
        version++;
    }

    public int Count => count;

    // Bumps on every post, so a view rebuilds what it derives from the ring only when the ring changed.
    public int Version => version;

    public FlagPost FromNewest(int index) => posts[(start + count - 1 - index) % Capacity];

    public bool TryLatestBy(in ConductorIdentity sender, out FlagPost post)
    {
        for (var index = 0; index < count; index++)
        {
            var candidate = FromNewest(index);
            if (!sender.Matches(candidate) || candidate.ObservedWorldId != Svc.PlayerState.CurrentWorld.RowId
                || !Listening(candidate.ChatType) || candidate.Review is not { Withdrawn: false })
            {
                continue;
            }

            post = candidate;
            return true;
        }

        post = default;
        return false;
    }

    // Every distinct poster, newest first; the destination should hold Capacity entries.
    public int RecentSenders(Span<ConductorIdentity> destination)
    {
        var written = 0;
        for (var index = 0; index < count && written < destination.Length; index++)
        {
            var post = FromNewest(index);
            var identity = new ConductorIdentity(post.SenderName, post.SenderWorldId);
            if (Contains(destination[..written], identity))
            {
                continue;
            }

            destination[written++] = identity;
        }

        return written;
    }

    private static bool Contains(ReadOnlySpan<ConductorIdentity> identities, in ConductorIdentity identity)
    {
        for (var index = 0; index < identities.Length; index++)
        {
            if (identities[index].SameAs(identity))
            {
                return true;
            }
        }

        return false;
    }

    private void OnChatMessage(IHandleableChatMessage message)
    {
        var chatType = (XivChatType)((ushort)message.LogKind & ChatKindMask);
        var listening = Listening(chatType) && InHuntTerritory();
        var hearingSpoken = listening || (Spoken is not null
            && chatType is XivChatType.Party or XivChatType.CrossParty);
        if (!listening && !hearingSpoken)
        {
            return;
        }

        // Use the game's typed payloads when a chat formatter replaces the display text.
        var original = OriginalBody(message);
        if (FirstMapLink(original, out var multiple) is not { } link)
        {
            if (hearingSpoken)
            {
                RelaySpoken(OriginalSender(message), original, chatType);
            }

            return;
        }

        if (!listening || !TryReadSender(OriginalSender(message), out var name, out var worldId))
        {
            return;
        }

        var text = original.TextValue;
        var territoryId = link.TerritoryType.RowId;
        var now = DateTime.UtcNow;
        var world = Svc.PlayerState.CurrentWorld.RowId;
        if (world == 0 || worldId == 0 || string.IsNullOrWhiteSpace(name) || !Svc.ClientState.IsLoggedIn) return;
        var site = new RideSite(world, territoryId, link.Map.RowId, 0, link.RawX / RawCoordinateScale, link.RawY / RawCoordinateScale);
        if (multiple || !site.Valid || !ValidMap(territoryId, link.Map.RowId)) return;
        var review = calls.Link(new RideSpeaker(name, worldId, world), now, text, site);
        if (review.Withdrawn)
        {
            if (RidingConductor.IsSet && RideSafety.SameSpeaker(RidingConductor.Name, RidingConductor.WorldId, name, worldId))
                RunLog.Info($"Ride: skipped {TerritoryNames.Of(territoryId)} link after a warning, withdrawal or non-train call. Still listening here.");
            else
                RunLog.Debug("Flag skipped: warning, withdrawal or non-train call.");
            return;
        }
        review.Signal |= NamedRank(text, out var namedA);
        if (namedA != 0) review.NamedA = namedA;
        var hint = InstanceHints.Parse(text);
        var instance = ResolveInstance(hint, name, worldId, territoryId, out var fromLink);
        var post = new FlagPost(
            now, name, worldId, chatType,
            territoryId, link.Map.RowId,
            link.RawX / RawCoordinateScale, link.RawY / RawCoordinateScale,
            link.XCoord, link.YCoord, instance, fromLink, text) { ObservedWorldId = world, ObservedTerritoryId = Svc.ClientState.TerritoryType,
                ObservedInstance = Ipc.LifestreamIPC.Instance.CurrentInstance(), Review = review };
        // Capture the pin immediately so a warning in the same frame also counts.
        if (RidingConductor.IsSet && RidingConductor.Matches(post))
            transfer = post.ObservedTerritoryId != post.TerritoryId ? post : null;
        if (reviewing.Count == 0) Svc.Framework.Update += PublishReviewed;
        if (reviewing.Count >= Capacity) reviewing.Dequeue();
        reviewing.Enqueue(post);
        RunLog.Debug($"Flag heard: {name}@{worldId} in {TerritoryNames.Of(post.TerritoryId)} at ({post.MapX:F1}, {post.MapY:F1}), instance {instance} ({InstanceSourceText(hint, instance, fromLink)}), via {chatType}");
    }

    internal bool HasPendingReview(in ConductorIdentity active)
    {
        foreach (var post in reviewing)
        {
            if (post.ObservedWorldId == Svc.PlayerState.CurrentWorld.RowId && post.Review is { Withdrawn: false }
                && (!active.IsSet || active.Matches(post))) return true;
        }
        return false;
    }

    // Live listeners and late joins see the same reviewed stream. No per-frame work when the queue is empty.
    private void PublishReviewed(IFramework _)
    {
        var now = DateTime.UtcNow;
        // A stranger's pending review must not delay a known conductor. The original
        // LinkReview stays attached so later corrections can still abort a live leg.
        var alive = Svc.Objects.LocalPlayer is { IsDead: false };
        for (var remaining = reviewing.Count; remaining > 0 && reviewing.TryDequeue(out var post); remaining--)
        {
            if (post.Review is not { Withdrawn: false } || post.ObservedWorldId != Svc.PlayerState.CurrentWorld.RowId
                || !Listening(post.ChatType)) continue;
            if (!RideSafety.ReadyToPublish(now - post.PostedAtUtc,
                RidingConductor.IsSet && RidingConductor.Matches(post), alive))
            {
                reviewing.Enqueue(post);
                continue;
            }
            Push(post);
            Posted?.Invoke(post);
        }
        if (reviewing.Count == 0) Svc.Framework.Update -= PublishReviewed;
    }

    internal static bool ValidMap(uint territory, uint map)
        => map != 0 && Svc.Data.GetExcelSheet<TerritoryType>().GetRowOrDefault(territory)?.Map.RowId == map;

    private static RankSignal NamedRank(string text, out uint namedA)
    {
        namedA = 0;
        var result = RankSignal.None;
        var marks = HuntMarkRegistry.Marks;
        for (var i = 0; i < marks.Length; i++)
        {
            var mark = marks[i];
            if (mark.Rank is not (HuntMarkRank.A or HuntMarkRank.S) || HuntMarkRegistry.IsExpansionWideAt(i)) continue;
            var name = HuntMarkRegistry.NameAt(i);
            if (name.Length < 2) continue;
            var start = text.IndexOf(name, StringComparison.OrdinalIgnoreCase);
            var end = start + name.Length;
            if (start < 0 || (start > 0 && char.IsLetterOrDigit(text[start - 1]))
                || (end < text.Length && char.IsLetterOrDigit(text[end]))) continue;
            if (mark.Rank == HuntMarkRank.S) return RankSignal.S;
            result = RankSignal.A;
            namedA = mark.NameId;
        }
        return result;
    }

    // Text naming the instance wins, then "same" for the one the poster last named. The link's glyph is only where the
    // poster stood, so it comes last, and only for a flag in the zone the listener is in: Shout, Yell and Say never
    // cross zones, so a flag for another zone was posted by someone not standing in it.
    private int ResolveInstance(in InstanceHint hint, string name, uint worldId, uint territoryId, out bool fromLink)
    {
        fromLink = false;
        if (hint.NamesNumber)
        {
            return hint.Number;
        }

        if (hint.Same && LastInstanceNamedBy(name, worldId) is > 0 and var last)
        {
            return last;
        }

        if (hint.Linked == 0 || territoryId != Svc.ClientState.TerritoryType)
        {
            return 0;
        }

        fromLink = true;
        return hint.Linked;
    }

    private static string InstanceSourceText(in InstanceHint hint, int instance, bool fromLink)
    {
        if (fromLink)
        {
            return "from the map link";
        }

        if (instance == 0)
        {
            return hint.Linked > 0 ? $"the link's instance {hint.Linked} ignored for a flag in another zone" : "none named";
        }

        return hint.Linked > 0 && hint.Linked != instance ? $"from the text, over the link's instance {hint.Linked}" : "from the text";
    }

    internal static SeString OriginalSender(IHandleableChatMessage message)
        => message.SenderModified ? SeString.Parse(message.OriginalSender.Data.Span) : message.Sender;

    internal static SeString OriginalBody(IHandleableChatMessage message)
        => message.MessageModified ? SeString.Parse(message.OriginalMessage.Data.Span) : message.Message;

    private void RelaySpoken(SeString sender, SeString message, XivChatType chatType)
    {
        if (!TryReadSender(sender, out var name, out var worldId))
        {
            return;
        }

        var text = message.TextValue;
        var speaker = new RideSpeaker(name, worldId, Svc.PlayerState.CurrentWorld.RowId);
        var namedA = 0u;
        var hint = Spoken is null ? RankSignal.None : NamedRank(text, out namedA);
        var now = DateTime.UtcNow;
        // Only enabled local hunt channels can supply independent warnings. A party
        // message can still retract the conductor's own flag through Speak below.
        if (transfer is { } post && Listening(chatType))
        {
            if (!RidingConductor.Matches(post) || post.Review is not { Withdrawn: false } review
                || now - post.PostedAtUtc > TimeSpan.FromSeconds(RideSafety.ReviewSeconds))
                transfer = null;
            else if (review.Warnings.Report(new RideSpeaker(post.SenderName, post.SenderWorldId, post.ObservedWorldId),
                speaker, post.ObservedTerritoryId, Svc.ClientState.TerritoryType, post.TerritoryId, post.PostedAtUtc, now, text))
                RunLog.Info($"Ride: two different riders warned against the pending link to {TerritoryNames.Of(post.TerritoryId)}. Staying on this map.");
        }
        if (calls.Speak(speaker, now, text, hint, namedA, allowFinalMark: Listening(chatType))) return;
        Spoken?.Invoke(new SpokenLine(name, worldId, chatType, text));
    }

    internal static bool Listening(XivChatType chatType)
    {
        var configuration = Plugin.Instance.Configuration;
        return chatType switch
        {
            XivChatType.Shout => configuration.ListenShout,
            XivChatType.Yell => configuration.ListenYell,
            XivChatType.Say => configuration.ListenSay,
            _ => false,
        };
    }

    private bool InHuntTerritory()
    {
        var territoryId = Svc.ClientState.TerritoryType;
        if (territoryId != checkedTerritoryId)
        {
            checkedTerritoryId = territoryId;
            checkedTerritoryIsHunt = IsHuntTerritory(territoryId);
        }

        return checkedTerritoryIsHunt;
    }

    private static bool IsHuntTerritory(uint territoryId)
        => Array.IndexOf(hubTerritoryIds, territoryId) >= 0
        || Svc.Data.GetExcelSheet<TerritoryType>().GetRowOrDefault(territoryId)?.TerritoryIntendedUse.RowId == OpenWorldIntendedUse;

    private static MapLinkPayload? FirstMapLink(SeString message, out bool multiple)
    {
        multiple = false;
        MapLinkPayload? first = null;
        var payloads = message.Payloads;
        for (var index = 0; index < payloads.Count; index++)
        {
            if (payloads[index] is MapLinkPayload link)
            {
                if (first is not null && (first.TerritoryType.RowId != link.TerritoryType.RowId
                    || first.Map.RowId != link.Map.RowId || first.RawX != link.RawX || first.RawY != link.RawY))
                    multiple = true;
                first ??= link;
            }
        }

        return first;
    }

    // The game links every other player's name; the local player's own lines carry the name as plain text.
    private static bool TryReadSender(SeString sender, out string name, out uint worldId)
    {
        var payloads = sender.Payloads;
        for (var index = 0; index < payloads.Count; index++)
        {
            if (payloads[index] is not PlayerPayload player)
            {
                continue;
            }

            name = player.PlayerName;
            worldId = player.World.RowId;
            return true;
        }

        if (Svc.Objects.LocalPlayer is { } local)
        {
            var localName = local.Name.TextValue;
            if (string.Equals(sender.TextValue.Trim(), localName, StringComparison.Ordinal))
            {
                name = localName;
                worldId = local.HomeWorld.RowId;
                return true;
            }
        }

        name = string.Empty;
        worldId = 0;
        return false;
    }

    // "same" keeps the instance the same poster last named, so a flag that says only that still has one.
    private int LastInstanceNamedBy(string name, uint worldId)
    {
        for (var index = 0; index < count; index++)
        {
            var post = FromNewest(index);
            if (post.ObservedWorldId == Svc.PlayerState.CurrentWorld.RowId && post.Review is { Withdrawn: false }
                && Listening(post.ChatType) && RideSafety.CanDepart(post.PostedAtUtc, DateTime.UtcNow,
                    Plugin.Instance.Configuration.LateJoinLimitSeconds)
                && RideSafety.SameSpeaker(name, worldId, post.SenderName, post.SenderWorldId))
            {
                return post.Instance;
            }
        }

        return 0;
    }

    private void Push(in FlagPost post)
    {
        posts[(start + count) % Capacity] = post;
        if (count < Capacity)
        {
            count++;
        }
        else
        {
            start = (start + 1) % Capacity;
        }

        // Late joins replay in posting order, even if a trusted link was published first.
        for (var i = count - 1; i > 0; --i)
        {
            var index = (start + i) % Capacity;
            var previous = (start + i - 1) % Capacity;
            if (posts[previous].PostedAtUtc <= posts[index].PostedAtUtc) break;
            (posts[previous], posts[index]) = (posts[index], posts[previous]);
        }
        version++;
    }
}
