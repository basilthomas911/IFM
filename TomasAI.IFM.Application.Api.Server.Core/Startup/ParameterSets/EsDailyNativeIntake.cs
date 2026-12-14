using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Application.MarketData.Contracts.Historical;
using TomasAI.IFM.Application.TradeBroker.Contracts;
using EmulatorEnvironment = TomasAI.IFM.Application.TradeBroker.Contracts.BrokerEnvironment;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Commands;
using TomasAI.IFM.Domain.Trade.Shared;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Realtime.Actor;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;

namespace TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;

/// <summary>Retains raw inputs during infrastructure initialization; business consumption is a deferred Application service.</summary>
public sealed class EsDailyNativeIntake(EsDailyNativeInputQueue queue, EsDailySessionCoordinator coordinator,
    EsDailyNativeSessionIngress ingress, EsDailySourceReadStore sessions, IDbContextFactory databases, ITradeBroker broker,
    IntrinsicTimeStrategyWorkflowOptions options, IActorSupervisor supervisor, TimeProvider clock, ILogger<EsDailyNativeIntake> logger,
    IMarketSessionCalendar calendar,
    TomasAI.IFM.Domain.MarketData.Analytics.Shared.IEsDailyCalibrationSourceClassifier? calibration = null)
    : BackgroundService, IEsDailyOrderedSourceConsumer, IAsyncDisposable
{
    static readonly System.Diagnostics.ActivitySource Trace = new("TomasAI.IFM.EsDaily.Intake");
    string? failure;
    public string? Failure => Volatile.Read(ref failure);
    string? recoveryFailure;
    public string? RecoveryFailure => Volatile.Read(ref recoveryFailure) ?? Volatile.Read(ref migrationFailure);
    string? currentSessionDate, historicalSessionDate;
    public string? CurrentSessionDate => Volatile.Read(ref currentSessionDate);
    public string? HistoricalSessionDate => Volatile.Read(ref historicalSessionDate);
    readonly EsDailyNativeRecovery recovery = new(queue, clock, calendar);
    string? migrationFailure;

    public ValueTask ConsumeAsync(IReadOnlyList<GenerateFuturesItiSignalCommand> sources, CancellationToken token)
        => broker.Environment == EmulatorEnvironment.Emulator ? recovery.AppendAsync(sources, token) : ValueTask.CompletedTask;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Yield();
        // This hosted service must be wrapped by ApplicationBusinessServices.
        // Capturing the original WAL above is infrastructure; dispatching below is business.
        if (!ActorSystemBootstrap.For(supervisor).BusinessIsActive)
            throw new InvalidOperationException("ES_DAILY.APPLICATION_NOT_ACTIVE");
        if (broker.Environment != EmulatorEnvironment.Emulator) return;
        if (recovery.Historical is { } historical)
            await Task.WhenAll(RunAsync(queue, false, stoppingToken), RunAsync(historical, true, stoppingToken), MigrateAsync(stoppingToken)).ConfigureAwait(false);
        else await RunAsync(queue, false, stoppingToken).ConfigureAwait(false);
    }

    async Task RunAsync(EsDailyNativeInputQueue input, bool historical, CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var lease = historical ? await input.PeekAsync(stoppingToken).ConfigureAwait(false)
                    : await recovery.PeekCurrentAsync(stoppingToken).ConfigureAwait(false);
                if (lease is null)
                {
                    if (historical) await input.WaitForAvailableAsync(stoppingToken).ConfigureAwait(false);
                    else await recovery.WaitForCurrentAsync(stoppingToken).ConfigureAwait(false);
                    continue;
                }
                if (historical) Volatile.Write(ref historicalSessionDate, lease.Sources[0].ValueDate.ToString("yyyy-MM-dd"));
                else Volatile.Write(ref currentSessionDate, lease.Sources[0].ValueDate.ToString("yyyy-MM-dd"));
                string? entryFailure;
                using (lease.ReplayEffect?.EnterDispatchContext())
                    entryFailure = await DeliverAsync(lease, stoppingToken, historical).ConfigureAwait(false);
                if (historical) await input.AcknowledgeAsync(lease, stoppingToken).ConfigureAwait(false);
                else await recovery.AcknowledgeCurrentAsync(lease, stoppingToken).ConfigureAwait(false);
                SetFailure(historical, entryFailure);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception error)
            {
                if ((historical ? RecoveryFailure : Failure) != error.Message)
                    logger.LogError(error, "ES/Daily {Lane} dispatch failed", historical ? "historical" : "current");
                SetFailure(historical, error.Message);
                await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken).ConfigureAwait(false);
            }
        }
    }

    async Task MigrateAsync(CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            try
            {
                await recovery.MigratePendingAsync(token).ConfigureAwait(false);
                Interlocked.Exchange(ref migrationFailure, null);
                await Task.Delay(TimeSpan.FromSeconds(1), token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { break; }
            catch (Exception error)
            {
                if (Interlocked.Exchange(ref migrationFailure, error.Message) != error.Message)
                    logger.LogError(error, "ES/Daily legacy migration failed; current-session capture remains independent");
                await Task.Delay(TimeSpan.FromSeconds(5), token).ConfigureAwait(false);
            }
        }
    }

    void SetFailure(bool historical, string? value)
    {
        var previous = historical ? Interlocked.Exchange(ref recoveryFailure, value) : Interlocked.Exchange(ref failure, value);
        if (previous == value) return;
        if (value is not null)
            logger.LogError("ES/Daily {Lane} processing requires recovery; original inputs remain preserved: {Reason}",
                historical ? "historical (new entries disabled)" : "current-session", value);
        else if (previous is not null)
            logger.LogInformation("ES/Daily {Lane} processing recovered from {Reason}", historical ? "historical" : "current-session", previous);
    }

    async Task<string?> DeliverAsync(EsDailyNativeInputQueue.Lease lease, CancellationToken token, bool historical)
    {
        using var deliveryTrace = Trace.StartActivity("esdaily.native.deliver");
        deliveryTrace?.SetTag("ifm.source.ordinal.first", lease.Sources[0].SourceCursor?.Ordinal);
        deliveryTrace?.SetTag("ifm.source.ordinal.last", lease.Sources[^1].SourceCursor?.Ordinal);
        var first = lease.Sources[0];
        if (lease.Sources.Any(source => source.ContractId != first.ContractId || source.ValueDate != first.ValueDate))
            throw new InvalidDataException("ES_DAILY.MIXED_NATIVE_SESSION_BATCH");
        var mandate = options.ResolveAssignment(first.EntityId, clock.GetUtcNow().UtcDateTime);
        var fund = mandate?.FundId ?? options.FundId; var portfolio = mandate?.PortfolioId ?? options.PortfolioId;
        var routes = new Dictionary<EsDailySessionEntityId, (EsDailySessionDefinition Session, bool Entries)>();
        var fundedSessions = new HashSet<EsDailySessionEntityId>();
        StrategyPositionId? after = null;
        do
        {
            using var positionTrace = Trace.StartActivity("esdaily.native.position_routes");
            var positions = await databases.TradeDb.GetOpenPositionsForEndOfDayAsync(after, 64, token).ConfigureAwait(false);
            foreach (var position in positions.Where(position => position.IsOpen
                && position.DailyFuturesEntry?.EsDaily?.SessionId is { } id && id.Contract == first.ContractId && id.Date == first.ValueDate))
            {
                var evidence = position.DailyFuturesEntry!.EsDaily!;
                var owner = await sessions.SessionAsync(evidence.SessionId, token).ConfigureAwait(false)
                    ?? throw new InvalidOperationException("ES_DAILY.OPEN_POSITION_SOURCE_OWNER_MISSING");
                if (owner.Activation.AccountAlias == broker.AccountAlias)
                {
                    routes[owner.Id] = (owner, false);
                    fundedSessions.Add(owner.Id);
                }
            }
            if (positions.Length < 64) break;
            after = positions[^1].Id;
        } while (true);
        EsDailySessionDefinition? active;
        string? entryFailure = null;
        try
        {
            using var resolutionTrace = Trace.StartActivity("esdaily.native.resolve_owner");
            active = await coordinator.ResolveAsync(broker.AccountAlias, fund, portfolio, first.ContractId, first.ValueDate, token, recovery.AllowsEntries(first.ValueDate,historical)).ConfigureAwait(false);
        }
        catch (InvalidOperationException error) when (routes.Count > 0)
        {
            // A publication/assignment outage must not suspend protection of an
            // already funded position under its frozen source and policy owner.
            active = null; entryFailure = error.Message;
        }
        if (active is not null) routes[active.Id] = (active, recovery.AllowsEntries(first.ValueDate, historical)
            && options.Enabled && options.OpeningExecutionsEnabled && !options.LocalDecisionRuntimeEnabled);
        // No assignment and no existing ES/Daily exposure means this strategy has
        // no business owner for the input. It must not auto-provision one.
        if (routes.Count == 0) return null;
        foreach (var (owner, entries) in routes.Values)
        {
            if (owner.Completed) continue;
            var sources = lease.Sources;
            var calibrationCount = CountCalibrationPrefix(sources, calibration);
            if (calibrationCount > 0)
            {
                var account = await broker.GetAccountSnapshotAsync(token).ConfigureAwait(false);
                sources = TrimCalibrationPrefix(sources, calibration, account, first.ContractId,
                    fundedSessions.Contains(owner.Id), owner.LastOrdinal);
            }
            if (owner.LastOrdinal == 0 && routes.Count == 1)
            {
                var skip = 0;
                while (skip < sources.Length && sources[skip].Timestamp < owner.Activation.RthOpenUtc
                    && ((sources[skip].EsDailyInputs?.Atr ?? sources[skip].DailyAtr) is null
                        || (sources[skip].EsDailyInputs?.Observation ?? sources[skip].MorningObservation) is not { EmaObservationId: var observation }
                        || observation == Guid.Empty)) skip++;
                if (skip > 0)
                {
                    var account = await broker.GetAccountSnapshotAsync(token).ConfigureAwait(false);
                    if (RequiresPreopenPositionRecovery(account, first.ContractId, fundedSessions.Contains(owner.Id)))
                        throw new InvalidOperationException("ES_DAILY.PREOPEN_INPUTS_REQUIRE_POSITION_RECOVERY");
                    sources = sources[skip..];
                }
            }
            if (sources.Length > 0)
            {
                using var forwardTrace = Trace.StartActivity("esdaily.native.forward");
                var forwarded = await ingress.ForwardAsync(owner.Id, owner.Activation.SourceEpoch, sources, token, entries, owner,
                    fundedSessions.Contains(owner.Id)).ConfigureAwait(false);
                var observed = forwarded.AllowInputRecovery ? await sessions.SessionAsync(owner.Id, token).ConfigureAwait(false)
                    ?? throw new InvalidOperationException("ES_DAILY.RECOVERY_SESSION_RECEIPT_MISSING") : owner;
                if (observed.SourceInputsIncomplete || forwarded.NativeCursor!.IndicatorsUnavailable
                    || !forwarded.AllowInputRecovery && forwarded.Frames.Any(frame => DateTime.UnixEpoch.AddTicks(frame.EventNs / 100) >= owner.Activation.RthOpenUtc
                        && !EsDailyIndicatorCohort.IsCurrent(frame, allowPublicationDelay: true)))
                    entryFailure ??= "ES_DAILY.SESSION_ORIGINAL_INPUTS_INCOMPLETE";
            }
        }
        return entryFailure;
    }

    internal static GenerateFuturesItiSignalCommand[] TrimCalibrationPrefix(GenerateFuturesItiSignalCommand[] sources,
        TomasAI.IFM.Domain.MarketData.Analytics.Shared.IEsDailyCalibrationSourceClassifier? classifier,
        BrokerAccountSnapshot account, string contract, bool sessionHasExposure, long lastOrdinal)
    {
        var count = CountCalibrationPrefix(sources, classifier);
        if (count == 0) return sources;
        if (lastOrdinal != 0 || RequiresPreopenPositionRecovery(account, contract, sessionHasExposure))
            throw new InvalidOperationException("ES_DAILY.CALIBRATION_REQUIRES_POSITION_RECOVERY");
        return sources[count..];
    }

    internal static int CountCalibrationPrefix(GenerateFuturesItiSignalCommand[] sources,
        TomasAI.IFM.Domain.MarketData.Analytics.Shared.IEsDailyCalibrationSourceClassifier? classifier)
    {
        if (classifier is null) return 0;
        var count = 0;
        while (count < sources.Length && classifier.IsCalibration(sources[count])) count++;
        if (sources.Skip(count).Any(classifier.IsCalibration))
            throw new InvalidDataException("ES_DAILY.CALIBRATION_MUST_PRECEDE_BUSINESS");
        return count;
    }

    /// <summary>Unrelated option or other-contract positions do not own this session's original ES inputs.</summary>
    internal static bool RequiresPreopenPositionRecovery(BrokerAccountSnapshot account, string contractId, bool sessionHasExposure)
        => !account.Complete || sessionHasExposure || account.Positions.Any(position => position.SignedQuantity != 0
            && StringComparer.Ordinal.Equals(position.ContractId, contractId));

    public async ValueTask DisposeAsync()
    {
        Dispose();
        await recovery.DisposeAsync().ConfigureAwait(false);
        await queue.DisposeAsync().ConfigureAwait(false);
    }
}
