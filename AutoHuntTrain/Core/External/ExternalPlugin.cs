using AutoHuntTrain.Core.Ipc;
using ECommons.DalamudServices;

namespace AutoHuntTrain.Core.External;

public enum ExternalPlugin
{
    Vnavmesh,
    BossMod,
    Lifestream,
    HuntAlerts,
    Sonar,
}

public sealed record ExternalPluginInfo(
    string InternalName,
    string DisplayName,
    string RepoUrl,
    string Purpose,
    bool Required,
    // Alternate InternalNames (community forks with the same IPC surface).
    string[]? Aliases = null,
    bool ReportsOnly = false)
{
    // A missing regional feed must not prevent local riding or the rider's recovery.
    public bool RequiredToStart => Required && !ReportsOnly;
}

public static class ExternalPlugins
{
    private static readonly ExternalPlugin[] all = [ExternalPlugin.Vnavmesh, ExternalPlugin.BossMod, ExternalPlugin.Lifestream, ExternalPlugin.Sonar, ExternalPlugin.HuntAlerts];

    public static readonly IReadOnlyDictionary<ExternalPlugin, ExternalPluginInfo> Catalog
        = new Dictionary<ExternalPlugin, ExternalPluginInfo>
    {
        [ExternalPlugin.Vnavmesh] = new(
            InternalName: "vnavmesh",
            DisplayName: "vnavmesh",
            RepoUrl: "https://puni.sh/api/repository/veyn",
            Purpose: "Pathfinding, flying, and movement to hunt marks.",
            Required: true),
        [ExternalPlugin.BossMod] = new(
            InternalName: "BossMod",
            DisplayName: "BossMod",
            RepoUrl: "https://puni.sh/api/repository/veyn",
            Purpose: "Auto-rotation, targeting, and dodging while fighting marks.",
            Required: true,
            Aliases: ["BossModReborn"]),
        [ExternalPlugin.Lifestream] = new(
            InternalName: "Lifestream",
            DisplayName: "Lifestream",
            RepoUrl: "https://love.puni.sh/ment.json",
            Purpose: "World, data center and instance travel to reach the train.",
            Required: true),
        [ExternalPlugin.Sonar] = new(
            InternalName: "SonarPlugin",
            DisplayName: "Sonar",
            RepoUrl: string.Empty,
            Purpose: "Regional hunt reports and shared spawn checks via Echo. Faloop catch-up works independently.",
            Required: true,
            ReportsOnly: true),
        [ExternalPlugin.HuntAlerts] = new(
            InternalName: "HuntAlerts",
            DisplayName: "HuntAlerts",
            RepoUrl: "https://puni.sh/api/repository/asuna",
            Purpose: "Hunt train announcements from the community feed.",
            Required: false),
    };

    public static IReadOnlyList<ExternalPlugin> All => all;

    public static bool IsInstalled(ExternalPlugin plugin)
    {
        var info = Catalog[plugin];
        foreach (var installed in Svc.PluginInterface.InstalledPlugins)
        {
            if (installed.IsLoaded && IsEdition(info, installed.InternalName))
            {
                return true;
            }
        }

        return false;
    }

    // A loaded BossMod can still leave its preset calls unregistered, and a ride cannot fight without them.
    public static bool IsAnswering(ExternalPlugin plugin)
        => plugin != ExternalPlugin.BossMod || BossModIPC.Instance.IsAvailable;

    public static bool IsReady(ExternalPlugin plugin) => IsInstalled(plugin) && IsAnswering(plugin);

    public static bool AllRequiredInstalled()
    {
        for (var index = 0; index < all.Length; index++)
        {
            if (Catalog[all[index]].RequiredToStart && !IsInstalled(all[index]))
            {
                return false;
            }
        }

        return true;
    }

    public static bool AllRequiredReady()
    {
        for (var index = 0; index < all.Length; index++)
        {
            if (Catalog[all[index]].RequiredToStart && !IsReady(all[index]))
            {
                return false;
            }
        }

        return true;
    }

    // For the log: every loaded edition with its version, so two editions loaded side by side show up.
    public static string DescribeLoaded(ExternalPlugin plugin)
    {
        var info = Catalog[plugin];
        var loaded = new List<string>(1);
        foreach (var installed in Svc.PluginInterface.InstalledPlugins)
        {
            if (installed.IsLoaded && IsEdition(info, installed.InternalName))
            {
                loaded.Add($"{installed.InternalName} {installed.Version}");
            }
        }

        return loaded.Count == 0 ? "none loaded" : string.Join(", ", loaded);
    }

    private static bool IsEdition(ExternalPluginInfo info, string internalName)
        => internalName == info.InternalName || (info.Aliases is not null && Array.IndexOf(info.Aliases, internalName) >= 0);

    public static string MissingRequiredNames()
    {
        var missing = new List<string>(all.Length);
        for (var index = 0; index < all.Length; index++)
        {
            var info = Catalog[all[index]];
            if (info.RequiredToStart && !IsInstalled(all[index]))
            {
                missing.Add(info.DisplayName);
            }
        }

        return string.Join(", ", missing);
    }
}
