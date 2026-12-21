using AutoHuntTrain.Core.Tasks;
using ECommons.DalamudServices;
using Xunit;

namespace ECommons.DalamudServices
{
    internal static partial class Svc { public static TestFramework Framework { get; } = new(); }
    internal sealed class TestFramework : Dalamud.Plugin.Services.IFramework
    {
        internal event Action<Dalamud.Plugin.Services.IFramework>? Update;
        internal bool InUpdate { get; private set; }
        internal void Tick()
        {
            InUpdate = true;
            try { Update?.Invoke(this); }
            finally { InUpdate = false; }
        }
        internal Queue<Func<Task>> Pending { get; } = new();
        internal TaskScheduler Scheduler { get; } = new ConcurrentExclusiveSchedulerPair().ExclusiveScheduler;
        internal TaskCompletionSource? Frame { get; set; }

        public Task Run(Func<Task> task) => Schedule(task, TaskCreationOptions.None);
        public Task RunOnTick(Func<Task> task) => Schedule(task, TaskCreationOptions.HideScheduler);

        private Task Schedule(Func<Task> task, TaskCreationOptions options)
        {
            var scheduled = new Task<Task>(task, CancellationToken.None, options);
            var completion = scheduled.Unwrap();
            Pending.Enqueue(() =>
            {
                scheduled.Start(Scheduler);
                return completion;
            });
            return completion;
        }

        public Task DelayTicks(int frames, CancellationToken token)
            => Frame?.Task.WaitAsync(token) ?? Task.Delay(Timeout.Infinite, token);
    }
}

namespace AutoHuntTrain.Core
{
    internal static class RunLog { public static void Error(Exception ex, string text) => throw ex; }
}

public sealed class AutomationTests
{
    private sealed class FrameTask : AutoTask
    {
        internal TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskScheduler? ResumedOn;
        internal bool Unwound;
        protected override async Task Execute()
        {
            Started.SetResult();
            try
            {
                await NextFrame();
                ResumedOn = TaskScheduler.Current;
            }
            finally { Unwound = true; }
        }
    }

    [Fact]
    public async Task RefusedLeaseCannotDispatchAndCancellationKeepsOwnershipUntilCleanup()
    {
        int released = 0;
        var runner = new Automation { ClaimActivity = () => false, ReleaseActivity = () => released++ };
        var task = new FrameTask();
        Assert.Throws<InvalidOperationException>(() => runner.Start(task));
        Assert.False(runner.Running);
        runner.ClaimActivity = () => true;
        runner.Start(task);
        runner.Stop();
        Assert.Equal(0, released);
        await Svc.Framework.Pending.Dequeue()();
        Assert.Equal(1, released);
        Assert.False(task.Started.Task.IsCompleted);
    }

    [Fact]
    public async Task RideContinuesOnTheFrameworkSchedulerAfterWaitingForAFrame()
    {
        var framework = Svc.Framework;
        var frame = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        framework.Frame = frame;
        try
        {
            var task = new FrameTask();
            new Automation().Start(task);
            var work = framework.Pending.Dequeue()();
            await task.Started.Task.WaitAsync(TimeSpan.FromSeconds(2));
            // The exclusive scheduler can advance the frame only after Execute yields.
            await Task.Factory.StartNew(frame.SetResult, CancellationToken.None, TaskCreationOptions.None, framework.Scheduler);
            await work.WaitAsync(TimeSpan.FromSeconds(2));
            Assert.Same(framework.Scheduler, task.ResumedOn);
        }
        finally
        {
            framework.Frame = null;
        }
    }

    [Fact]
    public async Task ASecondTaskCannotInterruptAndOldCompletionCannotClearItsSuccessor()
    {
        var runner = new Automation();
        var old = new FrameTask();
        var next = new FrameTask();
        int callbacks = 0;
        runner.Start(old, () => callbacks++);
        var oldWork = Svc.Framework.Pending.Dequeue()();
        await old.Started.Task.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.Throws<InvalidOperationException>(() => runner.Start(next));
        runner.Stop();
        runner.Start(next);
        await oldWork.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.True(old.Unwound);
        Assert.Equal(1, callbacks);
        Assert.Same(next, runner.CurrentTask);
        runner.Stop();
        await Svc.Framework.Pending.Dequeue()();
        Assert.False(next.Started.Task.IsCompleted);
        Assert.False(runner.Running);
    }
}
