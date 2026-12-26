using AutoHuntTrain.Core;
using AutoHuntTrain.Core.External;
using Dalamud.Plugin;
using AutoHuntTrain.Core.Localization;
using AutoHuntTrain.Windows.Components;
using Dalamud.Bindings.ImGui;
using ECommons.DalamudServices;
using SentinelCore.UI;
using AutoHuntTrain.Core.Ipc;
using SentinelCore.Navigation;
using Dalamud.Interface.Utility;
using System.Numerics;
using System.Threading;

namespace AutoHuntTrain.Windows.Pages;

internal sealed class PluginsPage : IDisposable
{
    private readonly Dictionary<ExternalPlugin, IExposedPlugin> inventory = new();
    private int dirty = 1;
    private long nextRead;
    private bool available;

    internal PluginsPage() => Plugin.PluginInterface.ActivePluginsChanged += Changed;
    public void Dispose() => Plugin.PluginInterface.ActivePluginsChanged -= Changed;
    private void Changed(IActivePluginsChangedEventArgs _) => Interlocked.Exchange(ref dirty, 1);

    private void RefreshInventory()
    {
        // The callback can run off-thread. Read Dalamud once on the draw thread, only
        // while this page is visible. Also detect installs that do not activate a DLL.
        var now = Environment.TickCount64;
        if (Interlocked.Exchange(ref dirty, 0) == 0 && now < nextRead) return;
        nextRead = now + 2000;
        available = false;
        inventory.Clear();
        try
        {
            foreach (var item in Plugin.PluginInterface.InstalledPlugins)
            {
                foreach (var pair in ExternalPlugins.Catalog)
                {
                    if (!ExternalPlugins.IsEdition(pair.Value, item.InternalName)) continue;
                    if (item.IsLoaded || !inventory.ContainsKey(pair.Key)) inventory[pair.Key] = item;
                    break;
                }
            }
            available = true;
        }
        catch
        {
            // A reload can interrupt discovery. Unknown is distinct from missing.
            inventory.Clear();
        }
    }

