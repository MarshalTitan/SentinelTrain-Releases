using ECommons.DalamudServices;
using AutoHuntTrain.Core.Train;

namespace AutoHuntTrain.Core.Ipc;

internal static class NativeWorkflowPeers
{
    public static bool Idle()
    {
        // Public active-work signals do not prove that every third-party staged queue is empty.
        foreach (var (name, gateName) in new[]
        {
            ("AutoHuntTrain", "AutoHuntTrain.Workflow.IsBusy"),
            ("AutoShopper", "AutoShopper.Workflow.IsBusy"), ("AutoGcSupply", "AutoGcSupply.Workflow.IsBusy"),
            ("AutoSeller", "AutoSeller.Workflow.IsBusy"), ("Questionable", "Questionable.IsRunning"), ("Artisan", "Artisan.IsBusy")
        })
        {
            if (!Svc.PluginInterface.InstalledPlugins.Any(p => p.IsLoaded && p.InternalName == name)) continue;
            try
            {
                var gate = Svc.PluginInterface.GetIpcSubscriber<bool>(gateName);
                if (!gate.HasFunction || gate.InvokeFunc()) return false;
            }
            catch { return false; }
        }
        var daily = Svc.PluginInterface.InstalledPlugins.FirstOrDefault(p => p.IsLoaded && p.InternalName == "AutoDailyTribes");
        if (daily is null) return true;
        try
        {
            var gate = Svc.PluginInterface.GetIpcSubscriber<bool>("AutoDailyTribes.Workflow.IsBusy");
            var available = gate.HasFunction;
            return DailyWorkflowContract.Idle(daily.Version, available, available ? gate.InvokeFunc() : null);
        }
        catch { return false; }
    }
}
