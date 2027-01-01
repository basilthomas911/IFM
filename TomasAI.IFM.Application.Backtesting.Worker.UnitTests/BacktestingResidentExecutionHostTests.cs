using System.Reflection;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.TradeBroker.Contracts;
using TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Command.Actor;
using TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Command.Model;
using TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Persistence;
using TomasAI.IFM.Framework.SequenceId;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;

namespace TomasAI.IFM.Application.Backtesting.Worker.UnitTests;

/// <summary>Actual host/actor lifetime with empty component states. No database, order or financial pass.</summary>
public sealed class BacktestingResidentExecutionHostTests
{
    [Fact]
    public void Disabled_host_cannot_report_started_with_no_physical_worker()
    {
        var options = new EsDailyExecutionRuntimeOptions(false, "Emulator/disabled/ES/Daily", TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(2));
        Assert.Throws<ArgumentException>(() => new EsDailyResidentExecutionHost(
            Substitute.For<ICommandActorContext<EsDailyTradeExecutionCommandActor>>(), options,
            new ActorSystemBootstrap(), new Binding(), NullLogger<EsDailyTradeExecutionCommandActor>.Instance));
    }

    [Fact]
    public async Task Rejected_actor_attachment_rolls_back_the_context_binding()
    {
        await using var f = await Fixture.Start(); var slot = new Binding.Slot();
        var wrong = f.Create(f.Options with { Lane = "Emulator/wrong/ES/Daily" });
        using (f.Runs.Enter(slot))
        {
            Assert.Throws<InvalidOperationException>(() => f.Host.AttachRun(wrong.State));
            Assert.Null(slot.State); Assert.Equal(1, f.Runs.Binds); Assert.Equal(1, f.Runs.Releases);
        }
        Assert.True(f.Worker.IsAlive);
    }

    [Fact]
    public async Task Binding_release_can_retry_without_retiring_actor_state_twice()
    {
        await using var f = await Fixture.Start(); var slot = new Binding.Slot(); var run = f.Create();
        using (f.Runs.Enter(slot))
        {
            f.Host.AttachRun(run.State); f.Runs.FailNextRelease = true;
            Assert.Throws<IOException>(() => f.Host.ReleaseRun(run.State, run.Permit));
            Assert.Same(run.State, slot.State);
            Assert.Throws<InvalidOperationException>(() => f.Host.ReleaseRun(run.State, new()));
            f.Host.ReleaseRun(run.State, run.Permit);
            Assert.Null(slot.State); Assert.Equal(2, f.Runs.Releases);
        }
        Assert.True(f.Worker.IsAlive);
    }

    [Fact]
    public async Task Rejected_attachment_with_failed_rollback_retains_binding_until_explicit_cleanup()
    {
        await using var f = await Fixture.Start(); var slot = new Binding.Slot();
        var wrong = f.Create(f.Options with { Lane = "Emulator/wrong/ES/Daily" });
        using (f.Runs.Enter(slot))
        {
            f.Runs.FailNextRelease = true;
            Assert.StartsWith("ES_DAILY.EXECUTION.RESIDENT_ATTACH_CLEANUP_PENDING", Assert.Throws<AggregateException>(() =>
                f.Host.AttachRun(wrong.State)).Message);
            Assert.Same(wrong.State, slot.State);
            await Assert.ThrowsAsync<InvalidOperationException>(() => f.Host.DisposeAsync().AsTask());
            Assert.True(f.Worker.IsAlive);
            // No actor state was attached, so cleanup must not attempt actor retirement.
            f.Host.ReleaseRun(wrong.State, wrong.Permit);
            Assert.Null(slot.State);
        }
    }

    [Fact]
    public async Task Shutdown_waits_for_attachment_then_retains_the_actor_until_original_run_releases()
    {
        await using var f = await Fixture.Start(); var slot = new Binding.Slot(); var run = f.Create();
        using var entered = new ManualResetEventSlim(); using var proceed = new ManualResetEventSlim();
        f.Runs.BeforeBind = () =>
        {
            entered.Set();
            if (!proceed.Wait(TimeSpan.FromSeconds(5))) throw new TimeoutException("Component attachment not released.");
        };
        var attach = Task.Run(() => { using var scope = f.Runs.Enter(slot); f.Host.AttachRun(run.State); });
        Assert.True(entered.Wait(TimeSpan.FromSeconds(5)));
        var shutdown = f.Host.DisposeAsync().AsTask();
        try { Assert.False(shutdown.IsCompleted); }
        finally { proceed.Set(); }
        await attach;
        Assert.Equal("ES_DAILY.EXECUTION.RESIDENT_RUN_STILL_ATTACHED",
            (await Assert.ThrowsAsync<InvalidOperationException>(() => shutdown)).Message);
        Assert.True(f.Worker.IsAlive);
        using (f.Runs.Enter(slot))
        {
            Assert.Throws<InvalidOperationException>(() => f.Host.AttachRun(f.Create().State));
            f.Host.ReleaseRun(run.State, run.Permit);
        }
        await f.Host.DisposeAsync(); Assert.False(f.WorkerBeforeStop.IsAlive);
    }

