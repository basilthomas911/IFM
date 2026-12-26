using TomasAI.IFM.Shared.Identity;
using TomasAI.IFM.Application.Identity;
using Microsoft.Extensions.Logging;
using NATS.Client.Core;
using TomasAI.IFM.Application.TradeBroker.Contracts;
using TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Command.Actor;
using TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Command.Model;
using TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Command.State;
using TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Persistence;
using TomasAI.IFM.Domain.Portfolio.Shared.Execution.EsDaily;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.Commands;
using TomasAI.IFM.Framework.SequenceId;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;

namespace TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;

/// <summary>One physical emulator owner. The caller supplies the committed grant and a durable recovery attempt ID.</summary>
public sealed class EsDailyExecutionSession : IAsyncDisposable
{
    readonly EsDailyExecutionHostPermit permit = new();
    readonly CancellationTokenSource lifetime = new();
    readonly EsDailyExecutionSourceBuffer buffer;
    readonly EsDailyTradeExecutionCommandActor actor;
    readonly EsDailyExecutionGrant grant;
    readonly TimeProvider clock;
    readonly List<IDisposable> schedules = [];
    readonly TimeSpan timeout;
    readonly object sync = new();
    Task? shutdown;
    Task? writer;
    Task? refresh;
    Task? refill;
    readonly SequenceIdPoolRefillWorker[] workers;
    public Exception? RefillFailure => workers.Select(x => x.LastFailure).FirstOrDefault(x => x is not null);
    readonly CancellationTokenSource stopRefresh = new();
    long freshThrough;
    Exception? refreshFailure;
    public Exception? Failure => Volatile.Read(ref refreshFailure) ?? buffer.LastFailure;
    EsDailyExecutionNatsSubscription? subscription;
    int active;
    EsDailyExecutionCommandProducer Producer { get; }

    /// <summary>Typed in-process entry. The actor is the sole admission and acknowledgment authority.</summary>
    public ValueTask<EsDailySubmissionResult> SubmitOpeningAsync(ExecuteRiskManagementPipelineCommand calculation,
        EsDailyExecutionPolicy policy)
    {
        if (!IsReady) return Rejected("SessionNotReady");
        if (!Producer.TryCreateOpening(calculation, policy, out var opening, out var reason)) return Rejected(reason);
        return actor.TryExecute(opening!);
    }

    public ValueTask<EsDailySubmissionResult> SubmitClosingAsync(Guid decisionId, EsDailyExecutionPolicy policy,
        long ordinal, decimal price)
    {
        // A matched close may still reduce exposure after the opening authority expires.
        if (Volatile.Read(ref active) == 0 ||
            !Producer.TryCreateClosing(decisionId, policy, ordinal, price, out var closing))
            return Rejected("MatchedPositionRequired");
        return actor.TryExecute(closing!);
    }

    static ValueTask<EsDailySubmissionResult> Rejected(string reason)
        => ValueTask.FromResult(new EsDailySubmissionResult(Guid.Empty, Guid.Empty, "Rejected", reason));
    public long DurableRevision => buffer.DurableRevision;
    public bool ReplayCoordinated => clock is TomasAI.IFM.Shared.Time.IMessageFrameClockIdentity;
    public long OwnerEpoch { get; private set; }
    public bool IsReady => Volatile.Read(ref active) != 0 && actor.IsPrepared && !actor.IsStalled &&
        buffer.IsHealthy && grant.ValidUntilUtc > clock.GetUtcNow().UtcDateTime && Failure is null &&
        clock.GetUtcNow().UtcTicks <= Interlocked.Read(ref freshThrough);

    EsDailyExecutionSession(EsDailySingleActorExecutionProfile profile, EsDailyExecutionGrant grant,
        ICommandActorContext<EsDailyTradeExecutionCommandActor> context, ActorSystemBootstrap bootstrap,
        ITradeBroker broker, ICachedSequenceIdPool openings, ICachedSequenceIdPool closes, ICachedSequenceIdPool trades,
        IEsDailyPortfolioRiskEvaluator evaluator, ILogger<EsDailyTradeExecutionCommandActor> logger, TimeProvider clock)
    {
        this.grant = grant;
        this.clock = clock;
        workers = [new(closes, profile.IdentifierLowWatermark), new(openings, profile.IdentifierLowWatermark),
            new(trades, profile.IdentifierLowWatermark)];
        timeout = TimeSpan.FromSeconds(profile.ShutdownDeadlineSeconds);
        buffer = new(profile.SourceOutputSlots, clock is TomasAI.IFM.Shared.Time.IMessageFrameClockIdentity);
        Producer = new(permit,clock);
        actor = new(context, broker, openings, closes, trades, buffer,
            new(true, grant.Lane, TimeSpan.FromMilliseconds(profile.MaximumEvidenceAgeMilliseconds), timeout)
            {
                DispatchSoftDeadline = TimeSpan.FromMilliseconds(profile.AcknowledgmentSoftDeadlineMilliseconds),
                OwnerStallDeadline = TimeSpan.FromSeconds(profile.OwnerStallDeadlineSeconds)
            }, permit, bootstrap, evaluator, logger, clock);
    }

