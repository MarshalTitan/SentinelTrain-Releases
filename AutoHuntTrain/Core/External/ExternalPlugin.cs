using AutoHuntTrain.Core.Ipc;
using ECommons.DalamudServices;

namespace AutoHuntTrain.Core.External;

public static class ExternalPlugins
{
    private static readonly ExternalPlugin[] all = [ExternalPlugin.MappingTheRealm, ExternalPlugin.BossMod, ExternalPlugin.Lifestream, ExternalPlugin.Sonar, ExternalPlugin.HuntAlerts];

    public static readonly IReadOnlyDictionary<ExternalPlugin, ExternalPluginInfo> Catalog = PluginRequirements.Catalog;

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
        => plugin switch
        {
            ExternalPlugin.MappingTheRealm => TrainNavigation.Instance.Provider.Compatible,
            ExternalPlugin.BossMod => BossModIPC.Instance.IsAvailable,
            _ => true
        };

    public static string? NavigationWarning => TrainNavigation.Instance.Provider.Compatible
        ? null : "MappingTheRealm 2.0+ · " + TrainNavigation.Instance.Provider.Status;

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

    internal static bool IsEdition(ExternalPluginInfo info, string internalName)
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
