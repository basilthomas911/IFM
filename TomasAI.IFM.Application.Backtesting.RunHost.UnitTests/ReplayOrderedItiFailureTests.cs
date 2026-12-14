using System.Reflection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.MarketData.OperationsHealth;
using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Application.Storage.EventSourceDb;
using TomasAI.IFM.Domain.MarketData.Analytics.FuturesItiSignal.Command.Actor;
using TomasAI.IFM.Domain.MarketData.Analytics.FuturesItiSignal.Command.State;
using TomasAI.IFM.Domain.MarketData.Analytics.FuturesItiSignal.Realtime;
using TomasAI.IFM.Domain.MarketData.Analytics.FuturesItiSignal.Realtime.Actor;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Commands;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.EventSourcing;
using TomasAI.IFM.Shared.EventSourcing.ViewModels;
using TomasAI.IFM.Shared.MarketData.Contracts.TickAggregation;

namespace TomasAI.IFM.Application.Backtesting.RunHost.UnitTests;

/// <summary>Actual ordered worker/WAL/registry and resident admission, with explicit
/// in-memory storage and command-handler fault boundaries; not PostgreSQL/trading proof.</summary>
[Collection("Ordered ITI replay context")]
public sealed class ReplayOrderedItiFailureTests
{
    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public async Task Processing_and_postprocessing_are_joined_before_last_ticket_completes(bool processingFailure, bool callbackFailure)
    {
        var directory = Path.Combine(Path.GetTempPath(), "ifm-ordered-failure-" + Guid.NewGuid().ToString("N"));
        var oldHealth = FuturesItiOrderedIngress.AllowsEntries; var oldReason = FuturesItiOrderedIngress.StatusReason;
        var clock = new ReplayTimeProvider(new(2026, 11, 4, 14, 30, 0, TimeSpan.Zero), new(Guid.NewGuid(), 1));
        var barrier = new ReplayCausalBarrier(clock.Identity); var registry = new ReplayCausalWorkRegistry(clock, barrier);
        var original = new IOException("Exact controlled post-durable-admission failure");
        var reached = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var callbackReached = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var callbackRelease = new ManualResetEventSlim();
        var stored = new List<FuturesItiJournalInput>(); var callbackArmed = 0; var callbackUsed = 0;
        FuturesItiOrderedRuntime? runtime = null; Owner? actor = null; FuturesItiResidentCoordinator? resident = null;
        try
        {
            await using var wal = new FuturesItiInputWal(Path.Combine(directory, "source"));
            var database = Substitute.For<IEventSourceActorDbContext>(); var session = Substitute.For<IEventSourceResidentSession>();
            session.IsUsable.Returns(true); session.JournalNamespace.Returns("controlled-test");
            database.OpenResidentSessionAsync(Arg.Any<long>(), Arg.Any<CancellationToken>()).Returns(session);
            session.ExecuteAsync(Arg.Any<Func<EnlistedEventTransaction, CancellationToken, Task<IReadOnlyList<long>>>>(), Arg.Any<CancellationToken>())
                .Returns(call => call.Arg<Func<EnlistedEventTransaction, CancellationToken, Task<IReadOnlyList<long>>>>()(null!, call.Arg<CancellationToken>()));
            database.AppendFuturesItiInputsAsync(Arg.Any<EnlistedEventTransaction>(), Arg.Any<IReadOnlyList<FuturesItiJournalInput>>(), Arg.Any<CancellationToken>())
                .Returns(call => { stored.AddRange(call.Arg<IReadOnlyList<FuturesItiJournalInput>>()); return Task.FromResult<IReadOnlyList<long>>([1]); });
            resident = await FuturesItiResidentCoordinator.OpenAsync(database);
            var repository = Substitute.For<IFuturesItiResidentRepository>(); repository.ResidentStore.Returns(resident);
            repository.LoadStateAsync(Arg.Any<ICommand>(), Arg.Any<CancellationToken>()).Returns(new FuturesItiSignalCommandState());
            var ownerContext = Substitute.For<IFuturesItiSignalCommandContext>();
            ownerContext.Logger.Returns(NullLogger<FuturesItiSignalCommandActor>.Instance);
            ownerContext.Telemetry.Returns(new FuturesItiSignalRuntimeTelemetry(clock));
            ownerContext.DbEventSource.Returns(database);
            ownerContext.ActorId.Returns(new ActorMailboxId(ActorType.Command, "FuturesItiSignalCommand"));
            actor = new Owner(ownerContext, async () =>
            {
                Assert.Single(stored); // The actual coordinator admission reached the storage boundary.
                var retained = new List<FuturesItiInputWal.Record>(); await foreach (var row in wal.ReplayAsync()) retained.Add(row);
                Assert.Empty(retained); // The actual ordered reader already ACKed its WAL.
                reached.SetResult(); await release.Task;
                if (processingFailure) throw original;
                Volatile.Write(ref callbackArmed, 1);
            });
            typeof(FuturesItiSignalCommandActor).GetField("_repo", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(actor, repository);
            // The actual sealed dispatcher and ITI calculation run with explicit
            // in-memory repository/audit boundaries; no database commit is claimed.
            var audit = Substitute.For<ICommandAuditLogger>();
            typeof(TomasAI.IFM.Application.EventModelActor.BaseEventSourceCommandActor<FuturesItiSignalCommandActor>)
                .GetField("_commandAuditLogger", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(actor, audit);
            Endpoint("Register", actor);
            var context = Substitute.For<IFuturesItiSignalRealtimeContext>(); context.BusinessClock.Returns(clock);
            var container = Substitute.For<IContainerInstance>(); container.Resolve<IReplayDeferredWorkTracker>().Returns(registry); context.Container.Returns(container);
            var telemetry = new FuturesItiSignalRuntimeTelemetry(clock);
            context.Telemetry.Returns(_ =>
            {
                if (Volatile.Read(ref callbackArmed) != 0 && Interlocked.Exchange(ref callbackUsed, 1) == 0)
                {
                    if (actor?.ObservedFailure is { } unexpected) throw new InvalidOperationException(unexpected.ToString());
                    callbackReached.SetResult(); Assert.True(callbackRelease.Wait(TimeSpan.FromSeconds(5)));
                    if (callbackFailure) throw original;
                }
                return telemetry;
            });
            context.HealthEvidence.Returns(new LivePipelineEvidence(clock));
            var logger = Substitute.For<ILogger<FuturesItiSignalRealtimeActor>>(); context.Logger.Returns(logger);
            var frame = barrier.BeginFrame(clock.Identity, 1); Guid commandId;
            using (registry.EnterRoot(frame))
            {
                runtime = (FuturesItiOrderedRuntime)Activator.CreateInstance(typeof(FuturesItiOrderedRuntime), BindingFlags.NonPublic | BindingFlags.Instance, null, [context, wal, directory], null)!;
                var at = clock.GetUtcNow().UtcDateTime;
                var input = new GenerateFuturesItiSignalCommand("ES20261218", new(2026, 11, 4), TimeFrameType.Daily, at, 6100, 20)
                { InputsFrozen = true, CommandId = Guid.NewGuid(), SourceCursor = new("GLBX.MDP3", 1, 42, Guid.NewGuid(), 1, 1, at, at) };
                input = input with { Subject = new(ActorType.Command, GenerateFuturesItiSignalCommand.Actor, GenerateFuturesItiSignalCommand.Verb, input.EntityId.Format()) };
                commandId = input.CommandId; MessageOrigins.Capture(input, clock);
                var position = await wal.AppendAsync(FuturesItiJournalEnvelope.Encode(input), default);
                var queued = Activator.CreateInstance(typeof(FuturesItiOrderedRuntime).GetNestedType("Queued", BindingFlags.NonPublic)!, [input, position])!;
                await (ValueTask)typeof(FuturesItiOrderedRuntime).GetMethod("EnqueueFrozenAsync", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(runtime, [queued, CancellationToken.None])!;
            }
            frame.CompleteAfterDurableEffectsRegistered();
            var drain = barrier.WaitForQuiescenceAsync(default);
            await Task.WhenAny(reached.Task, drain).WaitAsync(TimeSpan.FromSeconds(5));
            if (drain.IsFaulted) await drain;
            await reached.Task;
            Assert.False(drain.IsCompleted); release.SetResult();
            if (!processingFailure)
            {
                await callbackReached.Task.WaitAsync(TimeSpan.FromSeconds(5));
                // Old ordering completed the ticket BEFORE this real telemetry getter.
                Assert.False(drain.IsCompleted); Assert.Throws<InvalidOperationException>(() => barrier.BeginFrame(clock.Identity, 2));
                callbackRelease.Set();
            }
            if (processingFailure || callbackFailure)
            {
                var error = await Assert.ThrowsAsync<InvalidOperationException>(() => drain.WaitAsync(TimeSpan.FromSeconds(5)));
                Assert.Same(original, error.InnerException); Assert.Contains(commandId.ToString("N"), error.Message);
                Assert.True(barrier.OutstandingCount > 0);
                await runtime.DisposeAsync();
                Assert.Contains(logger.ReceivedCalls(), call => call.GetMethodInfo().Name == "Log" && ReferenceEquals(call.GetArguments()[3], original));
                Assert.Contains(original.Message, runtime.DrainStatus.ToString());
            }
            else
            {
                await drain.WaitAsync(TimeSpan.FromSeconds(5)); Assert.Equal(0, barrier.OutstandingCount);
                // Advance immediately when the root observes completion: all old callbacks/scopes are gone.
                clock.AdvanceClockTo(clock.GetUtcNow().AddSeconds(1)); var next = barrier.BeginFrame(clock.Identity, 2);
                next.CompleteAfterDurableEffectsRegistered();
                // Failed=false shutdown seals source epochs, so use the exact no-source state fixture.
                await runtime.DisposeAsync(); Assert.DoesNotContain("REPLAY.CAUSAL_SCOPE_EXPIRED", runtime.DrainStatus.ToString());
            }
            Assert.Single(stored); // No retry forged another durable admission.
        }
        finally
        {
            release.TrySetResult(); callbackRelease.Set(); Volatile.Write(ref callbackArmed, 0);
            try { if (runtime is not null) await runtime.DisposeAsync(); }
            finally { if (actor is not null) Endpoint("Unregister", actor); if (resident is not null) await resident.DisposeAsync(); }
            FuturesItiOrderedIngress.SetHealth(oldHealth, oldReason); if (Directory.Exists(directory)) Directory.Delete(directory, true);
        }
    }
    [Fact]
    public async Task Canceled_real_channel_write_rejects_only_never_admitted_work_and_preserves_WAL()
    {
        var directory = Path.Combine(Path.GetTempPath(), "ifm-ordered-cancel-" + Guid.NewGuid().ToString("N"));
        var oldHealth = FuturesItiOrderedIngress.AllowsEntries; var oldReason = FuturesItiOrderedIngress.StatusReason;
        var clock = new ReplayTimeProvider(new(2026, 11, 4, 14, 30, 0, TimeSpan.Zero), new(Guid.NewGuid(), 1));
        var barrier = new ReplayCausalBarrier(clock.Identity); var registry = new ReplayCausalWorkRegistry(clock, barrier);
        FuturesItiOrderedRuntime? runtime = null;
        try
        {
            await using var wal = new FuturesItiInputWal(directory); var context = Context(clock, registry);
            var frame = barrier.BeginFrame(clock.Identity, 1);
            using (registry.EnterRoot(frame))
            {
                runtime = Runtime(context, wal, directory);
                var at = clock.GetUtcNow().UtcDateTime; var input = Input(at);
                var bytes = FuturesItiJournalEnvelope.Encode(input); var position = await wal.AppendAsync(bytes, default);
                using var canceled = new CancellationTokenSource(); canceled.Cancel();
                await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await Enqueue(runtime, Queued(input, position), canceled.Token));
                Assert.Equal(0, runtime.DrainStatus.Pending);
                var rows = new List<FuturesItiInputWal.Record>(); await foreach (var row in wal.ReplayAsync()) rows.Add(row);
                Assert.Equal(bytes, Assert.Single(rows).Payload);
            }
            frame.CompleteAfterDurableEffectsRegistered(); await barrier.WaitForQuiescenceAsync(default);
            Assert.Equal(0, barrier.OutstandingCount);
        }
        finally
        {
            if (runtime is not null) await runtime.DisposeAsync(); FuturesItiOrderedIngress.SetHealth(oldHealth, oldReason);
            if (Directory.Exists(directory)) Directory.Delete(directory, true);
        }
    }

    [Fact]
    public async Task Secondary_settled_ticket_report_failure_does_not_mask_original_or_skip_unfinished_member()
    {
        var directory = Path.Combine(Path.GetTempPath(), "ifm-ordered-report-" + Guid.NewGuid().ToString("N"));
        var oldHealth = FuturesItiOrderedIngress.AllowsEntries; var oldReason = FuturesItiOrderedIngress.StatusReason;
        var clock = new ReplayTimeProvider(new(2026, 11, 4, 14, 30, 0, TimeSpan.Zero), new(Guid.NewGuid(), 1));
        var barrier = new ReplayCausalBarrier(clock.Identity); var registry = new ReplayCausalWorkRegistry(clock, barrier);
        FuturesItiOrderedRuntime? runtime = null;
        try
        {
            Assert.Null(FuturesItiLocalCommandEndpoint.Current);
            await using var wal = new FuturesItiInputWal(directory); var context = Context(clock, registry);
            var frame = barrier.BeginFrame(clock.Identity, 1);
            using (registry.EnterRoot(frame))
            {
                runtime = Runtime(context, wal, directory); var at = clock.GetUtcNow().UtcDateTime;
                var first = Substitute.For<IReplayDeferredWork>(); var second = Substitute.For<IReplayDeferredWork>();
                first.When(x => x.ReportFailure(Arg.Any<Exception>())).Do(_ => throw new InvalidOperationException("Secondary completed ticket"));
                var queuedType = typeof(FuturesItiOrderedRuntime).GetNestedType("Queued", BindingFlags.NonPublic)!;
                var records = (System.Collections.IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(queuedType))!;
                foreach (var ticket in new[] { first, second })
                {
                    var queued = Queued(Input(at), new(1, 1)); queuedType.GetProperty("ReplayWork", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(queued, ticket);
                    records.Add(queued);
                }
                var processing = (Task)typeof(FuturesItiOrderedRuntime).GetMethod("ProcessBatchAsync", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(runtime, [records])!;
                var error = await Assert.ThrowsAsync<InvalidOperationException>(() => processing);
                Assert.Equal("ITI fenced command owner is not available.", error.Message);
                first.Received(1).ReportFailure(Arg.Is<Exception>(x => ReferenceEquals(x, error)));
                second.Received(1).ReportFailure(Arg.Is<Exception>(x => ReferenceEquals(x, error)));
                first.DidNotReceive().ConfirmCompleted(); second.DidNotReceive().ConfirmCompleted();
                // A later generic health failure cannot replace the first concrete failure, even empty-message errors.
                var fail = typeof(FuturesItiOrderedRuntime).GetMethod("Fail", BindingFlags.NonPublic | BindingFlags.Instance)!;
                fail.Invoke(runtime, [new IOException(""), null]); fail.Invoke(runtime, [new IOException("Secondary failure"), null]);
                Assert.Equal("", typeof(FuturesItiOrderedRuntime).GetField("failure", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(runtime));
            }
            frame.CompleteAfterDurableEffectsRegistered();
        }
        finally
        {
            if (runtime is not null) await runtime.DisposeAsync(); FuturesItiOrderedIngress.SetHealth(oldHealth, oldReason);
            if (Directory.Exists(directory)) Directory.Delete(directory, true);
        }
    }

    static IFuturesItiSignalRealtimeContext Context(ReplayTimeProvider clock, ReplayCausalWorkRegistry registry)
    {
        var context = Substitute.For<IFuturesItiSignalRealtimeContext>(); context.BusinessClock.Returns(clock);
        var container = Substitute.For<IContainerInstance>(); container.Resolve<IReplayDeferredWorkTracker>().Returns(registry); context.Container.Returns(container);
        context.Telemetry.Returns(new FuturesItiSignalRuntimeTelemetry(clock)); context.HealthEvidence.Returns(new LivePipelineEvidence(clock));
        context.Logger.Returns(NullLogger<FuturesItiSignalRealtimeActor>.Instance); return context;
    }
    static FuturesItiOrderedRuntime Runtime(IFuturesItiSignalRealtimeContext context, FuturesItiInputWal wal, string directory)
        => (FuturesItiOrderedRuntime)Activator.CreateInstance(typeof(FuturesItiOrderedRuntime), BindingFlags.NonPublic | BindingFlags.Instance, null, [context, wal, directory], null)!;
    static GenerateFuturesItiSignalCommand Input(DateTime at) => new("ES20261218", new(2026, 11, 4), TimeFrameType.Daily, at, 6100, 20)
        { InputsFrozen = true, CommandId = Guid.NewGuid(), SourceCursor = new("GLBX.MDP3", 1, 42, Guid.NewGuid(), 1, 1, at, at) };
    static object Queued(GenerateFuturesItiSignalCommand input, FuturesItiInputWal.Position position)
        => Activator.CreateInstance(typeof(FuturesItiOrderedRuntime).GetNestedType("Queued", BindingFlags.NonPublic)!, [input, position])!;
    static async ValueTask Enqueue(FuturesItiOrderedRuntime runtime, object queued, CancellationToken token)
        => await (ValueTask)typeof(FuturesItiOrderedRuntime).GetMethod("EnqueueFrozenAsync", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(runtime, [queued, token])!;

    static void Endpoint(string method, Owner actor) => typeof(FuturesItiLocalCommandEndpoint).GetMethod(method, BindingFlags.NonPublic | BindingFlags.Static)!.Invoke(null, [actor]);
    sealed class Owner(IFuturesItiSignalCommandContext context, Func<Task> execute)
        : FuturesItiSignalCommandActor(context, new() { FuturesItiOrderedIntakeEnabled = true, FuturesItiSignal = new() { Enabled = true } })
    {
        internal Exception? ObservedFailure;
        protected override ValueTask<ServiceResult<GuidResult>> HandleCommandExceptionAsync(ICommandActorContext<FuturesItiSignalCommandActor> context, ActorThreadId threadId, ICommand command, Exception error)
        {
            ObservedFailure = error; return ValueTask.FromResult<ServiceResult<GuidResult>>(new ServiceFailed<GuidResult>(1, error.Message));
        }
        protected override async ValueTask<IAsyncDisposable?> AcquireCommittedCommandScopeAsync(CancellationToken token)
        {
            await execute(); return null;
        }
        protected override ValueTask OnCommandFinishedAsync(ICommandActorContext<FuturesItiSignalCommandActor> context, ICommand? command)
            => ValueTask.CompletedTask;
    }
}