    public static async Task<EsDailyExecutionSession> StartAsync(EsDailySingleActorExecutionProfile profile,
        EsDailyExecutionGrant grant, Guid attempt, ICommandActorContext<EsDailyTradeExecutionCommandActor> context,
        ActorSystemBootstrap bootstrap, ITradeBroker broker, ISequenceIdApi identifiers, IEsDailyPortfolioRiskEvaluator evaluator,
        ILogger<EsDailyTradeExecutionCommandActor> logger, EsDailyExecutionEventStore store,
        EsDailySubmissionRecoveryStore recovery, INatsConnection connection,
        Func<IReadOnlyList<EsDailyTradeExecutionChangedEvent>, CancellationToken, Task> publishCommitted,
        CancellationToken token, TimeProvider? businessClock = null, IReplayBusinessScheduler? scheduler = null)
    {
        token.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(publishCommitted);
        var clock = businessClock ?? TimeProvider.System;
        if (clock is TomasAI.IFM.Shared.Time.IMessageFrameClockIdentity &&
            (scheduler is null || !ReferenceEquals(scheduler.BusinessClock, clock)))
            throw new InvalidOperationException("BACKTEST.EXECUTION.SCHEDULER_NOT_BOUND");
        if (!profile.Enabled || profile.Version != 1 || profile.RecoveryContractVersion != 1 ||
            profile.AcknowledgmentContractVersion != 1 || profile.GrantId != grant.GrantId ||
            profile.OwnerGeneration != grant.OwnerGeneration || profile.MinimumGrantRevision <= 0 ||
            profile.MinimumGrantRevision > grant.GrantRevision || profile.ExactContract != grant.ExactContract ||
            profile.PolicyManifestHash != grant.PolicyHash || profile.PublishedPolicySourceEventId <= 0 ||
            grant.DeploymentAuthorities is not { Length: 4 } || grant.ValidUntilUtc <= clock.GetUtcNow().UtcDateTime ||
            grant.MaximumConsumedIntents > profile.MaximumConsumedIntents || !bootstrap.BusinessIsActive ||
            !bootstrap.IsComplete || attempt == Guid.Empty || broker.Environment != BrokerEnvironment.Emulator ||
            broker.AccountAlias != grant.AccountAlias || grant.CommittedEventId <= 0 ||
            !broker.SupportsSubmissionOwnershipInspection || !broker.SupportsAcknowledgedSubmissionRecovery)
            throw new InvalidOperationException("ES_DAILY.EXECUTION_PREPARATION_REQUIRED");
        var budget = new SequenceIdPoolOptions(profile.IdentifierBlocksPerPool, profile.IdentifierLowWatermark);
        budget.Validate();
        var prefix = $"ES.Daily/{grant.GrantId:N}/{grant.OwnerGeneration:N}/";
        var openings = identifiers.GetOrCreatePool(prefix + "open", SequenceName.Trade_OrderId, budget);
        var closes = identifiers.GetOrCreatePool(prefix + "close", SequenceName.Trade_OrderId, budget);
        var trades = identifiers.GetOrCreatePool(prefix + "trade", SequenceName.Trade_TradeId, budget);
        if (ReferenceEquals(openings, closes) || openings.Sequence != SequenceName.Trade_OrderId ||
            closes.Sequence != SequenceName.Trade_OrderId || trades.Sequence != SequenceName.Trade_TradeId)
            throw new InvalidOperationException("ES_DAILY.EXECUTION_IDENTIFIER_POOLS_INVALID");
        var session = new EsDailyExecutionSession(profile, grant, context, bootstrap, broker, openings, closes, trades, evaluator, logger, clock);
        try
        {
            // Take the lane lock before reading history or advancing broker ownership.
            await ((ICommandActor<EsDailyTradeExecutionCommandActor>)session.actor).OnStartup(context);
            // Exclusive owner only. Database allocation is never called by the submission worker.
            foreach (var pool in new[] { closes, openings, trades })
            {
                await pool.ReplenishAsync(token).ConfigureAwait(false);
                if (pool.Available <= budget.LowWatermark)
                    throw new InvalidOperationException("ES_DAILY.EXECUTION_IDENTIFIERS_UNAVAILABLE");
            }
            var state = await store.LoadAsync(grant.Lane, token).ConfigureAwait(false);
            var checkpoint = state.Revision == 0 ? null :
                state.CaptureCheckpoint(EsDailyTradeExecutionCommandState.SourceStream(grant.Lane), clock.GetUtcNow().UtcDateTime);
            session.buffer.InitializeCommittedRevision(state.Revision);
            session.writer = session.buffer.RunWriterAsync((events, ct) =>
                store.CommitAsync(grant.Lane, events, publishCommitted, ct), session.lifetime.Token);
            if (!session.actor.RestorePreparedHistory(checkpoint, [], state.Revision, session.permit).Success)
                throw new InvalidOperationException("ES_DAILY.OWNER_RESTORE_FAILED");
            checkpoint = await EsDailyGrantRecoveryCheckpoint.PrepareAsync(grant,state,clock.GetUtcNow().UtcDateTime,
                recovery.ReadRetirementAsync,async (command,ct)=>{session.Control(command);await session.FlushAsync(ct).ConfigureAwait(false);},
                ct=>store.LoadAsync(grant.Lane,ct),token).ConfigureAwait(false);
            var evidence = await recovery.CaptureFromCurrentOwnerAsync(grant, attempt,
                profile.BrokerRecoveryMaximumRecords, checkpoint, token).ConfigureAwait(false);
            session.OwnerEpoch = evidence.BrokerOwnerEpoch;
            session.Control(new AdoptEsDailySubmissionRecoveryCommand
            {
                CommandId = Guid.NewGuid(), EntityId = new(grant.Lane), OwnerGeneration = grant.OwnerGeneration,
                Subject = session.Subject(AdoptEsDailySubmissionRecoveryCommand.Verb), Evidence = evidence
            });
            await session.FlushAsync(token).ConfigureAwait(false);
            var account = await broker.GetAccountSnapshotAsync(token).ConfigureAwait(false);
            var age = TimeSpan.FromMilliseconds(profile.MaximumEvidenceAgeMilliseconds);
            var observed = evidence.Exposure.ObservedAtUtc;
            var now = clock.GetUtcNow().UtcDateTime;
            if (observed > now || now - observed > age || account.AccountAlias != grant.AccountAlias ||
                !account.Complete || account.SourceSequence != evidence.BrokerCommitRevision ||
                account.CashBalance != evidence.Exposure.ConfirmedCash ||
                evidence.Exposure.SignedPosition == 0 && !account.NewRiskAllowed)
                throw new InvalidOperationException("ES_DAILY.EXECUTION_BROKER_CUT_CHANGED");
            session.Control(new ArmEsDailyExecutionCommand
            {
                CommandId = Guid.NewGuid(), EntityId = new(grant.Lane), OwnerGeneration = grant.OwnerGeneration,
                Subject = session.Subject(ArmEsDailyExecutionCommand.Verb), Grant = grant,
                BrokerOwnerEpoch = evidence.BrokerOwnerEpoch, RecoveryCommitRevision = evidence.BrokerCommitRevision
            });
            await session.FlushAsync(token).ConfigureAwait(false);
            session.subscription = await EsDailyExecutionNatsSubscription.StartAsync(connection, session.actor,
                grant.Lane, session.lifetime.Token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            session.PublishEvidence(evidence.Exposure, age);
            if (scheduler is not null)
            {
                session.schedules.Add(scheduler.Schedule("EsDailyExecution.Refill", TimeSpan.Zero, TimeSpan.FromMilliseconds(250), ct => new ValueTask(session.RefillOnceAsync(ct))));
                session.schedules.Add(scheduler.Schedule("EsDailyExecution.Exposure", TimeSpan.Zero,
                    TimeSpan.FromMilliseconds(Math.Max(1, age.TotalMilliseconds / 3)),
                    ct => new ValueTask(session.RefreshOnceAsync(broker, profile.BrokerRecoveryMaximumRecords, age, ct))));
            }
            else
            {
                session.refill = session.RefillAsync(session.stopRefresh.Token);
                session.refresh = session.RefreshAsync(broker, profile.BrokerRecoveryMaximumRecords, age, session.stopRefresh.Token);
            }
            Volatile.Write(ref session.active, 1);
            return session;
        }
        catch
        {
            await session.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    void PublishEvidence(EsDailyExposureEvidence value, TimeSpan age)
    {
        Producer.Publish(grant, value, permit);
        Interlocked.Exchange(ref freshThrough, (value.ObservedAtUtc + age).Ticks);
    }

    async Task RefillAsync(CancellationToken token)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(250));
        while (await timer.WaitForNextTickAsync(token).ConfigureAwait(false))
            await RefillOnceAsync(token).ConfigureAwait(false);
    }

    async Task RefillOnceAsync(CancellationToken token)
    {
        foreach (var worker in workers)
            await worker.RefillIfNeededAsync(token).ConfigureAwait(false);
    }

    async Task RefreshAsync(ITradeBroker broker, int maximumRecords, TimeSpan age, CancellationToken token)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(Math.Max(1, age.TotalMilliseconds / 3)));
        while (await timer.WaitForNextTickAsync(token).ConfigureAwait(false))
            await RefreshOnceAsync(broker, maximumRecords, age, token).ConfigureAwait(false);
    }

    async Task RefreshOnceAsync(ITradeBroker broker, int maximumRecords, TimeSpan age, CancellationToken token)
    {
            if (actor.IsBusy) return;
            try
            {
                var coverage = await broker.ReadSubmissionCoverageAsync(OwnerEpoch, maximumRecords, token).ConfigureAwait(false);
                var exposure = EsDailyBrokerRecoveryNormalizer.CurrentExposure(grant, coverage, OwnerEpoch);
                if (exposure.SignedPosition == 0 && !coverage.Account.NewRiskAllowed)
                    throw new InvalidOperationException("ES_DAILY.BROKER_RISK_DISABLED");
                var adopted = actor.ApplyPreparedControl(new AdoptEsDailyExposureEvidenceCommand
                {
                    CommandId = Guid.NewGuid(), EntityId = new(grant.Lane), OwnerGeneration = grant.OwnerGeneration,
                    Subject = Subject(AdoptEsDailyExposureEvidenceCommand.Verb), Evidence = exposure
                }, permit);
                if (!adopted.Success && actor.IsBusy) return;
                if (!adopted.Success) throw new InvalidOperationException(adopted.ErrorMessage);
                await FlushAsync(token).ConfigureAwait(false);
                PublishEvidence(exposure, age);
                Volatile.Write(ref refreshFailure, null);
            }
            catch (Exception error) when (!token.IsCancellationRequested && error is not OutOfMemoryException)
            {
                Volatile.Write(ref refreshFailure, error);
                Producer.Invalidate(permit);
                Interlocked.Exchange(ref freshThrough, 0);
            }
    }

    ActorSubject Subject(string verb) => new(ActorType.Command, ArmEsDailyExecutionCommand.Actor, verb, grant.Lane);

    void Control(IEsDailyExecutionCommand command)
    {
        var result = actor.ApplyPreparedControl(command, permit);
        if (!result.Success) throw new InvalidOperationException(result.ErrorMessage);
    }

    public Task DrainCommittedAsync(CancellationToken token) => FlushAsync(token);

    async Task FlushAsync(CancellationToken token)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(timeout);
        // Preserve the moving fence: another admitted command may advance the
        // actor while this commit is pending. Recheck before returning.
        while(buffer.DurableRevision<actor.StateRevision)
            await buffer.WaitForDurableAsync(actor.StateRevision,deadline.Token).ConfigureAwait(false);
    }

    public ValueTask DisposeAsync()
    {
        lock (sync)
        {
            if (shutdown is null || shutdown.IsFaulted || shutdown.IsCanceled) shutdown = StopAsync();
            return new(shutdown);
        }
    }

    async Task StopAsync()
    {
        Volatile.Write(ref active, 0);
        foreach (var schedule in schedules) schedule.Dispose();
        schedules.Clear();
        stopRefresh.Cancel();
        Producer.Invalidate(permit);
        if (subscription is not null) await subscription.DisposeAsync().ConfigureAwait(false);
        subscription = null;
        foreach (var task in new[] { refresh, refill })
        {
            if (task is null) continue;
            try { await task.WaitAsync(timeout).ConfigureAwait(false); }
            catch (OperationCanceledException) when (stopRefresh.IsCancellationRequested) { }
        }
        Producer.Invalidate(permit);
        if (writer is not null)
        {
            using var deadline = new CancellationTokenSource(timeout);
            while (actor.IsBusy) await Task.Delay(2, deadline.Token).ConfigureAwait(false);
            if (actor.IsPrepared)
                Control(new DisarmEsDailyExecutionCommand
                {
                    CommandId = Guid.NewGuid(), EntityId = new(grant.Lane), OwnerGeneration = grant.OwnerGeneration,
                    Subject = Subject(DisarmEsDailyExecutionCommand.Verb), Reason = "HostShutdown"
                });
            await FlushAsync(deadline.Token).ConfigureAwait(false);
            lifetime.Cancel();
            try { await writer.ConfigureAwait(false); }
            catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        }
        await actor.DisposeAsync().ConfigureAwait(false);
        stopRefresh.Dispose();
        lifetime.Dispose();
    }
}
