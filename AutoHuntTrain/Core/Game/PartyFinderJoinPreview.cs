using ECommons;
using ECommons.DalamudServices;
using ECommons.UIHelpers.AddonMasterImplementations;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using AutoHuntTrain.Core.Game.Ops;

namespace AutoHuntTrain.Core.Game;

internal readonly record struct HuntListingPreview(ulong Id, ulong Leader, string Name, string Comment, ushort World);

// Explicitly joins the already-open listing the user can inspect. No guessed
// search, conductor identity, callback number or automatic Yes confirmation.
internal static unsafe class PartyFinderJoinPreview
{
    public static bool TryRead(out HuntListingPreview preview)
    {
        preview = default;
        var agent = AgentLookingForGroup.Instance();
        if (agent is null || !Svc.ClientState.IsLoggedIn || Svc.PlayerState.ContentId == 0 || Svc.PlayerState.CurrentWorld.RowId == 0
            || Plugin.Instance.Controller.Running || Plugin.Instance.Configuration.IsAutoJoinActive()
            || Plugin.Instance.PartyFinderListing.Busy || PartyOps.InParty()
            || GenericHelpers.IsOccupied()
            || !GenericHelpers.TryGetAddonByName<AddonLookingForGroupDetail>("LookingForGroupDetail", out var addon)
            || !GenericHelpers.IsAddonReady(&addon->AtkUnitBase) || !addon->AtkUnitBase.IsVisible
            || addon->JoinPartyButton is null || !addon->JoinPartyButton->IsEnabled) return false;
        var listing = &agent->LastViewedListing;
        if (listing->ListingId == 0 || listing->LeaderContentId == 0 || listing->TimeLeft == 0
            || listing->LeaderContentId != agent->ListingContentId
            || listing->Category != AgentLookingForGroup.DutyCategory.TheHunt
            || listing->LeaderContentId == Svc.PlayerState.ContentId || agent->OwnListingId != 0) return false;
        preview = new(listing->ListingId, listing->LeaderContentId, listing->LeaderString, listing->CommentString, listing->World);
        return preview.Name.Length > 0;
    }

    public static bool TryJoin(HuntListingPreview expected)
    {
        if (!TryRead(out var fresh) || fresh != expected || PartyOps.OpenPromptId() != 0
            || !GenericHelpers.TryGetAddonByName<AddonLookingForGroupDetail>("LookingForGroupDetail", out var addon)) return false;
        var sent = new AddonMaster.LookingForGroupDetail((nint)addon).JoinEdit();
        RunLog.Info($"Party Finder manual join: exact open Hunt listing {fresh.Id} by {fresh.Name}; request sent={sent}. Any game confirmation remains for the player.");
        return sent;
    }
}
