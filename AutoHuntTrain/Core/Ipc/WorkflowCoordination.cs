using AutoHuntTrain.Core.Tasks;
using AutoHuntTrain.Core.Travel;
using SentinelCore.Diagnostics;
using SentinelCore.UI;
using AutoHuntTrain.Core.External;
using Dalamud.Plugin.Ipc;
using SentinelCore.Ipc;
using ECommons.DalamudServices;

namespace AutoHuntTrain.Core.Ipc;

// This callback reads local ownership only. Calling a peer here would make
// reciprocal acquisition checks recursive and could deadlock both plugins.
internal sealed class WorkflowCoordination : IDisposable
{
    private readonly Plugin owner;
    private readonly SentinelCore.SentinelActivityLease lease = new("SentinelTrain");
    private readonly WorkflowPort port;
    private readonly ICallGateProvider<string>? summary;
    private readonly ICallGateProvider<bool> busy;

    private readonly ICallGateProvider<int> health;
    private readonly ICallGateProvider<string> diagnostics;

    public WorkflowCoordination(Plugin plugin)
    {
        owner = plugin;
        busy = Svc.PluginInterface.GetIpcProvider<bool>("SentinelTrain.Workflow.IsBusy");
        health = Svc.PluginInterface.GetIpcProvider<int>(SentinelIpcContract.Endpoint("SentinelTrain", "Health"));
        diagnostics = Svc.PluginInterface.GetIpcProvider<string>(SentinelIpcContract.Endpoint("SentinelTrain", "Diagnostics"));
        health.RegisterFunc(() => plugin.Controller.Paused ? 1 : ExternalPlugins.AllRequiredReady() ? 0 : 2);
        diagnostics.RegisterFunc(() => System.Text.Json.JsonSerializer.Serialize(new
        {
            Schema = 1, State = plugin.Controller.Paused ? 3 : ExternalPlugins.AllRequiredReady() ? 1 : 4, Warnings = ExternalPlugins.AllRequiredReady() ? 0 : 1, Errors = 0
        }));
        busy.RegisterFunc(() => (plugin.Controller.Running && !plugin.Controller.Paused) || plugin.Controller.Settling
            || plugin.Controller.SpendingBreak || Automation.Instance.Running
            || plugin.ConductorBoard.Active || plugin.PartyFinderListing.Busy
            || plugin.Configuration.PendingJourney is not null || plugin.Configuration.PendingRide is not null);
        port = new(Svc.PluginInterface, "SentinelTrain", Read, Control);
        Automation.Instance.ClaimActivity = lease.TryAcquire;
        Automation.Instance.ReleaseActivity = lease.Release;
        try
        {
            var provider = Svc.PluginInterface.GetIpcProvider<string>("Sentinel.SentinelTrain.Summary.v1");
            provider.RegisterFunc(() =>
            {
                var state = Read();
                return $"{state.Task} · {state.Phase}\n{state.Step} · {state.Done} marks";
            });
            summary = provider;
        }
        catch { Plugin.Signal(SignalKind.DependencyFailed); }
    }

    private WorkflowState Read()
    {
        var c = owner.Controller;
        var session = c.SessionSnapshot;
        var config = owner.Configuration;
        var standalone = Automation.Instance.CurrentTask is AutoGoto or AutoJourney;
        var queued = c.QueuedTrain;
        var pending = config.PendingRide is not null || config.PendingJourney is not null;
        var phase = c.Settling ? "Stopping" : c.Paused ? "Paused" : c.Running ? "Running"
            : pending || queued.HasValue || config.IsAutoJoinActive() ? "Waiting" : "Idle";
        var job = standalone ? "Train travel" : session?.IsSRank == true ? "S rank" : "Hunt train";
        var step = c.Settling ? "Finishing travel" : standalone ? "Travelling" : c.Running ? c.Phase.ToString()
            : pending ? "Pending login" : queued.HasValue ? "Train queued"
            : config.IsAutoJoinActive() ? "Watching for trains" : "No ride";
        var area = c.TryGetFlagZone(out var zone) ? zone : c.Progress.CatchingUp
            ? c.Progress.CatchUpTerritoryId : c.Progress.StartTerritoryId;
        if (c.Running && area > 0 && TerritoryNames.Of(area) is { Length: > 0 and <= 56 } label)
            step += $" · {label}";
        var available = Svc.ClientState.IsLoggedIn && !c.Settling && !owner.ConductorBoard.Active
            && !owner.PartyFinderListing.Busy && !c.SpendingBreak;
        return new(phase, job, step, c.Progress.MarksCredited, c.Progress.ExpectedMarks,
            session is null ? 0 : Math.Max(0, (int)session.Elapsed.TotalSeconds),
            queued is { } next && !c.Running ? Math.Max(0, (int)(next.EarliestStartAtUtc - DateTime.UtcNow).TotalSeconds) : -1,
            Dependency: "Lifestream · vnavmesh",
            CanStart: phase == "Idle" && available && AutoHuntTrain.Core.Train.Conductor.Current.IsSet,
            CanPause: c.CanPause && !c.Settling, CanResume: c.Paused && available,
            CanStop: c.Running || pending || config.IsAutoJoinActive() || queued.HasValue);
    }

    private bool Control(string action)
    {
        if (!Svc.Framework.IsInFrameworkUpdateThread) return false;
        var c = owner.Controller;
        switch (action)
        {
            case "Start":
                c.Start();
                return c.Running;
            case "Pause":
                c.Pause(PauseReason.Manual);
                return c.Paused;
            case "Resume":
                c.Resume();
                return c.Running && !c.Paused;
            case "Stop":
                if (Automation.Instance.CurrentTask is AutoGoto or AutoJourney)
                    AutoGoto.HandleCommand("stop", false);
                c.StopByPlayer();
                var config = owner.Configuration;
                config.ClearPendingJourney();
                config.ClearPendingRide();
                if (config.IsAutoJoinActive())
                {
                    config.SuspendAutoJoin = true;
                    config.Save();
                }
                return !c.Running;
            default: return false;
        }
    }

    public void Dispose()
    {
        port.Dispose();
        try { summary?.UnregisterFunc(); } catch { }
        Automation.Instance.ClaimActivity = null;
        Automation.Instance.ReleaseActivity = null;
        lease.Dispose();
        busy.UnregisterFunc();
        diagnostics.UnregisterFunc();
        health.UnregisterFunc();
    }
}
