using System.Reflection;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.TradeBroker.Contracts;
using TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Command.Actor;
using TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Command.Model;
using TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Persistence;
using TomasAI.IFM.Domain.Portfolio.Shared.Execution.EsDaily;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Framework.SequenceId;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;

namespace TomasAI.IFM.Application.Backtesting.Worker.UnitTests;

/// <summary>Real Session/Host/actor disposal with empty component state. No SQL/NATS/order or financial qualification.</summary>
public sealed class BacktestingResidentSessionDisposeRetryTests
{
    sealed class Binding : IEsDailyExecutionActorRunBinding
    {
        internal sealed class Slot { internal EsDailyExecutionActorRunState? State; }
        readonly AsyncLocal<Slot?> current = new();
        internal bool FailNextRelease;
        internal int Releases;
        public IDisposable Enter(Slot slot)
        { var prior = current.Value; current.Value = slot; return new Scope(this, prior); }
        public EsDailyExecutionActorRunState RequireCurrent() => current.Value?.State
            ?? throw new InvalidOperationException("An explicit component Run is required.");
        public void BindCurrent(EsDailyExecutionActorRunState state)
        {
            var slot = current.Value ?? throw new InvalidOperationException("An explicit component Run is required.");
            if (slot.State is not null) throw new InvalidOperationException("The original component state is still attached.");
            slot.State = state;
        }
        public void ReleaseCurrent(EsDailyExecutionActorRunState state)
        {
            Releases++;
            if (FailNextRelease) { FailNextRelease = false; throw new IOException("Controlled binding release failure after actor retirement"); }
            var slot = current.Value ?? throw new InvalidOperationException("An explicit component Run is required.");
            if (!ReferenceEquals(slot.State, state)) throw new InvalidOperationException("Wrong component Run.");
            slot.State = null;
        }
        public IEsDailyExecutionActorRunLease CaptureCurrent() => throw new InvalidOperationException("No execution is submitted by this component test.");
        sealed class Scope(Binding owner, Slot? prior) : IDisposable { public void Dispose() => owner.current.Value = prior; }
    }

    [Fact]
    public async Task SessionDisposeRetryReleasesRetiredStateWithoutReadingItOrRestartingThePhysicalActor()
    {
        var account = "session-dispose-" + Guid.NewGuid().ToString("N");
        var profile = new EsDailySingleActorExecutionProfile { Enabled = true, ShutdownDeadlineSeconds = 2,
            IdentifierLowWatermark = 10, MaximumEvidenceAgeMilliseconds = 2000 };
        var options = new EsDailyExecutionRuntimeOptions(true, $"Emulator/{account}/ES/Daily", TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(2));
        var context = Substitute.For<ICommandActorContext<EsDailyTradeExecutionCommandActor>>();
        context.ActorId.Returns(new ActorMailboxId(ActorType.Command, EsDailyTradeExecutionCommandActor.ActorName));
        var bootstrap = new ActorSystemBootstrap(); bootstrap.RequireCoordinatedStartup(); bootstrap.Complete(); await bootstrap.ActivateAsync(default);
        var binding = new Binding(); var slot = new Binding.Slot();
        await using var host = new EsDailyResidentExecutionHost(context, options, bootstrap, binding, NullLogger<EsDailyTradeExecutionCommandActor>.Instance);
        await host.StartAsync(default);
        var actor = host.ExecutionActor;
        var workerField = typeof(EsDailyTradeExecutionCommandActor).GetField("worker", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var worker = Assert.IsType<Thread>(workerField.GetValue(actor)); Assert.True(worker.IsAlive);
        var broker = Substitute.For<ITradeBroker>(); broker.AccountAlias.Returns(account); broker.Environment.Returns(BrokerEnvironment.Emulator);
        var opening = Substitute.For<ICachedSequenceIdPool>(); var closing = Substitute.For<ICachedSequenceIdPool>(); var trades = Substitute.For<ICachedSequenceIdPool>();
        var risk = Substitute.For<IEsDailyPortfolioRiskEvaluator>();
        var grant = new EsDailyExecutionGrant { Lane = options.Lane, AccountAlias = account, GrantId = Guid.NewGuid(), OwnerGeneration = Guid.NewGuid() };
        using var selected = binding.Enter(slot);
        var constructor = Assert.Single(typeof(EsDailyExecutionSession).GetConstructors(BindingFlags.Instance | BindingFlags.NonPublic));
        var session = Assert.IsType<EsDailyExecutionSession>(constructor.Invoke([profile, grant, context, bootstrap, broker,
            opening, closing, trades, risk, NullLogger<EsDailyTradeExecutionCommandActor>.Instance, TimeProvider.System, host]));
        var original = Assert.IsType<EsDailyExecutionActorRunState>(slot.State);
        var permit = Assert.IsType<EsDailyExecutionHostPermit>(typeof(EsDailyExecutionSession).GetField("permit", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(session));
        // A completed empty writer exercises the real source-drain/read fence. No storage is emulated as a financial success.
        typeof(EsDailyExecutionSession).GetField("writer", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(session, Task.CompletedTask);
        EsDailyExecutionActorRunState? next = null;
        var nextPermit = new EsDailyExecutionHostPermit();
        try
        {
            Assert.Same(actor, session.ExecutionActor);
            binding.FailNextRelease = true;
            await Assert.ThrowsAsync<IOException>(() => session.DisposeAsync().AsTask());
            Assert.Same(original, slot.State); Assert.True(original.IsRetired);
            Assert.True(worker.IsAlive); Assert.Same(worker, workerField.GetValue(actor));
            // The retired state is genuinely unreadable. A retry that re-enters the source-drain loop would fail here.
            Assert.Throws<InvalidOperationException>(() => actor.StateRevision);
            next = new(broker, opening, closing, trades, new EsDailyExecutionSourceBuffer(64), options, nextPermit, risk, TimeProvider.System);
            Assert.Equal("ES_DAILY.EXECUTION.PREVIOUS_RUN_STILL_ATTACHED", Assert.Throws<InvalidOperationException>(() => host.AttachRun(next)).Message);
            await session.DisposeAsync();
            Assert.Null(slot.State); Assert.Equal(2, binding.Releases);
            Assert.Same(actor, host.ExecutionActor); Assert.Same(worker, workerField.GetValue(actor)); Assert.True(worker.IsAlive);
            // The existing host remains usable, rather than being replaced to hide failed cleanup.
            host.AttachRun(next); Assert.Same(next, slot.State); host.ReleaseRun(next, nextPermit);
            Assert.Null(slot.State); Assert.True(next.IsRetired); Assert.Equal(3, binding.Releases);
            await session.DisposeAsync(); Assert.Equal(3, binding.Releases);
            Assert.Same(worker, workerField.GetValue(actor)); Assert.True(worker.IsAlive);
        }
        finally
        {
            // Keep a failed regression from leaking the real component worker/lane lock.
            if (slot.State is { } retained) host.ReleaseRun(retained, ReferenceEquals(retained, next) ? nextPermit : permit);
            await host.DisposeAsync();
            Assert.False(worker.IsAlive);
        }
    }
}
