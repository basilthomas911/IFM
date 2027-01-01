using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.TradeBroker.Contracts;

namespace TomasAI.IFM.Application.Backtesting.Worker.Trading;

/// <summary>Resident actor-facing broker. Run-owned normal adapters retain their original callbacks and economics.</summary>
public sealed class BacktestingResidentTradeBroker(ResidentReplayRunRouter router) : ITradeBroker
{
    readonly BacktestingResidentBrokerCalls calls = new(router);
    static ITradeBroker Broker(BacktestingResidentEmulatorState state) => state.Broker
        ?? throw new InvalidOperationException("BACKTEST.RESIDENT.APPLICATION_BROKER_STATE_REQUIRED");
    public IBrokerObservationReplayContext? ReplayObservationContext => Broker(calls.Require()).ReplayObservationContext;
    public BrokerQuoteIngressOwner QuoteIngressOwner => Broker(calls.Require()).QuoteIngressOwner;
    public BrokerEnvironment Environment => Broker(calls.Require()).Environment;
    public string AccountAlias => Broker(calls.Require()).AccountAlias;
    public long Generation => Broker(calls.Require()).Generation;
    public BrokerCapabilities Capabilities => Broker(calls.Require()).Capabilities;
    public bool SupportsAcknowledgedSubmissionRecovery => Broker(calls.Require()).SupportsAcknowledgedSubmissionRecovery;
    public bool SupportsSubmissionOwnershipInspection => Broker(calls.Require()).SupportsSubmissionOwnershipInspection;
    public bool HasRecoverableOrderObservations => Broker(calls.Require()).HasRecoverableOrderObservations;
    public ValueTask<BrokerSubmissionRecovery> ReadSubmissionCoverageAsync(long epoch, int maximumRecords, CancellationToken token = default)
        => calls.Invoke(s => Broker(s).ReadSubmissionCoverageAsync(epoch, maximumRecords, token));
    public ValueTask<BrokerSubmissionOwnership> ReadSubmissionOwnershipAsync(CancellationToken token = default)
        => calls.Invoke(s => Broker(s).ReadSubmissionOwnershipAsync(token));
    public ValueTask<BrokerAcknowledgedSubmissionReceipt> SubmitAcknowledgedAsync(BrokerOrderRequest request, BrokerSubmissionIdentity identity, CancellationToken token = default)
        => calls.Invoke(s => Broker(s).SubmitAcknowledgedAsync(request, identity, token));
    public ValueTask<BrokerSubmissionRecovery> CaptureSubmissionRecoveryAsync(BrokerSubmissionRecoveryRequest request, CancellationToken token = default)
        => calls.Invoke(s => Broker(s).CaptureSubmissionRecoveryAsync(request, token));
    public ValueTask ReleaseSubmissionOwnershipAsync(long epoch, CancellationToken token = default)
        => calls.Invoke(s => Broker(s).ReleaseSubmissionOwnershipAsync(epoch, token));
    public ValueTask<BrokerDispatchReceipt> PlaceAsync(BrokerOrderRequest request, CancellationToken token = default)
        => calls.Invoke(s => Broker(s).PlaceAsync(request, token));
    public ValueTask<BrokerDispatchReceipt> ModifyLimitAsync(BrokerLimitUpdate request, CancellationToken token = default)
        => calls.Invoke(s => Broker(s).ModifyLimitAsync(request, token));
    public ValueTask<BrokerDispatchReceipt> CancelAsync(BrokerCancelRequest request, CancellationToken token = default)
        => calls.Invoke(s => Broker(s).CancelAsync(request, token));
    public ValueTask<BrokerObservation[]> ReconcileOrderAsync(string id, CancellationToken token = default)
        => calls.Invoke(s => Broker(s).ReconcileOrderAsync(id, token));
    public ValueTask<BrokerAccountSnapshot> GetAccountSnapshotAsync(CancellationToken token = default)
        => calls.Invoke(s => Broker(s).GetAccountSnapshotAsync(token));
    public ValueTask<BrokerAccountSnapshot> ResynchronizeAccountAsync(CancellationToken token = default)
        => calls.Invoke(s => Broker(s).ResynchronizeAccountAsync(token));
    public ValueTask<int> PublishMarketQuoteAsync(BrokerMarketQuote quote, CancellationToken token = default)
        => calls.Invoke(quote, token, static (s, value, ct) => Broker(s).PublishMarketQuoteAsync(value, ct));
    public IAsyncEnumerable<BrokerObservation> ObserveOrdersAsync(CancellationToken token = default)
        => calls.Observe((s, ct) => Broker(s).ObserveOrdersAsync(ct), token);
    public ValueTask AcknowledgeOrderObservationAsync(Guid id, CancellationToken token = default)
        => calls.Invoke(s => Broker(s).AcknowledgeOrderObservationAsync(id, token));
    public IAsyncEnumerable<BrokerObservation> ObserveAccountAsync(CancellationToken token = default)
        => calls.Observe((s, ct) => Broker(s).ObserveAccountAsync(ct), token);
}
