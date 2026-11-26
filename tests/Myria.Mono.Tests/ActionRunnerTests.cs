using Myria.Mono.Actions;
using Xunit;

namespace Myria.Mono.Tests;

/// <summary>Results are only ever delivered from Run (already complete) or Pump (game loop),
/// never from a thread-pool continuation.</summary>
public class ActionRunnerTests
{
    [Fact]
    public void CompletedTask_IsDeliveredImmediately()
    {
        var runner = new ActionRunner();
        int got = 0;

        runner.Run(Task.FromResult(7), r => got = r);

        Assert.Equal(7, got);
        Assert.False(runner.IsBusy);
    }

    [Fact]
    public void PendingTask_IsDeliveredOnlyByPump_AfterItCompletes()
    {
        var runner = new ActionRunner();
        var tcs = new TaskCompletionSource<int>();
        int got = 0;

        runner.Run(tcs.Task, r => got = r);
        Assert.True(runner.IsBusy);

        runner.Pump();
        Assert.Equal(0, got); // not complete yet

        tcs.SetResult(5);
        Assert.Equal(0, got); // completion alone delivers nothing

        runner.Pump();
        Assert.Equal(5, got);
        Assert.False(runner.IsBusy);

        runner.Pump();
        Assert.Equal(5, got); // delivered once
    }

    [Fact]
    public void FaultedTask_RethrowsTheOriginalException()
    {
        var runner = new ActionRunner();
        var ex = Assert.Throws<InvalidOperationException>(() =>
            runner.Run(Task.FromException<int>(new InvalidOperationException("boom")), _ => { }));
        Assert.Equal("boom", ex.Message);
    }
}
