using ECommons.DalamudServices;
using System.Threading;
using System.Threading.Tasks;

namespace AutoHuntTrain.Core.Tasks;

// Runs on Dalamud's framework thread, including continuations which read game state.
public abstract class AutoTask
{
    private readonly CancellationTokenSource cancellation = new();
    private int started;
    public string Status { get; protected set; } = "Starting";
    protected CancellationToken CancelToken { get; }
    protected AutoTask() => CancelToken = cancellation.Token;
    protected abstract Task Execute();

    internal void Run(Action completed)
    {
        if (Interlocked.Exchange(ref started, 1) != 0) throw new InvalidOperationException("Task was already started.");
        // Run keeps the framework scheduler across frame waits. RunOnTick hides it,
        // so a continuation reading the character or issuing a teleport can run on the thread pool.
        _ = Svc.Framework.Run(async () =>
        {
            try
            {
                CancelToken.ThrowIfCancellationRequested();
                await Execute();
            }
            catch (OperationCanceledException) when (CancelToken.IsCancellationRequested) { }
            catch (Exception ex) { RunLog.Error(ex, $"{GetType().Name} failed"); }
            finally
            {
                cancellation.Dispose();
                completed();
            }
        });
    }

    internal void Cancel()
    {
        try { cancellation.Cancel(); }
        catch (ObjectDisposedException) { }
    }

    protected Task NextFrame(int frames = 1) => Svc.Framework.DelayTicks(Math.Max(1, frames), CancelToken);

    protected async Task WaitUntil(Func<bool> condition, string status)
    {
        Status = status;
        CancelToken.ThrowIfCancellationRequested();
        while (!condition()) await NextFrame();
    }

    protected Task WaitWhile(Func<bool> condition, string status) => WaitUntil(() => !condition(), status);

    protected static void ErrorIf(bool condition, string message)
    {
        if (condition) throw new InvalidOperationException(message);
    }

    protected static void Error(string message) => throw new InvalidOperationException(message);
}

internal sealed class Automation
{
    public static Automation Instance { get; } = new();
    public AutoTask? CurrentTask { get; private set; }
    public bool Running => CurrentTask is not null;

    internal Func<bool>? ClaimActivity { get; set; }
    internal Action? ReleaseActivity { get; set; }
    private int outstanding;

    public void Start(AutoTask task, Action? onCompleted = null)
    {
        if (CurrentTask is not null) throw new InvalidOperationException("Another Sentinel Train task is running.");
        if (ClaimActivity?.Invoke() == false) throw new InvalidOperationException("Another Sentinel activity is running.");
        CurrentTask = task;
        outstanding++;
        void Release()
        {
            if (ReferenceEquals(CurrentTask, task)) CurrentTask = null;
            if (--outstanding == 0) ReleaseActivity?.Invoke();
        }
        try
        {
            task.Run(() =>
            {
                // Keep the lease until cancellation and movement cleanup have unwound.
                if (ReferenceEquals(CurrentTask, task)) CurrentTask = null;
                try { onCompleted?.Invoke(); }
                finally { Release(); }
            });
        }
        catch
        {
            Release();
            throw;
        }
    }

    public void Stop()
    {
        var active = CurrentTask;
        CurrentTask = null;
        active?.Cancel();
    }
}
