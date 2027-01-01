using System.Reflection;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using TomasAI.IFM.Application.TradeBroker.Contracts;
using TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Command.Actor;
using TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Command.Model;
using TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Persistence;
using TomasAI.IFM.Domain.Portfolio.Shared.Execution.EsDaily;
using TomasAI.IFM.Framework.SequenceId;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.Time;

namespace TomasAI.IFM.Domain.Portfolio.UnitTests.Execution;

/// <summary>Actual physical actor/worker lifetime, with mocked refusals and component risk
/// vectors. No PostgreSQL, real broker or profitable financial lifecycle is qualified.</summary>
public sealed class EsDailyResidentActorLifetimeTests
{
    [Fact]
    public async Task One_started_actor_processes_two_fresh_run_states_without_restarting_worker()
    {
        await using var host = await Host.StartAsync();
        var first = host.CreateRun(); var second = host.CreateRun();
        Assert.NotSame(first.State.State, second.State.State);
        Assert.NotSame(first.State.Clock, second.State.Clock);
        Assert.NotEqual(first.Clock.RunId, second.Clock.RunId);
        var worker = host.Worker; var watchdog = host.Watchdog;
        await ExecuteAndRetire(host, first);
        using (host.Accessor.Enter(second.State))
        {
            host.Actor.AttachResidentRun(second.State);
            Assert.Equal(0, host.Actor.StateRevision);
            Assert.Null(second.State.State.Grant);
            Assert.Empty(second.State.State.Consumed); Assert.Empty(second.State.State.Holds);
        }
        await ExecuteAndRetire(host, second, attached: true);
        Assert.Same(worker, host.Worker); Assert.Same(watchdog, host.Watchdog);
        Assert.True(worker.IsAlive); Assert.Equal(1, host.StartupCalls);
        Assert.Equal(2, host.Accessor.Captures); Assert.Equal(2, host.Accessor.Releases);
        Assert.Equal(2, host.Accessor.WorkerEntries);
        Assert.True(first.State.Retired); Assert.True(second.State.Retired);
        Assert.NotEqual(first.State.State.OwnerGeneration, second.State.State.OwnerGeneration);
        Assert.Single(first.State.State.Consumed); Assert.Single(second.State.State.Consumed);
    }

    [Fact]
    public async Task Attachment_requires_exact_current_run_and_rejects_retired_state()
    {
        await using var host = await Host.StartAsync();
        var first = host.CreateRun(); var second = host.CreateRun();
        Assert.Throws<InvalidOperationException>(() => host.Actor.AttachResidentRun(first.State));
        using (host.Accessor.Enter(first.State))
        {
            Assert.Throws<InvalidOperationException>(() => host.Actor.AttachResidentRun(second.State));
            host.Actor.AttachResidentRun(first.State);
            Assert.Equal("ES_DAILY.EXECUTION.PREVIOUS_RUN_STILL_ATTACHED", Assert.Throws<InvalidOperationException>(() =>
                host.Actor.AttachResidentRun(first.State)).Message);
            using (host.Accessor.Enter(second.State))
                Assert.Equal("ES_DAILY.EXECUTION.PREVIOUS_RUN_STILL_ATTACHED", Assert.Throws<InvalidOperationException>(() =>
                    host.Actor.AttachResidentRun(second.State)).Message);
            host.Actor.RetireResidentRun(first.State, first.Permit);
            Assert.Throws<InvalidOperationException>(() => host.Actor.AttachResidentRun(first.State));
            Assert.Throws<InvalidOperationException>(() => _ = host.Actor.StateRevision);
        }
    }

