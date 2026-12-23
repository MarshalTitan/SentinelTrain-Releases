using AutoHuntTrain.Core.Localization;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Glasswork.Backend;
using SentinelCore.UI;

namespace AutoHuntTrain.Windows.Sections.Config;

internal static class GeneralSettings
{
    private const float AppearanceWidth = 200f;

    private static readonly LocString[] AppearanceNames = [L.Settings.AppearanceDark, L.Settings.AppearanceLight];
    private static readonly string[] appearanceLabels = new string[AppearanceNames.Length];
    private static readonly string linkGlyph = FontAwesomeIcon.ExternalLinkAlt.ToIconString();

    public static void Draw(Configuration configuration)
    {
        DrawLanguageGroup(configuration);
        DrawThemeGroup(configuration);
        DrawWindowGroup(configuration);
        DrawBehaviorGroup(configuration);
    }

    private static void DrawLanguageGroup(Configuration configuration)
    {
        if (Gw.BeginSection(Loc.T(L.Settings.Language)))
        {
            Gw.BeginRow(Loc.T(L.Settings.Language), default, "##aht_general_language");
            SettingsControls.DrawLanguageCombo(configuration);
            Gw.Tooltip(Loc.T(L.Settings.LanguageHelp));
            Gw.EndRow();
        }

        Gw.EndSection();
    }

    // A shared preset is stored by Appearance. Keep the previous local Glasswork
    // choice intact so "Use local Train appearance" returns to it.
    private static readonly string[] ThemeNames = [.. Themes.Names, ThemeSpec.LiquidCrystalName];

    private static void DrawThemeGroup(Configuration configuration)
    {
        if (Appearance.Managed)
        {
            var layout = Appearance.Resolve(Obsidian.Theme);
            if (ObsidianStyle.SelectTheme(ref layout))
                Plugin.Instance.ApplyTheme();
            if (ImGui.Button("Use local Train appearance"))
            {
                Appearance.ChooseLocal(-1);
                Plugin.Instance.ApplyTheme();
            }
            return;
        }
        if (Gw.BeginSection(Loc.T(L.Settings.GroupTheme)))
        {
            Gw.BeginRow(Loc.T(L.Settings.Theme), default, "##aht_general_theme");
            DrawThemeCombo(configuration);
            Gw.Tooltip(Loc.T(L.Settings.ThemeHelp));
            Gw.EndRow();

            if (configuration.Theme != Themes.ObsidianId)
            {
                Gw.BeginRow(Loc.T(L.Settings.Appearance), default, "##aht_general_appearance");
                DrawAppearance(configuration);
                Gw.Tooltip(Loc.T(L.Settings.AppearanceHelp));
                Gw.EndRow();
            }
        }

        Gw.EndSection();

        if (configuration.Theme == Themes.ObsidianId)
        {
            var options = configuration.Design;
            options.DrawTextSize(() =>
            {
                Fonts.SetTextScale(options.TextScale);
                configuration.Save();
            });
            var icons = options.IconRail;
            if (ObsidianStyle.Checkbox("Icons only in sidebar", ref icons))
            {
                options.IconRail = icons;
                configuration.Save();
            }
        }

        if (Gw.Button(Loc.T(L.Settings.ThemesBy), ButtonStyle.Plain, ButtonSize.Regular, linkGlyph))
        {
            UrlActions.OpenInBrowser(Themes.GlassworkUrl);
        }

        Gw.Tooltip(Themes.GlassworkUrl);
    }

    private static void DrawThemeCombo(Configuration configuration)
    {
        var selected = Themes.IndexOf(configuration.Theme);
        ImGui.SetNextItemWidth(SettingsControls.ComboWidth * ImGuiHelpers.GlobalScale);
        ImGui.PushID("aht_theme");
        var changed = Gw.ComboBox(ref selected, ThemeNames);
        ImGui.PopID();
        if (!changed)
        {
            return;
        }

        if (selected == Themes.Names.Length)
        {
            if (Appearance.ChooseLocal(ThemeSpec.LiquidCrystal))
                Plugin.Instance.ApplyTheme();
            return;
        }
        configuration.Theme = Themes.IdAt(selected);
        configuration.Save();
        Plugin.Instance.ApplyTheme();
    }

    private static void DrawAppearance(Configuration configuration)
    {
        SettingsControls.Translate(AppearanceNames, appearanceLabels);
        var selected = configuration.LightTheme ? 1 : 0;
        ImGui.SetNextItemWidth(AppearanceWidth * ImGuiHelpers.GlobalScale);
        if (!Gw.Segmented(ref selected, appearanceLabels))
        {
            return;
        }

        configuration.LightTheme = selected == 1;
        configuration.Save();
        Plugin.Instance.ApplyTheme();
    }

    private static void DrawWindowGroup(Configuration configuration)
    {
        if (Gw.BeginSection(Loc.T(L.Settings.GeneralWindow)))
        {
            var autoShow = configuration.AutoShowOnLogin;
            if (SettingsControls.ToggleRow(Loc.T(L.Settings.OpenOnLogin), Loc.T(L.Settings.OpenOnLoginHelp), "##aht_general_autoshow", ref autoShow))
            {
                configuration.AutoShowOnLogin = autoShow;
                configuration.SaveDebounced();
            }

            var dragAnywhere = configuration.DragWindowFromAnywhere;
            if (SettingsControls.ToggleRow(Loc.T(L.Settings.DragAnywhere), Loc.T(L.Settings.DragAnywhereHelp), "##aht_general_draganywhere", ref dragAnywhere))
            {
                configuration.DragWindowFromAnywhere = dragAnywhere;
                configuration.SaveDebounced();
            }
        }

        Gw.EndSection();
    }

    private static void DrawBehaviorGroup(Configuration configuration)
    {
        if (Gw.BeginSection(Loc.T(L.Settings.GeneralBehavior)))
        {
            var autoPause = configuration.AutoPauseInContent;
            if (SettingsControls.ToggleRow(Loc.T(L.Settings.AutoPause), Loc.T(L.Settings.AutoPauseHelp), "##aht_general_autopause", ref autoPause))
            {
                configuration.AutoPauseInContent = autoPause;
                configuration.SaveDebounced();
            }

            var pauseTyping = configuration.PauseWhileTyping;
            if (SettingsControls.ToggleRow(Loc.T(L.Settings.PauseTyping), Loc.T(L.Settings.PauseTypingHelp), "##aht_general_pausetyping", ref pauseTyping))
            {
                configuration.PauseWhileTyping = pauseTyping;
                configuration.SaveDebounced();
            }

            var autoResume = configuration.AutoResumeOnFault;
            if (SettingsControls.ToggleRow(Loc.T(L.Session.AutoResume), Loc.T(L.Session.AutoResumeHelp), "##aht_general_autoresume", ref autoResume))
            {
                configuration.AutoResumeOnFault = autoResume;
                configuration.SaveDebounced();
            }
        }

        Gw.EndSection();
    }
}
