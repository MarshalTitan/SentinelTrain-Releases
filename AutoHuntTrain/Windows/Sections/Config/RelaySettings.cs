using AutoHuntTrain.Core.Localization;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Glasswork.Backend;

namespace AutoHuntTrain.Windows.Sections.Config;

internal static class RelaySettings
{
    // A chat line takes 500 bytes, and the placeholders grow once filled in.
    private const int TemplateMaxLength = 400;
    private const float TemplateResetGap = 6f;

    private static readonly string resetGlyph = FontAwesomeIcon.Undo.ToIconString();

    public static void Draw(Configuration configuration)
    {
        if (Gw.BeginSection(Loc.T(L.Details.SettingsGroup), Loc.T(L.Details.RelayTemplatePlaceholders)))
        {
            DrawChannelRow(configuration);

            var withFlag = configuration.RelayWithFlag;
            if (SettingsControls.ToggleRow(Loc.T(L.Details.RelayFlag), Loc.T(L.Details.RelayFlagHelp), "##aht_relay_flag", ref withFlag))
            {
                configuration.RelayWithFlag = withFlag;
                configuration.SaveDebounced();
            }

            var trainTemplate = configuration.RelayTemplateTrain;
            if (DrawTemplateRow(Loc.T(L.Details.RelayTemplateTrain), Loc.T(L.Details.RelayTemplateTrainHelp), "##aht_relay_template_train", ref trainTemplate,
                    L.Details.RelayTemplateTrainDefault))
            {
                configuration.RelayTemplateTrain = trainTemplate;
                configuration.SaveDebounced();
            }

            var sRankTemplate = configuration.RelayTemplateSRank;
            if (DrawTemplateRow(Loc.T(L.Details.RelayTemplateSRank), Loc.T(L.Details.RelayTemplateSRankHelp), "##aht_relay_template_srank", ref sRankTemplate,
                    L.Details.RelayTemplateSRankDefault))
            {
                configuration.RelayTemplateSRank = sRankTemplate;
                configuration.SaveDebounced();
            }
        }

        Gw.EndSection();
    }

    private static void DrawChannelRow(Configuration configuration)
    {
        var selected = (int)configuration.RelayChannel;
        if (!SettingsControls.ComboRow(Loc.T(L.Details.RelayChannel), string.Empty, Loc.T(L.Details.RelayChannelHelp), "##aht_relay_channel", ref selected,
                RelayChannelLabels.All(), true))
        {
            return;
        }

        configuration.RelayChannel = (RelayChannel)selected;
        configuration.SaveDebounced();
    }

    // An empty template keeps the built-in line, which the box shows in place to start editing from; emptying the box
    // or the reset button goes back to it. True when the stored template changed.
    private static bool DrawTemplateRow(string title, string help, string id, ref string stored, LocString builtIn)
    {
        var text = stored.Length > 0 ? stored : Loc.T(builtIn);
        var customized = stored.Length > 0;
        Gw.BeginRow(title, default, id);
        ImGui.SetNextItemWidth(SettingsControls.FieldWidth * ImGuiHelpers.GlobalScale);
        ImGui.PushID("aht_relay_template_field");
        var edited = Gw.TextField(ref text, default, default, TemplateMaxLength);
        ImGui.PopID();

        // The help would cover the line being typed, so it shows only while the box is not focused.
        Gw.TooltipFor(ImGui.IsItemHovered() && !ImGui.IsItemActive(), help);
        ImGui.SameLine(0f, TemplateResetGap * ImGuiHelpers.GlobalScale);
        ImGui.BeginDisabled(!customized);
        var reset = Gw.IconButton(resetGlyph, ButtonStyle.Plain, ButtonSize.Small, Loc.T(L.Details.RelayTemplateReset), Styling.ToGlasswork(Styling.AccentAmber));
        ImGui.EndDisabled();
        Gw.EndRow();

        if (reset && customized)
        {
            stored = string.Empty;
            return true;
        }

        if (!edited)
        {
            return false;
        }

        stored = text.Trim().Length == 0 ? string.Empty : text;
        return true;
    }
}