    public void Draw()
    {
        RefreshInventory();
        var settings = Plugin.Instance.Configuration;
        var plugins = ExternalPlugins.All;
        var missing = 0;
        var silent = 0;
        for (var index = 0; index < plugins.Count; index++)
        {
            var plugin = plugins[index];
            if (PluginRequirements.For(plugin, settings) is null)
            {
                continue;
            }

            if (inventory.GetValueOrDefault(plugin)?.IsLoaded != true)
            {
                missing++;
            }
            else if (!ExternalPlugins.IsAnswering(plugin))
            {
                silent++;
            }
        }

        if (!available)
        {
            PageHeader.Draw(Loc.T(L.Plugins.Title), "Plugin status unavailable. Checking again shortly.", Styling.AccentAmber);
        }
        else if (missing > 0)
        {
            PageHeader.Draw(Loc.T(L.Plugins.Title), $"Required plugins missing or disabled · {missing}", Styling.AccentRose);
        }
        else if (silent > 0)
        {
            PageHeader.Draw(Loc.T(L.Plugins.Title), ExternalPlugins.NavigationWarning ?? Loc.T(L.Plugins.NotAnsweringStatus), Styling.AccentAmber);
        }
        else
        {
            PageHeader.Draw(Loc.T(L.Plugins.Title), Loc.T(L.Plugins.AllInstalled), Styling.AccentMint);
        }

        for (var index = 0; index < plugins.Count; index++)
        {
            DrawCard(plugins[index], settings);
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
        ExternalPlugin.MappingTheRealm => Loc.T(L.Plugins.PurposeMappingTheRealm),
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

    private void DrawNavigationCard(ExternalPluginInfo info, IExposedPlugin? observed, string? reason)
    {
        const ExternalPlugin plugin = ExternalPlugin.MappingTheRealm;
        var dependency = MtrDependency.From(observed, available);
        var provider = TrainNavigation.Instance.Provider;
        var hasProviderStatus = dependency.Current && provider.Enabled && provider.Version == dependency.Version?.ToString();
        var description = Purpose(plugin);
        if (dependency.Guidance.Length > 0) description += " " + dependency.Guidance;
        var details = new List<string> { reason ?? Loc.T(L.Plugins.Optional) };
        if (dependency.Version is { } version) details.Add("Installed version: " + version);

        SentinelCardAction? primary = null;
        SentinelCardAction? secondary = null;
        if (dependency.ShowRepository)
        {
            var installing = PluginInstaller.IsInstalling(plugin);
            primary = new(installing ? Loc.T(L.Plugins.Installing) : Loc.T(L.Plugins.Install),
                !installing, () =>
                {
                    // A disabled copy could have arrived since the last inventory refresh.
                    Interlocked.Exchange(ref dirty, 1);
                    RefreshInventory();
                    if (MtrDependency.From(inventory.GetValueOrDefault(plugin), available).ShowRepository)
                        _ = PluginInstaller.Install(plugin);
                });
            secondary = new(dependency.ActionLabel!, true, () => MtrDependency.CopyRepository(Plugin.PluginInterface));
        }
        else if (dependency.Installed)
        {
            primary = new(dependency.ActionLabel!, true, () => MtrDependency.OpenSettings(Plugin.PluginInterface));
            if (dependency.Current && observed is { HasMainUi: true, HasConfigUi: true })
                secondary = new("Open", true, () => OpenWindow(plugin, observed, false));
        }

        var start = ImGui.GetCursorScreenPos();
        var width = ImGui.GetContentRegionAvail().X;
        SentinelStatusCard.DrawPlugin(info.InternalName, info.DisplayName, hasProviderStatus ? provider.Status : dependency.Status,
            dependency.Current && (!hasProviderStatus || provider.Compatible), dependency.Known && reason is not null,
            ObsidianStyle.Active ? ObsidianStyle.Scale : ImGuiHelpers.GlobalScale,
            description, details, primary, secondary);
        if (dependency.ShowRepository && ImGui.IsWindowHovered() && ImGui.IsMouseClicked(ImGuiMouseButton.Right) &&
            ImGui.IsMouseHoveringRect(start, new Vector2(start.X + width, ImGui.GetCursorScreenPos().Y)))
            MtrDependency.CopyRepository(Plugin.PluginInterface);
    }

    private void DrawCard(ExternalPlugin plugin, Configuration settings)
    {
        var info = ExternalPlugins.Catalog[plugin];
        var observed = inventory.GetValueOrDefault(plugin);
        var reason = PluginRequirements.For(plugin, settings);
        if (plugin == ExternalPlugin.MappingTheRealm)
        {
            DrawNavigationCard(info, observed, reason);
            return;
        }
        var loaded = observed?.IsLoaded == true;
        var silent = loaded && !ExternalPlugins.IsAnswering(plugin);
        var installing = PluginInstaller.IsInstalling(plugin);
        var label = !available ? "Unknown" : silent ? "Loaded · " + Loc.T(L.Plugins.NotAnswering)
            : loaded ? "Loaded" : observed is not null ? "Disabled" : "Not installed";
        var sonar = plugin == ExternalPlugin.Sonar;
        var details = new List<string> { reason ?? Loc.T(L.Plugins.Optional) };
        if (sonar)
        {
            if (available && !loaded)
                details.Add("Open /xlplugins and search for Sonar in the default list.");
            details.Add("Hunts > Chat Reports Configuration · Enable game chat and death reports. Select Echo.");
            details.Add("Set A and S notifications to Region for the expansions you ride.");
            if (loaded) details.Add(Plugin.Instance.ARanks.ChatStatus);
            if (loaded && settings.SonarManualFeed && observed!.Version.ToString() != "15.757.0.1")
                details.Add("Manual S-rank chat import requires Sonar 15.757.0.1.");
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
            primary = !available || sonar || observed is not null
                ? new("Open installer", true, () => Svc.PluginInterface.OpenPluginInstallerTo(searchText: info.DisplayName))
                : new(installing ? Loc.T(L.Plugins.Installing) : Loc.T(L.Plugins.Install),
                    !installing, () => { _ = PluginInstaller.Install(plugin); });
            if (!sonar) secondary = new("Repository", true, () => UrlActions.OpenInBrowser(info.RepoUrl));
        }

        var start = ImGui.GetCursorScreenPos();
        var width = ImGui.GetContentRegionAvail().X;
        var description = Purpose(plugin);
        if (!loaded && reason is not null && available) description = reason + " · " + description;
        if (silent) description = Loc.T(L.Plugins.NotAnsweringStatus);
        SentinelStatusCard.DrawPlugin(info.InternalName, info.DisplayName, label, loaded && !silent, available && reason is not null,
            ObsidianStyle.Active ? ObsidianStyle.Scale : ImGuiHelpers.GlobalScale,
            description, details, primary, secondary);
        var end = new Vector2(start.X + width, ImGui.GetCursorScreenPos().Y);
        if (ImGui.IsWindowHovered() && ImGui.IsMouseHoveringRect(start, end) && ImGui.IsMouseClicked(ImGuiMouseButton.Right))
            ImGui.SetClipboardText(sonar ? (loaded ? "/sonarconfig" : "/xlplugins") : info.RepoUrl);
    }
}
