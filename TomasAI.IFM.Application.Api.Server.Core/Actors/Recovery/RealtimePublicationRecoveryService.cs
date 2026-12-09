using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using TomasAI.IFM.Application.MarketData.Databento.Resiliency;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.TickAggregation;
using TomasAI.IFM.Domain.MarketData.Shared;
using TomasAI.IFM.Shared.MarketData.Contracts.TickAggregation;
using TomasAI.IFM.Shared.EventModelActor.Contracts;

namespace TomasAI.IFM.Application.Api.Server.Core.Actors.Recovery;

/// <summary>
/// Enforces the fast safety boundary between the unpausable Databento workers and the
/// downstream NATS publisher. The broader live-pipeline audit remains minute based.
/// </summary>
public sealed class RealtimePublicationRecoveryService(
    ITickAggregationEventPublisher publisher,
    IFuturesMarketSessionAuthority sessions,
    DatabentoMarketDataWatchdogService watchdog,
    TimeProvider time,
    ILogger<RealtimePublicationRecoveryService> logger,
    IDatabentoRecoveryRequester? recoveryRequester = null, IReplayBusinessScheduler? replayScheduler = null) : BackgroundService
{
    static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(250);
    static readonly TimeSpan FailedResetRetryDelay = TimeSpan.FromSeconds(5);
    DateTime? lastAttemptUtc;
    DateTime? attemptedFailureUtc;
    DateTime? episodeFailureUtc;
    bool episodeSubmittedForFailure;
    bool terminalEpisode;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (time is TomasAI.IFM.Shared.Time.IMessageFrameClockIdentity)
        {
            if (replayScheduler is null || !ReferenceEquals(time, replayScheduler.BusinessClock))
                throw new InvalidOperationException("BACKTEST.PUBLICATION_RECOVERY.SCHEDULER_NOT_BOUND");
            using var registration = replayScheduler.Schedule(nameof(RealtimePublicationRecoveryService), TimeSpan.Zero, PollInterval,
                async token =>
                {
                    using var linked = CancellationTokenSource.CreateLinkedTokenSource(token, stoppingToken);
                    await ObserveAsync(linked.Token).ConfigureAwait(false);
                });
            try { await Task.Delay(Timeout.InfiniteTimeSpan, TimeProvider.System, stoppingToken).ConfigureAwait(false); }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
            return;
        }
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await ObserveAsync(stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception exception)
            {
                logger.LogCritical(exception,                    "{Component}.{Method} "+"Realtime publication recovery observation failed; the service will continue polling.",nameof(RealtimePublicationRecoveryService),nameof(ExecuteAsync));
            }
            await Task.Delay(PollInterval, time, stoppingToken).ConfigureAwait(false);
        }
    }

    async Task ObserveAsync(CancellationToken stoppingToken)
    {
        if (time is TomasAI.IFM.Shared.Time.IMessageFrameClockIdentity { ReplayFrameId: null })
            throw new InvalidOperationException("BACKTEST.PUBLICATION_RECOVERY.FRAME_REQUIRED");
        if (terminalEpisode) return;
        if (publisher is not ITickAggregationPublisherDiagnostics diagnostics)
            return;
        var session = sessions.Current;
        if (session.ActiveValueDate is not { } valueDate)
        {
            attemptedFailureUtc = null;
            lastAttemptUtc = null;
            episodeFailureUtc = null;
            episodeSubmittedForFailure = false;
            return;
        }
        var snapshot = diagnostics.GetSnapshot();
        if (!snapshot.PolicyEnabled || !snapshot.ResetRequired)
        {
            episodeFailureUtc = null;
            episodeSubmittedForFailure = false;
            return;
        }
        if (episodeSubmittedForFailure && episodeFailureUtc == snapshot.FirstFailureUtc)
            return;
        var now = time.GetUtcNow().UtcDateTime;
        if (attemptedFailureUtc == snapshot.FirstFailureUtc
            && lastAttemptUtc is { } attempted
            && now - attempted < FailedResetRetryDelay)
            return;

        var correlationId = Guid.CreateVersion7(time.GetUtcNow());
        attemptedFailureUtc = snapshot.FirstFailureUtc;
        lastAttemptUtc = now;
        logger.LogCritical(
            "{Component}.{Method} "+"Realtime NATS publication made no progress for {NoProgressMs} ms. Resetting the complete Databento dataset. CorrelationId={CorrelationId}; Failure={Failure}; FirstFailureUtc={FirstFailureUtc}; EventType={EventType}; Subject={Subject}; Attempt={Attempt}; Depth={Depth}; InFlight={InFlight}; ExceptionType={ExceptionType}; Exception={ExceptionMessage}",nameof(RealtimePublicationRecoveryService),nameof(ObserveAsync),            snapshot.NoProgressAge.TotalMilliseconds,correlationId,snapshot.Failure,            snapshot.FirstFailureUtc,snapshot.InFlightEventType,snapshot.InFlightSubject,            snapshot.CurrentAttempt,snapshot.Depth,snapshot.InFlight,            snapshot.LastExceptionType,snapshot.LastExceptionMessage);
        try
        {
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
            deadline.CancelAfter(TimeSpan.FromMinutes(1));
            episodeFailureUtc = snapshot.FirstFailureUtc;
            episodeSubmittedForFailure = true;
            logger.LogWarning("{Component}.{Method} "+"Requesting hard reset recovery after publication stall. CorrelationId={CorrelationId}; ValueDate={ValueDate}",nameof(RealtimePublicationRecoveryService),nameof(ObserveAsync),correlationId,valueDate);
            var episode = await (recoveryRequester ?? throw new InvalidOperationException("Hard reset recovery pipeline is not configured."))
                .HardResetRecoveryAsync(new DatabentoHardRecoveryRequest(correlationId, valueDate,
                    watchdog.Current.NativeGeneration, nameof(RealtimePublicationRecoveryService),
                    $"Downstream publication stalled: {snapshot.Failure}"), deadline.Token)
                .ConfigureAwait(false);
            terminalEpisode = episode.Outcome is DatabentoRecoveryRequestOutcome.Unrecoverable
                or DatabentoRecoveryRequestOutcome.ApplicationStopping;
            if (episode.Outcome == DatabentoRecoveryRequestOutcome.AlreadyInProgress)
                return;
            if (episode.Outcome == DatabentoRecoveryRequestOutcome.FullyHealthy)
                logger.LogWarning("{Component}.{Method} "+"Databento recovery episode fully qualified after publication stall. CorrelationId={CorrelationId}; ValueDate={ValueDate}",nameof(RealtimePublicationRecoveryService),nameof(ObserveAsync),                    episode.CorrelationId,valueDate);
            else
                logger.LogCritical("{Component}.{Method} "+"Databento recovery episode did not restore the complete pipeline. CorrelationId={CorrelationId}; ValueDate={ValueDate}; Outcome={Outcome}; Detail={Detail}",nameof(RealtimePublicationRecoveryService),nameof(ObserveAsync),                    episode.CorrelationId,valueDate,episode.Outcome,episode.Detail);
        }
        catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
        {
            logger.LogCritical(exception,                "{Component}.{Method} "+"Complete Databento dataset reset failed after the downstream publication stall. CorrelationId={CorrelationId}; ValueDate={ValueDate}",nameof(RealtimePublicationRecoveryService),nameof(ObserveAsync),                correlationId,valueDate);
            if (replayScheduler is not null) throw;
        }
    }
}
