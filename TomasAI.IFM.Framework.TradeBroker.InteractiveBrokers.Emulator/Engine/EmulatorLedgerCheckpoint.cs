using System.Text.Json.Serialization;
using TomasAI.IFM.Framework.TradeBroker.Contracts;

namespace TomasAI.IFM.Framework.TradeBroker.InteractiveBrokers.Emulator.Engine;
[System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1819", Justification = "This published actor message uses arrays as its existing serialized payload contract.")]
public sealed record EmulatorLedgerCheckpoint(decimal Cash, long Sequence, long Generation,
    EmulatorOrderCheckpoint[] Orders, EmulatorOperationCheckpoint[] Operations,
    FrameworkAccountPosition[] Positions, EmulatorJournalEntry[] Journal,
    FrameworkBrokerObservation[] Observations,
    [property:JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)] long CommitRevision = 0,
    [property:JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] EmulatorQuote[]? LatestQuotes = null,
    [property:JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] EmulatorQuoteReceipt[]? QuoteReceipts = null,
    [property:JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] EmulatorMatchReceipt[]? MatchReceipts = null,
    [property:JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)] int PublishedOrderObservationCount = 0,
    [property:JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] EmulatorOwnerCheckpointReceipt[]? OwnerCheckpoints = null,
    string? IsolationScope = null, string? AccountAlias = null, EmulatorScenarioQuarantineReceipt[]? Quarantines = null,
    [property:JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] EmulatorHistoricalCashReceipt[]? HistoricalCashReconciliations = null,
    [property:JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] EmulatorPositionRecoveryReceipt[]? PositionRecoveries = null,
    [property:JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] string? FuturesCashPolicy = null,
    [property:JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] decimal? IntradayFuturesMarginPerContractUsd = null,
    [property:JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] int? ReplaySlippageTicks = null,
    [property:JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] long? ReplayBrokerResponseLatencyTicks = null,
    [property:JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] EmulatorPendingBrokerOperation[]? PendingReplayOperations = null,
    [property:JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)] long SubmissionOwnerEpoch = 0,
    [property:JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] FrameworkSubmissionIdentity[]? SubmissionIdentities = null,
    [property:JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] FrameworkSubmissionRecoveryFence[]? SubmissionRecoveryFences = null,
    [property:JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)] long ReleasedSubmissionEpoch = 0,
    [property:JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] EmulatorExpiryReceipt? ExpirySettlement = null)
{
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] public string? CapitalPolicyVersion {get;init;}
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] public string? ResearchCostProfileVersion {get;init;}
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] public DateOnly? ResearchSessionDate {get;init;}
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)] public decimal ModeledExecutionCostPerContractSideUsd {get;init;}
}
