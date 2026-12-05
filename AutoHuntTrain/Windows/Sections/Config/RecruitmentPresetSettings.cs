using AutoHuntTrain.Core.Localization;
using AutoHuntTrain.Core.Train;
using Dalamud.Bindings.ImGui;
using Glasswork.Backend;

namespace AutoHuntTrain.Windows.Sections.Config;

internal static class RecruitmentPresetSettings
{
    private static string name = string.Empty;
    private static int selected;
    private static LocString? notice;

    public static void Draw(Configuration configuration)
    {
        ImGui.TextWrapped(Loc.T(L.Recruitment.Help));
        var presets = RecruitmentPresets.Read(configuration.PartyFinderPresets);
        if (presets.Length > 0)
        {
            selected = Math.Clamp(selected, 0, presets.Length - 1);
            var labels = presets.Select(row => row.Name).ToArray();
            SettingsControls.ComboRow(Loc.T(L.Recruitment.Saved), string.Empty,
                Loc.T(L.Recruitment.Help), "##aht_pf_presets", ref selected, labels);
            var preset = presets[selected];
            ImGui.TextWrapped(preset.Comment);
            if (ImGui.Button(Loc.T(L.Recruitment.Apply) + "##aht_pf_preset_apply"))
            {
                configuration.PartyFinderComment = preset.Comment;
                name = preset.Name;
                configuration.SaveDebounced();
                notice = L.Recruitment.Applied;
            }
            ImGui.SameLine();
            if (ImGui.Button(Loc.T(L.Recruitment.Delete) + "##aht_pf_preset_delete"))
            {
                configuration.PartyFinderPresets = presets.Where(row => !RecruitmentPresets.SameName(row.Name, preset.Name)).ToList();
                configuration.SaveDebounced();
                notice = L.Recruitment.Deleted;
            }
        }
        Gw.BeginRow(Loc.T(L.Recruitment.Name), default, "##aht_pf_preset_name_row");
        ImGui.PushID("aht_pf_preset_name");
        Gw.TextField(ref name, default, default, RecruitmentPresets.NameMaximum);
        ImGui.PopID();
        Gw.EndRow();
        if (ImGui.Button(Loc.T(L.Recruitment.Save) + "##aht_pf_preset_save"))
        {
            var result = RecruitmentPresets.Save(configuration.PartyFinderPresets, name,
                configuration.PartyFinderComment, out var saved);
            if (result is RecruitmentPresetResult.Saved or RecruitmentPresetResult.Replaced)
            {
                configuration.PartyFinderPresets = saved;
                selected = saved.FindIndex(row => RecruitmentPresets.SameName(row.Name, name.Trim()));
                configuration.SaveDebounced();
            }
            notice = result switch
            {
                RecruitmentPresetResult.Saved or RecruitmentPresetResult.Replaced => L.Recruitment.SavedNotice,
                RecruitmentPresetResult.InvalidName => L.Recruitment.InvalidName,
                RecruitmentPresetResult.EmptyComment => L.Recruitment.EmptyComment,
                _ => L.Recruitment.Limit,
            };
        }
        if (notice is { } message) ImGui.TextWrapped(Loc.T(message));
    }
}