    [Fact]
    public async Task Retirement_requires_original_permit_and_disarm_instead_of_actor_reset()
    {
        await using var host = await Host.StartAsync(); var run = host.CreateRun();
        using (host.Accessor.Enter(run.State))
        {
            host.Actor.AttachResidentRun(run.State); Arm(host, run);
            Assert.Throws<InvalidOperationException>(() => host.Actor.RetireResidentRun(run.State, new()));
            Assert.Throws<InvalidOperationException>(() => host.Actor.RetireResidentRun(run.State, run.Permit));
            Assert.True(host.Actor.IsPrepared);
            Disarm(host, run); host.Actor.RetireResidentRun(run.State, run.Permit);
        }
        Assert.True(host.Worker.IsAlive); Assert.Equal(1, host.StartupCalls);
    }
    static async Task ExecuteAndRetire(Host host, Run run, bool attached = false)
    {
        ValueTask<EsDailySubmissionResult> pending;
        using (host.Accessor.Enter(run.State))
        {
            if (!attached) host.Actor.AttachResidentRun(run.State);
            Arm(host, run);
            Assert.True(host.Actor.ApplyPreparedControl(run.Values.Exposure(1, []) with
            { EntityId = new(host.Options.Lane), Subject = Subject(host, AdoptEsDailyExposureEvidenceCommand.Verb) }, run.Permit).Success);
            var command = run.Values.Opening(run.Values.Proposal() with { ConsumptionKey = "same-prepared-entry" }) with
            { EntityId = new(host.Options.Lane), Subject = Subject(host, SubmitEsDailyOpeningCommand.Verb), OrderId = 0, TradeId = 0 };
            pending = host.Actor.TryExecute(command);
        }
        // The worker must enter its captured Run after the caller's ambient scope expires.
        Assert.Equal("Refused", (await pending.AsTask().WaitAsync(TimeSpan.FromSeconds(5))).Outcome);
        using (host.Accessor.Enter(run.State))
        {
            Assert.Empty(run.State.State.Holds); Assert.Equal(0, run.State.State.AdmissionView.SignedPosition);
            Assert.True(host.Actor.StateRevision > 0);
            Disarm(host, run); host.Actor.RetireResidentRun(run.State, run.Permit);
        }
    }
    static ActorSubject Subject(Host host, string verb) => new(ActorType.Command, ArmEsDailyExecutionCommand.Actor, verb, host.Options.Lane);
    static void Arm(Host host, Run run) => Assert.True(host.Actor.ApplyPreparedControl(new ArmEsDailyExecutionCommand
    {
        CommandId = Guid.NewGuid(), EntityId = new(host.Options.Lane), Subject = Subject(host, ArmEsDailyExecutionCommand.Verb),
        OwnerGeneration = run.Values.Generation, Grant = run.Values.Grant with { Lane = host.Options.Lane, AccountAlias = host.Account },
        BrokerOwnerEpoch = 1, RecoveryCommitRevision = 1
    }, run.Permit).Success);
    static void Disarm(Host host, Run run) => Assert.True(host.Actor.ApplyPreparedControl(new DisarmEsDailyExecutionCommand
    {
        CommandId = Guid.NewGuid(), EntityId = new(host.Options.Lane), Subject = Subject(host, DisarmEsDailyExecutionCommand.Verb),
        OwnerGeneration = run.Values.Generation, Reason = "ComponentRunComplete"
    }, run.Permit).Success);
    sealed record Run(EsDailyExecutionActorRunState State, EsDailyExecutionHostPermit Permit, EsDailyExecutionStateTests.Fixture Values, Clock Clock);
    sealed class Clock : TimeProvider, IMessageClockIdentity
    {
        public Guid? RunId { get; } = Guid.NewGuid();
        public Guid? Generation { get; } = Guid.NewGuid();
        public string ClockDomainId => "resident-component/" + RunId;
        public override DateTimeOffset GetUtcNow() => new(EsDailyExecutionStateTests.Fixture.Now);
    }
    sealed class Accessor : IEsDailyExecutionActorRunAccessor
    {
        readonly AsyncLocal<Scope?> current = new();
        public int Captures, Releases, WorkerEntries;
        public EsDailyExecutionActorRunState RequireCurrent() => current.Value is { Alive: true } scope ? scope.Run
            : throw new InvalidOperationException("Component explicit Run scope required.");
        public IDisposable Enter(EsDailyExecutionActorRunState run)
        { var scope = new Scope(this, run, current.Value); current.Value = scope; return scope; }
        public IEsDailyExecutionActorRunLease CaptureCurrent()
        { Interlocked.Increment(ref Captures); return new Capture(this, RequireCurrent()); }
        sealed class Scope(Accessor owner, EsDailyExecutionActorRunState run, Scope? previous) : IDisposable
        {
            public readonly EsDailyExecutionActorRunState Run = run;
            public bool Alive = true;
            public void Dispose()
            {
                if (!Alive) return;
                if (!ReferenceEquals(owner.current.Value, this)) throw new InvalidOperationException("Component scope order.");
                Alive = false; owner.current.Value = previous;
            }
        }
        sealed class Capture(Accessor owner, EsDailyExecutionActorRunState run) : IEsDailyExecutionActorRunLease
        {
            int disposed;
            public IDisposable Enter()
            {
                ObjectDisposedException.ThrowIf(Volatile.Read(ref disposed) != 0, this);
                Interlocked.Increment(ref owner.WorkerEntries); return owner.Enter(run);
            }
            public void Dispose() { if (Interlocked.Exchange(ref disposed, 1) == 0) Interlocked.Increment(ref owner.Releases); }
        }
    }
    sealed class RiskVector : IEsDailyPortfolioRiskEvaluator
    {
        public EsDailyPortfolioRiskEvaluation Calculate(EsDailyExecutionGrant grant, EsDailyExecutionProposal proposal, DateTime atUtc)
            => new(true, "supplied-component-vector", proposal.IndependentlyDerivedRequirements,
                new(Guid.Parse("11000000-0000-0000-0000-000000000001"), 1, grant.PolicyHash, 1, proposal.IndependentlyDerivedRequirements.ContentHash));
    }
    sealed class Pool(SequenceName sequence, long next = 0) : ICachedSequenceIdPool
    {
        long counter = next;
        public string Owner => "resident-component";
        public SequenceName Sequence => sequence;
        public int Available => 1000;
        public bool TryGetNext(out long identifier) { identifier = Interlocked.Increment(ref counter); return true; }
        public ValueTask ReplenishAsync(CancellationToken cancellationToken = default)
            => throw new InvalidOperationException("No database allocation in actor component submission.");
    }
    sealed class Host : IAsyncDisposable
    {
        public readonly Accessor Accessor = new();
        public readonly string Account = "resident-component-" + Guid.NewGuid().ToString("N");
        public readonly EsDailyExecutionRuntimeOptions Options;
        readonly ICommandActorContext<EsDailyTradeExecutionCommandActor> context = Substitute.For<ICommandActorContext<EsDailyTradeExecutionCommandActor>>();
        readonly CancellationTokenSource stop = new();
        readonly List<Task> writers = [];
        public EsDailyTradeExecutionCommandActor Actor = null!;
        public int StartupCalls;
        public Thread Worker => (Thread)typeof(EsDailyTradeExecutionCommandActor).GetField("worker", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(Actor)!;
        public object Watchdog => typeof(EsDailyTradeExecutionCommandActor).GetField("watchdog", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(Actor)!;
        Host() => Options = new(true, $"Emulator/{Account}/ES/Daily", TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(2));
        public static async Task<Host> StartAsync()
        {
            var host = new Host();
            host.context.ActorId.Returns(new ActorMailboxId(ActorType.Command, EsDailyTradeExecutionCommandActor.ActorName));
            var bootstrap = new ActorSystemBootstrap();
            bootstrap.RequireCoordinatedStartup(); bootstrap.Complete(); await bootstrap.ActivateAsync(default);
            host.Actor = EsDailyTradeExecutionCommandActor.CreateResident(host.context, host.Options, bootstrap, host.Accessor, NullLogger<EsDailyTradeExecutionCommandActor>.Instance);
            await ((ICommandActor<EsDailyTradeExecutionCommandActor>)host.Actor).OnStartup(host.context);
            host.StartupCalls++;
            return host;
        }
        public Run CreateRun()
        {
            var clock = new Clock(); var permit = new EsDailyExecutionHostPermit();
            var broker = Substitute.For<ITradeBroker>();
            broker.AccountAlias.Returns(Account); broker.Environment.Returns(BrokerEnvironment.Emulator);
            broker.SupportsAcknowledgedSubmissionRecovery.Returns(true);
            broker.SubmitAcknowledgedAsync(Arg.Any<BrokerOrderRequest>(), Arg.Any<BrokerSubmissionIdentity>(), default)
                .Returns(call =>
                {
                    var request = call.Arg<BrokerOrderRequest>() ?? throw new InvalidOperationException("Component order required.");
                    return ValueTask.FromResult(new BrokerAcknowledgedSubmissionReceipt(false,
                        request.OperationId, request.BrokerOrderId, 1, "component-refusal", EsDailyExecutionStateTests.Fixture.Now));
                });
            var sources = new EsDailyExecutionSourceBuffer(64);
            writers.Add(sources.RunWriterAsync((_, _) => Task.CompletedTask, stop.Token));
            var state = new EsDailyExecutionActorRunState(broker, new Pool(SequenceName.Trade_OrderId),
                new Pool(SequenceName.Trade_OrderId, 1000000), new Pool(SequenceName.Trade_TradeId), sources,
                Options, permit, new RiskVector(), clock);
            return new(state, permit, new(), clock);
        }
        public async ValueTask DisposeAsync()
        {
            await Actor.DisposeAsync(); stop.Cancel();
            foreach (var writer in writers) try { await writer; } catch (OperationCanceledException) { }
            stop.Dispose();
        }
    }
}
