using AutoHuntTrain.Core.Tasks;
using AutoHuntTrain.Core.Travel;
using SentinelCore.Diagnostics;
using SentinelCore.UI;
using AutoHuntTrain.Core.External;
using Dalamud.Plugin.Ipc;
using SentinelCore.Ipc;
using ECommons.DalamudServices;
using Dalamud.Plugin.Services;

namespace AutoHuntTrain.Core.Ipc;

// This callback reads local ownership only. Calling a peer here would make
// reciprocal acquisition checks recursive and could deadlock both plugins.
internal sealed class WorkflowCoordination : IDisposable
{
    private readonly Plugin owner;
    private readonly SentinelCore.SentinelActivityLease lease = new("SentinelTrain");
    private readonly WorkflowPort port;
    private readonly PlanningPort planning;

    private IEnumerable<ActivityOffer> Offers()
    {
        if (owner.Controller.Running || owner.Controller.QueuedTrain is not {} next ||
            !Svc.ClientState.IsLoggedIn || !ExternalPlugins.AllRequiredReady()) yield break;
        var wait=(next.EarliestStartAtUtc-DateTime.UtcNow).TotalMinutes;
        if (wait is < -15 or > 240) yield break;
        var runs=owner.History.Records.Where(r=>r.Finished && !r.IsSRank && r.DurationSeconds>0)
            .Take(12).Select(r=>r.DurationSeconds).Order().ToArray();
        var minutes=runs.Length>=2?Math.Clamp((int)Math.Ceiling(runs[runs.Length/2]/60),1,240):30;
        var reason=wait>0?$"Queued departure in about {Math.Ceiling(wait)} minutes.":"Queued train is due.";
        yield return new("Hunt","Join a queued hunt train",reason+(runs.Length>=2?" Based on recent ride times.":" Default duration estimate."),
            "Potential hunt currency and mark credit",minutes,Urgency:wait<=10?90:60,Value:60,
            DeadlineUtc:wait>0?new DateTimeOffset(next.EarliestStartAtUtc).ToUnixTimeSeconds():0);
    }

    private bool RestoreDisplay(string json,bool apply)
    {
        try
        {
            using var doc=System.Text.Json.JsonDocument.Parse(json);
            var root=doc.RootElement;
            if (root.EnumerateObject().Count()!=2) return false;
            var autoShow=root.GetProperty("AutoShowOnLogin").GetBoolean();
            var drag=root.GetProperty("DragWindowFromAnywhere").GetBoolean();
            if (apply)
            {
                owner.Configuration.AutoShowOnLogin=autoShow;
                owner.Configuration.DragWindowFromAnywhere=drag;
                owner.Configuration.Save();
            }
            return true;
        }
        catch { return false; }
    }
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
        planning = new(Svc.PluginInterface, "SentinelTrain", Offers,
            snapshot:()=>System.Text.Json.JsonSerializer.Serialize(new {owner.Configuration.AutoShowOnLogin,owner.Configuration.DragWindowFromAnywhere}),
            restore:RestoreDisplay);
        port = new(Svc.PluginInterface, "SentinelTrain", Read, Control);
        Automation.Instance.ClaimActivity = Claim;
        Automation.Instance.ReleaseActivity = Release;
        TrainNavigation.Instance.Provider.OnControl = command => navigationCommand = command;
        Svc.Framework.Update += TickNavigation;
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

    private string? navigationCommand;

    private bool Claim()
    {
        if (!lease.TryAcquire()) return false;
        if (TrainNavigation.Instance.Provider.Reserve("Hunt train")) return true;
        lease.Release();
        return false;
    }

    private void Release()
    {
        LifestreamIPC.Instance.ForgetTrip();
        TrainNavigation.Instance.Stop();
        TrainNavigation.Instance.Provider.Release();
        lease.Release();
    }

    private void TickNavigation(IFramework framework)
    {
        var mtr = TrainNavigation.Instance.Provider;
        mtr.Tick();
        LifestreamIPC.Instance.ObserveTrip();
        var c = owner.Controller;
        if (navigationCommand is not { } command) return;
        navigationCommand = null;
        switch (command)
        {
            case "stop": case "cancel":
                Control("Stop");
                break;
            case "pause":
                if (c.CanPause)
                {
                    LifestreamIPC.Instance.Abort();
                    Control("Pause");
                }
                else if (Automation.Instance.Running) Control("Stop");
                if (mtr.Error.Length != 0) Svc.Chat.PrintError($"{AhtConstants.LogPrefix} MTR · {mtr.Error}");
                break;
            case "resume" or "retry" when c.Paused:
                // Resume rechecks the current conductor link rather than replaying a stale leg.
                mtr.Reset();
                Control("Resume");
                break;
        }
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
            Dependency: "Lifestream · MappingTheRealm",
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
        Svc.Framework.Update -= TickNavigation;
        TrainNavigation.Instance.Dispose();
        planning.Dispose();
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