    sealed class Fixture : IAsyncDisposable
    {
        public readonly Binding Runs = new();
        public EsDailyExecutionRuntimeOptions Options = null!;
        public EsDailyResidentExecutionHost Host = null!;
        public Thread Worker => (Thread)typeof(EsDailyTradeExecutionCommandActor).GetField("worker", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(Host.ExecutionActor)!;
        public Thread WorkerBeforeStop = null!;
        public static async Task<Fixture> Start()
        {
            var f = new Fixture();
            f.Options = new(true, $"Emulator/host-component-{Guid.NewGuid():N}/ES/Daily", TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(2));
            var context = Substitute.For<ICommandActorContext<EsDailyTradeExecutionCommandActor>>();
            context.ActorId.Returns(new ActorMailboxId(ActorType.Command, EsDailyTradeExecutionCommandActor.ActorName));
            var bootstrap = new ActorSystemBootstrap(); bootstrap.RequireCoordinatedStartup(); bootstrap.Complete(); await bootstrap.ActivateAsync(default);
            f.Host = new(context, f.Options, bootstrap, f.Runs, NullLogger<EsDailyTradeExecutionCommandActor>.Instance);
            await f.Host.StartAsync(default); f.WorkerBeforeStop = f.Worker;
            return f;
        }
        public (EsDailyExecutionActorRunState State, EsDailyExecutionHostPermit Permit) Create(EsDailyExecutionRuntimeOptions? options = null)
        {
            options ??= Options;
            var broker = Substitute.For<ITradeBroker>();
            broker.Environment.Returns(BrokerEnvironment.Emulator); broker.AccountAlias.Returns(options.Lane.Split('/')[1]);
            var permit = new EsDailyExecutionHostPermit();
            return (new(broker, Substitute.For<ICachedSequenceIdPool>(), Substitute.For<ICachedSequenceIdPool>(),
                Substitute.For<ICachedSequenceIdPool>(), new EsDailyExecutionSourceBuffer(64), options, permit,
                Substitute.For<IEsDailyPortfolioRiskEvaluator>(), TimeProvider.System), permit);
        }
        public ValueTask DisposeAsync() => Host.DisposeAsync();
    }
    sealed class Binding : IEsDailyExecutionActorRunBinding
    {
        public sealed class Slot { public EsDailyExecutionActorRunState? State; }
        readonly AsyncLocal<Slot?> current = new();
        public int Binds, Releases;
        public bool FailNextRelease;
        public Action? BeforeBind;
        public EsDailyExecutionActorRunState RequireCurrent() => current.Value?.State ?? throw new InvalidOperationException("Component current Run required.");
        public IDisposable Enter(Slot slot) { var prior = current.Value; current.Value = slot; return new Scope(this, prior); }
        public void BindCurrent(EsDailyExecutionActorRunState state)
        {
            BeforeBind?.Invoke();
            var slot = current.Value ?? throw new InvalidOperationException("Component Run slot required.");
            if (slot.State is not null) throw new InvalidOperationException("Component duplicate binding.");
            slot.State = state; Binds++;
        }
        public void ReleaseCurrent(EsDailyExecutionActorRunState state)
        {
            Releases++;
            if (FailNextRelease) { FailNextRelease = false; throw new IOException("Component release retry."); }
            var slot = current.Value ?? throw new InvalidOperationException("Component Run slot required.");
            if (!ReferenceEquals(slot.State, state)) throw new InvalidOperationException("Component wrong Run.");
            slot.State = null;
        }
        public IEsDailyExecutionActorRunLease CaptureCurrent() => throw new InvalidOperationException("No submission is performed by host lifetime tests.");
        sealed class Scope(Binding owner, Slot? previous) : IDisposable { public void Dispose() => owner.current.Value = previous; }
    }
}
