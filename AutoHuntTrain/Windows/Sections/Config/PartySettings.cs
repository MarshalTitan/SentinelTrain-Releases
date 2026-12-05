using AutoHuntTrain.Core.Game;
using AutoHuntTrain.Core.Localization;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Glasswork.Backend;

namespace AutoHuntTrain.Windows.Sections.Config;

internal static class PartySettings
{
    // The chat box refuses a line longer than 500 bytes, and "/shout " takes a few of them.
    private const int ShoutMaxLength = 480;

    public static void Draw(Configuration configuration)
    {
        if (Gw.BeginSection(Loc.T(L.Safety.PartyGroup)))
        {
            var accept = configuration.AcceptPartyInvites;
            if (SettingsControls.ToggleRow(Loc.T(L.Safety.AcceptInvites), Loc.T(L.Safety.AcceptInvitesHelp), "##aht_party_accept", ref accept))
            {
                configuration.AcceptPartyInvites = accept;
                configuration.SaveDebounced();
            }

            var lookingForGroup = configuration.PostLookingForGroup;
            if (SettingsControls.ToggleRow(Loc.T(L.Safety.LookingForGroup), Loc.T(L.Safety.LookingForGroupHelp), "##aht_party_lfg", ref lookingForGroup))
            {
                configuration.PostLookingForGroup = lookingForGroup;
                configuration.SaveDebounced();
            }

            using (var text = Motion.PushSection("##aht_party_lfg_text", configuration.PostLookingForGroup))
            {
                if (text is not null)
                {
                    DrawShoutRow(configuration);
                }
            }

            var listing = configuration.CreatePartyFinderListing;
            if (SettingsControls.ToggleRow(Loc.T(L.Safety.PartyFinderListing), Loc.T(L.Safety.PartyFinderListingHelp), "##aht_party_pf", ref listing))
            {
                configuration.CreatePartyFinderListing = listing;
                configuration.SaveDebounced();
            }

            DrawCommentRow(configuration);
            RecruitmentPresetSettings.Draw(configuration);

            var leave = configuration.LeavePartyAfterRide;
            if (SettingsControls.ToggleRow(Loc.T(L.Safety.LeaveParty), Loc.T(L.Safety.LeavePartyHelp), "##aht_party_leave", ref leave))
            {
                configuration.LeavePartyAfterRide = leave;
                configuration.SaveDebounced();
            }
        }

        Gw.EndSection();
    }

    private static void DrawShoutRow(Configuration configuration)
    {
        var text = configuration.LookingForGroupText;
        if (!DrawTextRow(Loc.T(L.Safety.LookingForGroupText), Loc.T(L.Safety.LookingForGroupTextHelp), "##aht_party_lfg_row", "aht_party_lfg_input",
                ref text, ShoutMaxLength))
        {
            return;
        }

        configuration.LookingForGroupText = text;
        configuration.SaveDebounced();
    }

    private static void DrawCommentRow(Configuration configuration)
    {
        var text = configuration.PartyFinderComment ?? string.Empty;
        if (!DrawTextRow(Loc.T(L.Safety.PartyFinderComment), Loc.T(L.Safety.PartyFinderCommentHelp), "##aht_party_pf_comment_row", "aht_party_pf_comment_input",
                ref text, PartyFinderListing.CommentMaxBytes))
        {
            return;
        }

        configuration.PartyFinderComment = text;
        configuration.SaveDebounced();
    }

    private static bool DrawTextRow(string title, string help, string rowId, string fieldId, ref string text, int maxLength)
    {
        Gw.BeginRow(title, default, rowId);
        ImGui.SetNextItemWidth(SettingsControls.FieldWidth * ImGuiHelpers.GlobalScale);
        ImGui.PushID(fieldId);
        var edited = Gw.TextField(ref text, default, default, maxLength);
        ImGui.PopID();

        // The help would cover the text being typed, so it shows only while the field is not focused.
        Gw.TooltipFor(ImGui.IsItemHovered() && !ImGui.IsItemActive(), help);
        Gw.EndRow();
        return edited;
    }
}
