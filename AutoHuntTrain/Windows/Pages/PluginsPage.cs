using AutoHuntTrain.Core;
using AutoHuntTrain.Core.External;
using Dalamud.Plugin;
using AutoHuntTrain.Core.Localization;
using AutoHuntTrain.Windows.Components;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility.Raii;
using ECommons.DalamudServices;
using SentinelCore.UI;
using Dalamud.Interface.Utility;
using System.Numerics;

namespace AutoHuntTrain.Windows.Pages;

internal sealed class PluginsPage
{
    public void Draw()
    {
        var plugins = ExternalPlugins.All;
        var missing = 0;
        var silent = 0;
        for (var index = 0; index < plugins.Count; index++)
        {
            var plugin = plugins[index];
            if (!ExternalPlugins.Catalog[plugin].Required)
            {
                continue;
            }

            if (!ExternalPlugins.IsInstalled(plugin))
            {
                missing++;
            }
            else if (!ExternalPlugins.IsAnswering(plugin))
            {
                silent++;
            }
        }

        if (missing > 0)
        {
            PageHeader.Draw(Loc.T(L.Plugins.Title), Loc.Plural(L.Plugins.Missing, missing), Styling.AccentRose);
        }
        else if (silent > 0)
        {
            PageHeader.Draw(Loc.T(L.Plugins.Title), Loc.T(L.Plugins.NotAnsweringStatus), Styling.AccentAmber);
        }
        else
        {
            PageHeader.Draw(Loc.T(L.Plugins.Title), Loc.T(L.Plugins.AllInstalled), Styling.AccentMint);
        }

        for (var index = 0; index < plugins.Count; index++)
        {
            DrawCard(plugins[index]);
            Styling.VSpace(4f);
        }

        Styling.VSpace(6f);
        using (Fonts.PushCaption())
        {
            var origin = ImGui.GetCursorScreenPos();
            var width = ImGui.GetContentRegionAvail().X;
            var footer = Loc.T(L.Plugins.Footer);
            TextDraw.Wrapped(footer, origin, width, Styling.TextMuted);
            ImGui.Dummy(new Vector2(width, TextDraw.MeasureWrapped(footer, width).Y));
        }
    }

    private static string Purpose(ExternalPlugin plugin) => plugin switch
    {
        ExternalPlugin.Vnavmesh => Loc.T(L.Plugins.PurposeVnavmesh),
        ExternalPlugin.BossMod  => Loc.T(L.Plugins.PurposeBossMod),
        ExternalPlugin.Lifestream => Loc.T(L.Plugins.PurposeLifestream),
        ExternalPlugin.HuntAlerts => Loc.T(L.Plugins.PurposeHuntAlerts),
        _                       => ExternalPlugins.Catalog[plugin].Purpose,
    };

    private static void OpenWindow(ExternalPlugin plugin, IExposedPlugin observed, bool settings)
    {
        var name = ExternalPlugins.Catalog[plugin].DisplayName;
        try
        {
            // Recheck the actual edition on click. Never enable a disabled plugin or run a travel command.
            if (!observed.IsLoaded) return;
            if (plugin == ExternalPlugin.Sonar
                && Plugin.CommandManager.ProcessCommand(settings ? "/sonarconfig" : "/sonar")) return;
            if (settings && observed.HasConfigUi) { observed.OpenConfigUi(); return; }
            if (!settings && observed.HasMainUi) { observed.OpenMainUi(); return; }
            // Some helpers register just one window with Dalamud.
            if (!settings && observed.HasConfigUi) { observed.OpenConfigUi(); return; }
            var command = plugin switch
            {
                ExternalPlugin.Vnavmesh => "/vnav",
                ExternalPlugin.Lifestream => "/lifestream",
                ExternalPlugin.HuntAlerts => settings ? "/huntalerts settings" : "/huntalerts",
                ExternalPlugin.BossMod => "/vbm",
                _ => null,
            };
            if (command != null && Plugin.CommandManager.ProcessCommand(command)) return;
        }
        catch (Exception ex)
        {
            RunLog.Warning(ex, $"Could not open {name}.");
        }
        Svc.Chat.PrintError($"[Sentinel Train] {name} did not open. Check its status in /xlplugins.");
    }

