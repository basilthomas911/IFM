using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using System.Diagnostics;
using TomasAI.IFM.Application.TradeBroker.Contracts;
using TomasAI.IFM.Application.TradeBroker.Mapping;
using TomasAI.IFM.Framework.TradeBroker.Contracts;

namespace TomasAI.IFM.Application.TradeBroker;

/// <summary>Application facade over an order port and account port from the same synthetic ledger.</summary>
public sealed class InteractiveBrokersEmulatorTradeBroker : ITradeBroker
{
    static readonly ActivitySource Trace = new("TomasAI.IFM.TradeBroker");
    private readonly IFrameworkOrderExecutionBroker _orders;
    private readonly IFrameworkBrokerAccount _account;
    readonly ILogger logger;
    readonly TimeProvider clock;

    public InteractiveBrokersEmulatorTradeBroker(IFrameworkOrderExecutionBroker orders, IFrameworkBrokerAccount account, ILogger? logger = null,
        TimeProvider? timeProvider = null, IBrokerObservationReplayContext? replayObservationContext = null,
        BrokerQuoteIngressOwner quoteIngressOwner = BrokerQuoteIngressOwner.DomainRealtime)
    {
        ArgumentNullException.ThrowIfNull(account);
        ArgumentNullException.ThrowIfNull(orders);
        if (!Enum.IsDefined(quoteIngressOwner) || quoteIngressOwner == BrokerQuoteIngressOwner.NativeReplay &&
            (replayObservationContext is null || timeProvider is not TomasAI.IFM.Shared.Time.IMessageFrameClockIdentity))
            throw new ArgumentException("Native replay quote ingress requires explicit replay observation and frame-clock ownership.", nameof(quoteIngressOwner));
        if (!string.Equals(orders.AccountAlias,account.AccountAlias,StringComparison.Ordinal) || orders.Generation != account.Generation)
            throw new ArgumentException("Emulator order and account ports are not aligned.", nameof(orders));
        _orders = orders;
        _account = account;
        clock = timeProvider ?? TimeProvider.System;
        this.logger = logger ?? NullLogger.Instance;
        ReplayObservationContext = replayObservationContext;
        QuoteIngressOwner = quoteIngressOwner;
    }

    public IBrokerObservationReplayContext? ReplayObservationContext { get; }
    public BrokerQuoteIngressOwner QuoteIngressOwner { get; }

    public BrokerEnvironment Environment => BrokerEnvironment.Emulator;
    public string AccountAlias => _orders.AccountAlias;
    public long Generation => _account.Generation;
    public BrokerCapabilities Capabilities => BrokerCapabilities.Emulator(AccountAlias);
    public bool HasRecoverableOrderObservations => _orders.HasRecoverableOrderObservations;
    public bool SupportsAcknowledgedSubmissionRecovery => _orders.SupportsAcknowledgedSubmissionRecovery;
    public ValueTask ReleaseSubmissionOwnershipAsync(long ownerEpoch, CancellationToken cancellationToken = default)
        => _orders.ReleaseSubmissionOwnershipAsync(ownerEpoch, cancellationToken);
    public async ValueTask<BrokerAcknowledgedSubmissionReceipt> SubmitAcknowledgedAsync(BrokerOrderRequest request,
        BrokerSubmissionIdentity identity, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(identity);
        using var trace = Trace.StartActivity("broker.emulator.submit_acknowledged", ActivityKind.Client);
        trace?.SetTag("ifm.broker.operation_id", request.OperationId.ToString("N"));
        if (request.Environment != Environment || request.AccountAlias != AccountAlias || Capabilities.Validate(request) is not null)
            return new(false, request.OperationId, request.BrokerOrderId, identity.OwnerEpoch, "TB.SUBMISSION.INVALID", clock.GetUtcNow().UtcDateTime);
        var receipt = await _orders.SubmitAcknowledgedAsync(TradeBrokerMapper.ToFramework(request),
            TradeBrokerMapper.ToFramework(identity), cancellationToken).ConfigureAwait(false);
        trace?.SetTag("ifm.broker.accepted_for_processing", receipt.AcceptedForProcessing);
        return new(receipt.AcceptedForProcessing, receipt.OperationId, receipt.BrokerOrderId, receipt.OwnerEpoch,
            receipt.Category, receipt.AcknowledgedAtUtc);
    }
    public bool SupportsSubmissionOwnershipInspection => _orders.SupportsSubmissionOwnershipInspection;
    public async ValueTask<BrokerSubmissionOwnership> ReadSubmissionOwnershipAsync(CancellationToken cancellationToken = default)
    {
        var value = await _orders.ReadSubmissionOwnershipAsync(cancellationToken).ConfigureAwait(false);
        return new(value.AccountAlias, value.OwnerEpoch, value.BrokerGeneration, value.CommitRevision, value.ExclusiveOwnerActive, value.ObservedAtUtc);
    }

