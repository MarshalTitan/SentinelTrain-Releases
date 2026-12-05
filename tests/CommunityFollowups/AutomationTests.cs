using AutoHuntTrain.Core.Tasks;
using ECommons.DalamudServices;
using Xunit;

namespace ECommons.DalamudServices
{
    internal static class Svc { public static TestFramework Framework { get; } = new(); }
    internal sealed class TestFramework
    {
        internal Queue<Func<Task>> Pending { get; } = new();
        public Task RunOnTick(Func<Task> task) { Pending.Enqueue(task); return Task.CompletedTask; }
        public Task DelayTicks(int frames, CancellationToken token) => Task.Delay(Timeout.Infinite, token);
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
        internal bool Started, Unwound;
        protected override async Task Execute()
        {
            Started = true;
            try { await NextFrame(); }
            finally { Unwound = true; }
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
        Assert.True(old.Started);
        Assert.Throws<InvalidOperationException>(() => runner.Start(next));
        runner.Stop();
        runner.Start(next);
        await oldWork.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.True(old.Unwound);
        Assert.Equal(1, callbacks);
        Assert.Same(next, runner.CurrentTask);
        runner.Stop();
        await Svc.Framework.Pending.Dequeue()();
        Assert.False(next.Started);
        Assert.False(runner.Running);
    }
}
