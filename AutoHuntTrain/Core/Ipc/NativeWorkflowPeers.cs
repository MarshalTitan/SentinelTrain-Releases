using ECommons.DalamudServices;
using AutoHuntTrain.Core.Train;

namespace AutoHuntTrain.Core.Ipc;

internal static class NativeWorkflowPeers
{
    private static readonly (string Name, string Gate)[] peers =
    [
        ("AutoHuntTrain", "AutoHuntTrain.Workflow.IsBusy"),
        ("AutoShopper", "AutoShopper.Workflow.IsBusy"),
        ("AutoGcSupply", "AutoGcSupply.Workflow.IsBusy"),
        ("AutoSeller", "AutoSeller.Workflow.IsBusy"),
        ("Questionable", "Questionable.IsRunning"),
        ("Artisan", "Artisan.IsBusy"),
    ];

    public static bool Idle() => BlockingReason() is null;

    public static string? BlockingReason()
    {
        if (SentinelCore.SentinelActivityLease.CurrentOwner is not ("" or "SentinelTrain"))
            return "another Sentinel activity is in progress";
        var installed = Svc.PluginInterface.InstalledPlugins;
        foreach (var (name, gate) in peers)
        {
            if (installed.Any(plugin => plugin.IsLoaded && plugin.InternalName == name)
                && ReadActivity(name, gate) is { } reason)
                return reason;
        }

        var daily = installed.FirstOrDefault(plugin => plugin.IsLoaded && plugin.InternalName == "AutoDailyTribes");
        return daily is null ? null : ReadActivity(daily.InternalName, "AutoDailyTribes.Workflow.IsBusy", daily.Version);
    }

    private static string? ReadActivity(string name, string gateName, Version? dailyVersion = null)
    {
        try
        {
            var gate = Svc.PluginInterface.GetIpcSubscriber<bool>(gateName);
            if (!gate.HasFunction)
            {
                if (dailyVersion is not null && DailyWorkflowContract.Idle(dailyVersion, available: false, busy: null))
                    return null;

                return $"{name} is loaded but its activity check is unavailable ({gateName})";
            }

            return gate.InvokeFunc() ? $"{name} reports an active workflow" : null;
        }
        catch (Exception exception)
        {
            return $"{name}'s activity check failed ({gateName}, {exception.GetType().Name})";
        }
    }
}