    private static void DrawCard(ExternalPlugin plugin)
    {
        var info = ExternalPlugins.Catalog[plugin];
        var observed = Svc.PluginInterface.InstalledPlugins
            .Where(item => item.InternalName == info.InternalName || (info.Aliases?.Contains(item.InternalName) ?? false))
            .OrderByDescending(item => item.IsLoaded).FirstOrDefault();
        var loaded = observed?.IsLoaded == true;
        var silent = loaded && !ExternalPlugins.IsAnswering(plugin);
        var installing = PluginInstaller.IsInstalling(plugin);
        var label = silent ? Loc.T(L.Plugins.NotAnswering) : loaded ? "Loaded"
            : observed is not null ? "Disabled" : "Not installed";
        var tone = silent ? SentinelCardTone.Warning : loaded ? SentinelCardTone.Enabled : SentinelCardTone.Neutral;
        var sonar = plugin == ExternalPlugin.Sonar;
        var details = new List<string>
        {
            Loc.T(info.Required ? L.Plugins.Required : L.Plugins.Optional),
        };
        if (sonar)
        {
            if (!loaded)
                details.Add("Open /xlplugins and search for Sonar in the default list.");
            details.Add("Hunts > Chat Reports Configuration · Enable game chat and death reports. Select Echo.");
            details.Add("Set A and S notifications to Region for the expansions you ride.");
            if (loaded) details.Add(Plugin.Instance.ARanks.ChatStatus);
        }
        else
            details.Add(Loc.T(L.Plugins.RepoHint, info.RepoUrl));
        if (observed is not null)
            details.Add("Installed version: " + observed.Version);

        SentinelCardAction primary;
        SentinelCardAction? secondary = null;
        if (loaded && observed is not null)
        {
            primary = new("Open", true, () => OpenWindow(plugin, observed, false));
            if (sonar || plugin == ExternalPlugin.HuntAlerts || (observed.HasMainUi && observed.HasConfigUi))
                secondary = new("Settings", true, () => OpenWindow(plugin, observed, true));
            else if (observed.HasConfigUi)
                details.Add("Open shows this plugin’s settings window.");
            if (sonar) details.Add("Open · /sonar     Settings · /sonarconfig");
        }
        else
        {
            primary = sonar || observed is not null
                ? new("Open installer", true, () => Svc.PluginInterface.OpenPluginInstallerTo(searchText: info.DisplayName))
                : new(installing ? Loc.T(L.Plugins.Installing) : Loc.T(L.Plugins.Install),
                    !installing, () => { _ = PluginInstaller.Install(plugin); });
            if (!sonar) secondary = new("Repository", true, () => UrlActions.OpenInBrowser(info.RepoUrl));
        }

        var start = ImGui.GetCursorScreenPos();
        var width = ImGui.GetContentRegionAvail().X;
        using var cardStyle = ImRaii.PushColor(ImGuiCol.Text, SentinelThemePalette.Text)
            .Push(ImGuiCol.Button, SentinelThemePalette.SurfaceRaised)
            .Push(ImGuiCol.ButtonHovered, SentinelThemePalette.SurfaceHover);
        SentinelStatusCard.Draw(info.InternalName, info.DisplayName, label, tone, ObsidianStyle.Active ? ObsidianStyle.Scale : ImGuiHelpers.GlobalScale,
            Purpose(plugin), details, primary, secondary);
        var end = new Vector2(start.X + width, ImGui.GetCursorScreenPos().Y);
        if (ImGui.IsWindowHovered() && ImGui.IsMouseHoveringRect(start, end) && ImGui.IsMouseClicked(ImGuiMouseButton.Right))
            ImGui.SetClipboardText(sonar ? (loaded ? "/sonarconfig" : "/xlplugins") : info.RepoUrl);
    }
}
