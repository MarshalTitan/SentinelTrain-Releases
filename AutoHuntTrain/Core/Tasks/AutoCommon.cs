using AutoHuntTrain.Core.Ipc;
using Dalamud.Plugin.Services;
using ECommons.DalamudServices;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;

namespace AutoHuntTrain.Core.Tasks;

public abstract partial class AutoCommon : AutoTask
{
    private const int DelayPollFrames = 2;
    private const int WaitPollFrames = 30;
    private const int NavmeshPollFrames = 12;

    protected void Diag(string message, [CallerFilePath] string callerFile = "") => RunLog.Info(message, callerFile);

    protected void Warn(string message, [CallerFilePath] string callerFile = "") => RunLog.Warning(message, callerFile);

    private protected static long SecondsSince(long startedAtMs) => (Environment.TickCount64 - startedAtMs) / TimeUnits.MillisecondsPerSecond;

    protected async Task DelayMs(int milliseconds)
    {
        var deadline = Environment.TickCount64 + milliseconds;
        while (Environment.TickCount64 < deadline)
        {
            if (CancelToken.IsCancellationRequested)
            {
                return;
            }

            await NextFrame(DelayPollFrames);
        }
    }

    // True once the drawn wait ran out; false when the run was cancelled or abortIf tripped first.
    protected async Task<bool> HumanDelay(HumanAction action, string label, Func<bool>? abortIf = null, long elapsedMs = 0)
    {
        var delayMs = Humanizer.DrawDelayMs(action) - Math.Max(0L, elapsedMs);
        if (delayMs <= 0)
        {
            return !CancelToken.IsCancellationRequested;
        }

        RunLog.Debug($"{label}: waiting {delayMs} ms before {Humanizer.Describe(action)}");
        var deadline = Environment.TickCount64 + delayMs;
        while (Environment.TickCount64 < deadline)
        {
            if (CancelToken.IsCancellationRequested || (abortIf is not null && abortIf()))
            {
                return false;
            }

            await NextFrame(DelayPollFrames);
        }

        return !CancelToken.IsCancellationRequested;
    }

    // Pinned every frame because the movement library overwrites Status with raw coordinates mid-teleport.
    protected async Task RunWithStatusPinned(string label, Func<Task> work)
    {
        Status = label;
        IFramework.OnUpdateDelegate pin = _ => Status = label;
        Svc.Framework.Update += pin;
        try
        {
            await work();
        }
        finally
        {
            Svc.Framework.Update -= pin;
        }
    }

    // A leg run as its own task reports into its own Status, and the windows only read the ride's.
    protected async Task RunWithStatusFrom(AutoTask source, Func<Task> work)
    {
        IFramework.OnUpdateDelegate mirror = _ => Status = source.Status;
        Svc.Framework.Update += mirror;
        try
        {
            await work();
        }
        finally
        {
            Svc.Framework.Update -= mirror;
        }
    }

    protected async Task<bool> WaitUntilTimed(Func<bool> condition, int timeoutMs, string scope, int checkFrames = WaitPollFrames)
    {
        var deadline = Environment.TickCount64 + timeoutMs;
        var threw = false;
        while (Environment.TickCount64 < deadline)
        {
            if (CancelToken.IsCancellationRequested)
            {
                return false;
            }

            if (ConditionHolds(condition, scope, ref threw))
            {
                return true;
            }

            await NextFrame(checkFrames);
        }

        Diag($"WAIT TIMEOUT: '{scope}' not satisfied within {timeoutMs / TimeUnits.MillisecondsPerSecond}s");
        return false;
    }

    // After a teleport the destination mesh is still building, and pathfind queries issued now race it and fault.
    protected async Task WaitForNavmeshReady(int timeoutMs, int pollFrames = NavmeshPollFrames)
    {
        var navmesh = TrainNavigation.Instance;
        if (navmesh.IsReady())
        {
            return;
        }

        var started = Environment.TickCount64;
        var deadline = started + timeoutMs;
        while (!navmesh.IsReady())
        {
            if (CancelToken.IsCancellationRequested)
            {
                return;
            }

            var progress = navmesh.BuildProgress();
            if (progress >= 0) deadline = Math.Max(deadline, started + 180_000);
            if (Environment.TickCount64 >= deadline)
                throw new InvalidOperationException("MappingTheRealm · " + navmesh.Provider.Status);
            Status = progress >= 0f
                ? $"MappingTheRealm mesh loading ({progress * 100f:F0}%)"
                : "MappingTheRealm · " + navmesh.Provider.Status;
            await NextFrame(Math.Min(12, pollFrames));
        }
    }

    private bool ConditionHolds(Func<bool> condition, string scope, ref bool threw)
    {
        try
        {
            return condition();
        }
        catch (Exception exception)
        {
            if (!threw)
            {
                Warn($"WaitUntilTimed '{scope}' condition threw (treating as unsatisfied; will retry until timeout): {exception.Message}");
                threw = true;
            }

            return false;
        }
    }
}
