using System.Collections.Immutable;
namespace TomasAI.IFM.Application.Backtesting.Control;

/// <summary>Read-only current-run receipts, independent of frozen wave inputs and operator decisions.</summary>
public sealed record BacktestingResidentFinancialReceipt(Guid DecisionId,int TradeId,string Effect,string ReceiptId,
    string? ParentReceiptId,Guid OperationId,string BrokerOrderId,int? SignedQuantity=null,decimal? Price=null,
    decimal? Commission=null,DateTime? OccurredAtUtc=null)
{
    public Guid? WorkflowDecisionId {get;init;}
    public string? EvaluationId {get;init;}
    public string? SnapshotId {get;init;}
    public string? SnapshotHash {get;init;}
    public string? ExitReason {get;init;}
    public long? ExitObservedNs {get;init;}
    public long? ExitSourceOrdinal {get;init;}
    public string? ExitOrdinalCoordinate {get;init;}
    public decimal? ModeledExecutionCostUsd {get;init;}
    public string? ModeledExecutionCostProfile {get;init;}
}
public sealed record BacktestingResidentFinancialView(Guid RunId,Guid SourceEpoch,long PublicationSequence,
    long BrokerCommitRevision,long? FinancialRevision,DateTime ObservedAtUtc,string AccountAlias,string Currency,
    decimal InitialCash,decimal CashBalance,string PositionState,decimal? SignedQuantity,bool Complete,bool Retired,
    ImmutableArray<BacktestingResidentFinancialReceipt> Receipts)
{
    // Financial cache and broker cuts advance independently; expose their own revisions/as-of facts.
    public long AdmissionRevision {get;init;}
    public long? PositionObservedNs {get;init;}
    public decimal TransactionFeesUsd=>Receipts.Where(r=>r.Effect=="Commission").DistinctBy(r=>r.ReceiptId).Sum(r=>r.Commission??0);
    public decimal ModeledExecutionCostUsd=>Receipts.Where(r=>r.Effect=="Commission").DistinctBy(r=>r.ReceiptId).Sum(r=>r.ModeledExecutionCostUsd??0);
    public decimal? NetRealizedPnlUsd=>SignedQuantity==0?CashBalance-InitialCash:null;
    public decimal? GrossRealizedPnlUsd=>NetRealizedPnlUsd+TransactionFeesUsd+ModeledExecutionCostUsd;
}