    public async ValueTask<BrokerSubmissionRecovery> ReadSubmissionCoverageAsync(long ownerEpoch, int maximumRecords,
        CancellationToken cancellationToken = default)
        => TradeBrokerMapper.ToApplication(await _orders.ReadSubmissionCoverageAsync(ownerEpoch, maximumRecords, cancellationToken).ConfigureAwait(false));

    public async ValueTask<BrokerSubmissionRecovery> CaptureSubmissionRecoveryAsync(BrokerSubmissionRecoveryRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.AccountAlias != AccountAlias) throw new ArgumentException("Recovery account mismatch.", nameof(request));
        var value = await _orders.CaptureSubmissionRecoveryAsync(new(request.AccountAlias, request.ExpectedOwnerEpoch,
            request.LastDurableCommitRevision, request.MaximumRecords) { RecoveryOperationId = request.RecoveryOperationId }, cancellationToken).ConfigureAwait(false);
        return TradeBrokerMapper.ToApplication(value);
    }
    public ValueTask AcknowledgeOrderObservationAsync(Guid observationId, CancellationToken cancellationToken = default)
        => _orders.AcknowledgeOrderObservationAsync(observationId, cancellationToken);

    async ValueTask<BrokerDispatchReceipt> PlaceCoreAsync(BrokerOrderRequest request, CancellationToken cancellationToken = default)
    {
        if (request.Environment != Environment || !string.Equals(request.AccountAlias, AccountAlias, StringComparison.Ordinal))
            return new(BrokerDispatchOutcome.RejectedLocally, request.OperationId, request.BrokerOrderId,
                "TB.ACCOUNT.MISMATCH", "Broker environment or account does not match the loaded adapter/account.", clock.GetUtcNow().UtcDateTime);
        if (Capabilities.Validate(request) is { } capabilityFailure)
            return new(BrokerDispatchOutcome.RejectedLocally, request.OperationId, request.BrokerOrderId,
                "TB.CAPABILITY.UNSUPPORTED", capabilityFailure, clock.GetUtcNow().UtcDateTime);
        return TradeBrokerMapper.ToApplication(await (_orders.PlaceAsync(TradeBrokerMapper.ToFramework(request), cancellationToken)).ConfigureAwait(false));
    }

    public async ValueTask<BrokerDispatchReceipt> PlaceAsync(BrokerOrderRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        using var trace = Trace.StartActivity("broker.emulator.place", ActivityKind.Client);
        trace?.SetTag("ifm.broker.operation_id", request.OperationId.ToString());
        trace?.SetTag("ifm.broker.order_id", request.BrokerOrderId);
        var started = Stopwatch.GetTimestamp();
        try
        {
            var receipt = await PlaceCoreAsync(request, cancellationToken).ConfigureAwait(false);
            trace?.SetTag("ifm.broker.dispatch_outcome", receipt.Outcome.ToString());
            if (logger.IsEnabled(LogLevel.Information))
                BrokerDispatchLogging.Completed(logger, nameof(PlaceAsync), request.OperationId, request.BrokerOrderId,
                request.AccountAlias, request.Legs.Length, request.SignedNetDebitLimit, 0, receipt.Outcome.ToString(),
                Stopwatch.GetElapsedTime(started).TotalMilliseconds);
            return receipt;
        }
        catch (Exception exception)
        {
            trace?.SetStatus(ActivityStatusCode.Error, exception.GetType().Name);
            BrokerDispatchLogging.Failed(logger, nameof(PlaceAsync), request.OperationId, request.BrokerOrderId, exception);
            throw;
        }
    }

    public async ValueTask<BrokerDispatchReceipt> ModifyLimitAsync(BrokerLimitUpdate request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var started = Stopwatch.GetTimestamp();
        try
        {
            var receipt = TradeBrokerMapper.ToApplication(await (_orders.ModifyLimitAsync(TradeBrokerMapper.ToFramework(request), cancellationToken)).ConfigureAwait(false));
            if (logger.IsEnabled(LogLevel.Information))
                BrokerDispatchLogging.Completed(logger, nameof(ModifyLimitAsync), request.OperationId, request.BrokerOrderId,
                request.AccountAlias, 0, request.NewSignedNetDebitLimit, request.ExpectedRevision, receipt.Outcome.ToString(),
                Stopwatch.GetElapsedTime(started).TotalMilliseconds);
            return receipt;
        }
        catch (Exception exception)
        {
            BrokerDispatchLogging.Failed(logger, nameof(ModifyLimitAsync), request.OperationId, request.BrokerOrderId, exception);
            throw;
        }
    }
    public async ValueTask<BrokerDispatchReceipt> CancelAsync(BrokerCancelRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var started = Stopwatch.GetTimestamp();
        try
        {
            var receipt = TradeBrokerMapper.ToApplication(await (_orders.CancelAsync(TradeBrokerMapper.ToFramework(request), cancellationToken)).ConfigureAwait(false));
            if (logger.IsEnabled(LogLevel.Information))
                BrokerDispatchLogging.Completed(logger, nameof(CancelAsync), request.OperationId, request.BrokerOrderId,
                request.AccountAlias, 0, 0m, request.ExpectedRevision, receipt.Outcome.ToString(),
                Stopwatch.GetElapsedTime(started).TotalMilliseconds);
            return receipt;
        }
        catch (Exception exception)
        {
            BrokerDispatchLogging.Failed(logger, nameof(CancelAsync), request.OperationId, request.BrokerOrderId, exception);
            throw;
        }
    }

    public async ValueTask<BrokerObservation[]> ReconcileOrderAsync(string brokerOrderId, CancellationToken cancellationToken = default) =>
        [.. (await (_orders.ReconcileAsync(brokerOrderId, cancellationToken)).ConfigureAwait(false)).Select(TradeBrokerMapper.ToApplication)];
    public async ValueTask<BrokerAccountSnapshot> GetAccountSnapshotAsync(CancellationToken cancellationToken = default) =>
        TradeBrokerMapper.ToApplication(await (_account.GetSnapshotAsync(cancellationToken)).ConfigureAwait(false));
    public async ValueTask<BrokerAccountSnapshot> ResynchronizeAccountAsync(CancellationToken cancellationToken = default) =>
        TradeBrokerMapper.ToApplication(await (_account.ResynchronizeAsync(cancellationToken)).ConfigureAwait(false));
    public ValueTask<int> PublishMarketQuoteAsync(BrokerMarketQuote quote, CancellationToken cancellationToken = default) =>
        QuoteIngressOwner == BrokerQuoteIngressOwner.NativeReplay
            ? ValueTask.FromException<int>(new InvalidOperationException("BACKTEST.BROKER.DOMAIN_QUOTE_INGRESS_FORBIDDEN"))
            : _orders.PublishMarketQuoteAsync(TradeBrokerMapper.ToFramework(quote), cancellationToken);
    public async IAsyncEnumerable<BrokerObservation> ObserveOrdersAsync([System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        await foreach (var fact in _orders.ObserveAsync(cancellationToken).ConfigureAwait(false)) yield return TradeBrokerMapper.ToApplication(fact);
    }
    public async IAsyncEnumerable<BrokerObservation> ObserveAccountAsync([System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        await foreach (var fact in _account.ObserveAsync(cancellationToken).ConfigureAwait(false)) yield return TradeBrokerMapper.ToApplication(fact);
    }
}
