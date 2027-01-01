using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Framework.TradeBroker.Contracts;

namespace TomasAI.IFM.Application.Backtesting.Worker.Trading;

/// <summary>One application-lifetime order port; all mutable state belongs to the explicitly scoped Run.</summary>
public sealed class BacktestingResidentFrameworkOrderExecutionBroker(ResidentReplayRunRouter router) : IFrameworkOrderExecutionBroker
{
    readonly BacktestingResidentBrokerCalls calls = new(router);
    public string AccountAlias => calls.Require().Orders.AccountAlias;
    public long Generation => calls.Require().Orders.Generation;
    public bool SupportsAcknowledgedSubmissionRecovery => true;
    public bool SupportsSubmissionOwnershipInspection => true;
    public bool HasRecoverableOrderObservations => true;
    public ValueTask<FrameworkSubmissionRecovery> ReadSubmissionCoverageAsync(long epoch, int maximumRecords, CancellationToken token = default)
        => calls.Invoke(s => s.Orders.ReadSubmissionCoverageAsync(epoch, maximumRecords, token));
    public ValueTask<FrameworkSubmissionOwnership> ReadSubmissionOwnershipAsync(CancellationToken token = default)
        => calls.Invoke(s => s.Orders.ReadSubmissionOwnershipAsync(token));
    public ValueTask<FrameworkAcknowledgedSubmissionReceipt> SubmitAcknowledgedAsync(FrameworkOrderRequest request, FrameworkSubmissionIdentity identity, CancellationToken token = default)
        => calls.Invoke(s => s.Orders.SubmitAcknowledgedAsync(request, identity, token));
    public ValueTask<FrameworkSubmissionRecovery> CaptureSubmissionRecoveryAsync(FrameworkSubmissionRecoveryRequest request, CancellationToken token = default)
        => calls.Invoke(s => s.Orders.CaptureSubmissionRecoveryAsync(request, token));
    public ValueTask ReleaseSubmissionOwnershipAsync(long epoch, CancellationToken token = default)
        => calls.Invoke(s => s.Orders.ReleaseSubmissionOwnershipAsync(epoch, token));
    public ValueTask<FrameworkDispatchReceipt> PlaceAsync(FrameworkOrderRequest request, CancellationToken token = default)
        => calls.Invoke(s => s.Orders.PlaceAsync(request, token));
    public ValueTask<FrameworkDispatchReceipt> ModifyLimitAsync(FrameworkLimitUpdate request, CancellationToken token = default)
        => calls.Invoke(s => s.Orders.ModifyLimitAsync(request, token));
    public ValueTask<FrameworkDispatchReceipt> CancelAsync(FrameworkCancelRequest request, CancellationToken token = default)
        => calls.Invoke(s => s.Orders.CancelAsync(request, token));
    public ValueTask<FrameworkBrokerObservation[]> ReconcileAsync(string brokerOrderId, CancellationToken token = default)
        => calls.Invoke(s => s.Orders.ReconcileAsync(brokerOrderId, token));
    public ValueTask<int> PublishMarketQuoteAsync(FrameworkMarketQuote quote, CancellationToken token = default)
        => calls.Invoke(quote, token, static (s, value, ct) => s.Orders.PublishMarketQuoteAsync(value, ct));
    public IAsyncEnumerable<FrameworkBrokerObservation> ObserveAsync(CancellationToken token = default)
        => calls.Observe((s, ct) => s.Orders.ObserveAsync(ct), token);
    public ValueTask AcknowledgeOrderObservationAsync(Guid id, CancellationToken token = default)
        => calls.Invoke(s => s.Orders.AcknowledgeOrderObservationAsync(id, token));
}

/// <summary>One application-lifetime account port, sharing the Run's actual normal emulator ledger.</summary>
public sealed class BacktestingResidentFrameworkBrokerAccount(ResidentReplayRunRouter router) : IFrameworkBrokerAccount
{
    readonly BacktestingResidentBrokerCalls calls = new(router);
    public string AccountAlias => calls.Require().Account.AccountAlias;
    public long Generation => calls.Require().Account.Generation;
    public ValueTask<FrameworkAccountSnapshot> GetSnapshotAsync(CancellationToken token = default)
        => calls.Invoke(s => s.Account.GetSnapshotAsync(token));
    public ValueTask<FrameworkAccountSnapshot> ResynchronizeAsync(CancellationToken token = default)
        => calls.Invoke(s => s.Account.ResynchronizeAsync(token));
    public IAsyncEnumerable<FrameworkBrokerObservation> ObserveAsync(CancellationToken token = default)
        => calls.Observe((s, ct) => s.Account.ObserveAsync(ct), token);
}
