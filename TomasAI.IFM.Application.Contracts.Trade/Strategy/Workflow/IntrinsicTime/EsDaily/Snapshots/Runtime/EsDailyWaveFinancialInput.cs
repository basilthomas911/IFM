namespace TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Runtime;

/// <summary>Position facts and admission are separate: an account may be Open while RecoveryPending.</summary>
public enum EsDailyWavePositionState { UnavailableUnresolved, Flat, OpeningPending, Open, ClosingAdjustmentPending }
public enum EsDailyStrategyAdmissionState { RecoveryPending, Recovering, Normal }

/// <summary>One immutable financial publication observed before a wave is evaluated. It is not a submission
/// receipt or recovery clearance. Later financial outcomes publish a new instance; never mutate this one.</summary>
public sealed record EsDailyWaveFinancialInput
{
 public EsDailyWavePositionState PositionState {get;init;}=EsDailyWavePositionState.UnavailableUnresolved;
 public EsDailyStrategyAdmissionState AdmissionState {get;init;}=EsDailyStrategyAdmissionState.RecoveryPending;
 public long? FinancialRevision {get;init;}
 public long AdmissionRevision {get;init;}
 /// <summary>Monotonic combined cache/position publication, distinct from the actual owner's admission revision.</summary>
 public long FinancialPublicationRevision {get;init;}
 public bool AuthorityRefreshPending {get;init;}
 public string? FinancialAuthorityUnavailableReason {get;init;}
 public long? ObservedNs {get;init;}
 public string? Account {get;init;}
 public int? PortfolioId {get;init;}
 public int? FundId {get;init;}
 public string? Contract {get;init;}
 public string? PositionId {get;init;}
 public decimal? SignedQuantity {get;init;}
 public Guid? HandoffGroupId {get;init;}
 public Guid? OpeningOperationId {get;init;}
 public Guid? ClosingOperationId {get;init;}
 public Guid? AdjustmentOperationId {get;init;}
 public string? LastOutcome {get;init;}
 public string? Reason {get;init;}
 public DateOnly? TradingValueDate {get;init;}
 public string? RuntimeId {get;init;}
 public Guid OwnerGeneration {get;init;}
 public string? Broker {get;init;}
 public EsDailyStrategyCode? OwnedStrategy {get;init;}
 public string? OwnerClockId {get;init;}
 public string? OwnerWaveId {get;init;}
 public string? OwnerPolicyVersion {get;init;}
 public int EsOpenPositionCount {get;init;}
 public int EsPendingOperationCount {get;init;}
}
