using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Command.Actor;
using TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Persistence;
using TomasAI.IFM.Domain.Portfolio.Shared.OrderComposition;

namespace TomasAI.IFM.Application.Backtesting.Worker.UnitTests;

public sealed class EsDailyResidentSourceWriterTests
{
    [Fact]
    public async Task Writer_commits_after_creation_and_admitting_scopes_end_under_original_run_until_joined()
    {
        var router = new ResidentReplayRunRouter();
        var first = Register(router); var second = Register(router);
        var buffer = new EsDailyExecutionSourceBuffer(4, preserveExecutionContext: true);
        using var stop = new CancellationTokenSource();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var resume = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var committed = new TaskCompletionSource<Guid>(TaskCreationOptions.RunContinuationsAsynchronously);
        Task writer;
        using (router.EnterRun(first))
            writer = EsDailyResidentSourceWriter.RunAsync(buffer, new Lease(router.CaptureCurrent()), async (_, _) =>
            {
                entered.TrySetResult(); await resume.Task;
                Assert.Same(first, router.RequireCurrent());
                Assert.Equal(first.RunId, FinancialDecisionStateScope.CurrentRunId);
                committed.TrySetResult(router.RequireCurrent().RunId);
            }, stop.Token);
        Assert.Throws<InvalidOperationException>(() => router.RequireCurrent());
        using (router.EnterRun(first))
        {
            Assert.True(buffer.TryReserve(1, out var slot)); slot!.Publish([new() { Revision = 1 }]);
        }
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            using (router.EnterRun(second))
            {
                Assert.Throws<InvalidOperationException>(() => router.Release(first));
                resume.SetResult();
                Assert.Equal(first.RunId, await committed.Task.WaitAsync(TimeSpan.FromSeconds(5)));
                await buffer.WaitForDurableAsync(1, default).WaitAsync(TimeSpan.FromSeconds(5));
                Assert.Same(second, router.RequireCurrent());
            }
            Assert.True(buffer.IsHealthy);
            Assert.Throws<InvalidOperationException>(() => router.Release(first));
        }
        finally
        {
            resume.TrySetResult(); stop.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => writer);
        }
        router.Release(first); router.Release(second);
        Assert.Equal(0, router.RetainedContextCount);
    }

    static ResidentReplayRunContext Register(ResidentReplayRunRouter router)
    {
        var clock = new ReplayTimeProvider(new(2026, 11, 4, 14, 30, 0, TimeSpan.Zero), new(Guid.NewGuid(), 1));
        var barrier = new ReplayCausalBarrier(clock.Identity);
        return router.Register(clock, barrier, new ReplayCausalWorkRegistry(clock, barrier), new object());
    }
    sealed class Lease(ResidentReplayRunRouter.CapturedRun run) : IEsDailyExecutionActorRunLease
    {
        public IDisposable Enter() => run.Enter();
        public void Dispose() => run.Dispose();
    }
}
