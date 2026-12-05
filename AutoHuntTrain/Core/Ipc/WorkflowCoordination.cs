using AutoHuntTrain.Core.External;
using Dalamud.Plugin.Ipc;
using SentinelCore.Ipc;
using ECommons.DalamudServices;

namespace AutoHuntTrain.Core.Ipc;

// This callback reads local ownership only. Calling a peer here would make
// reciprocal acquisition checks recursive and could deadlock both plugins.
internal sealed class WorkflowCoordination : IDisposable
{
    private readonly ICallGateProvider<bool> busy;

    private readonly ICallGateProvider<int> health;
    private readonly ICallGateProvider<string> diagnostics;

    public WorkflowCoordination(Plugin plugin)
    {
        busy = Svc.PluginInterface.GetIpcProvider<bool>("SentinelTrain.Workflow.IsBusy");
        health = Svc.PluginInterface.GetIpcProvider<int>(SentinelIpcContract.Endpoint("SentinelTrain", "Health"));
        diagnostics = Svc.PluginInterface.GetIpcProvider<string>(SentinelIpcContract.Endpoint("SentinelTrain", "Diagnostics"));
        health.RegisterFunc(() => plugin.Controller.Paused ? 1 : ExternalPlugins.AllRequiredReady() ? 0 : 2);
        diagnostics.RegisterFunc(() => System.Text.Json.JsonSerializer.Serialize(new
        {
            Schema = 1, State = plugin.Controller.Paused ? 3 : ExternalPlugins.AllRequiredReady() ? 1 : 4, Warnings = ExternalPlugins.AllRequiredReady() ? 0 : 1, Errors = 0
        }));
        busy.RegisterFunc(() => plugin.Controller.Running || plugin.Controller.Settling || plugin.Controller.SpendingBreak
            || plugin.Controller.SessionSnapshot is { Recorded: false } || AutoHuntTrain.Core.Tasks.Automation.Instance.Running
            || plugin.ConductorBoard.Active || plugin.PartyFinderListing.Busy
            || plugin.Configuration.PendingJourney is not null || plugin.Configuration.PendingRide is not null);
    }

    public void Dispose()
    {
        busy.UnregisterFunc();
        diagnostics.UnregisterFunc();
        health.UnregisterFunc();
    }
}
