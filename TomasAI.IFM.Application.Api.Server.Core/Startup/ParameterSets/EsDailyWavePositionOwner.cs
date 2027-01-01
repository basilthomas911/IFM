using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Runtime;
namespace TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;

/// <summary>One immutable RAM publication. Only normal observed financial outcomes publish a
/// position transition. This contains no broker/storage call or crash recovery algorithm.</summary>
public sealed class EsDailyWavePositionOwner
{
    EsDailyWaveFinancialInput current = new() { Reason = "FinancialOwnerNotInitialized" };
    public EsDailyWaveFinancialInput Read() => Volatile.Read(ref current);
    public string? OpeningBlockReason {
        get {
            var value = Read();
            if (value.AdmissionState != EsDailyStrategyAdmissionState.Normal) return value.AdmissionState.ToString();
            return value.PositionState switch {
                EsDailyWavePositionState.Flat when value.SignedQuantity == 0 => null,
                EsDailyWavePositionState.OpeningPending => "TradeSubmissionPending",
                EsDailyWavePositionState.Open => "PositionAlreadyOpen",
                EsDailyWavePositionState.ClosingAdjustmentPending => "ClosingOrAdjustmentPending",
                _ => "FinancialStateUnavailable"
            };
        }
    }
    /// <summary>One-time fresh owned setup only, never a RecoveryPending clearance API.</summary>
    public void InitializeFreshNormal(EsDailyWaveFinancialInput observed) {
        ArgumentNullException.ThrowIfNull(observed);
        var prior = Read();
        if (prior.AdmissionRevision != 0 || observed.PositionState != EsDailyWavePositionState.Flat || observed.SignedQuantity != 0 ||
            string.IsNullOrWhiteSpace(observed.Account) || observed.PortfolioId is not > 0 || observed.FundId is not > 0 ||
            string.IsNullOrWhiteSpace(observed.Contract) || observed.ObservedNs is not > 0)
            throw new InvalidOperationException("ES_DAILY.WAVE_POSITION.FRESH_NORMAL_SETUP_REQUIRED");
        var next = observed with { AdmissionRevision = 1, AdmissionState = EsDailyStrategyAdmissionState.Normal };
        if (!ReferenceEquals(Interlocked.CompareExchange(ref current, next, prior), prior))
            throw new InvalidOperationException("ES_DAILY.WAVE_POSITION.ALREADY_INITIALIZED");
    }
    // Admission changes have their own revision; they do not renew the last financial as-of timestamp.
    public void MarkRecoveryPending(string reason, long observedNs) {
        if (string.IsNullOrWhiteSpace(reason) || observedNs <= 0) throw new ArgumentException("Explicit gate reason/time required.");
        while (true) {
            var prior = Read();
            var next = prior with { AdmissionRevision = checked(prior.AdmissionRevision + 1),
                AdmissionState = EsDailyStrategyAdmissionState.RecoveryPending, Reason = reason };
            if (ReferenceEquals(Interlocked.CompareExchange(ref current, next, prior), prior)) return;
        }
    }
    /// <summary>Reserves admission before async dispatch; no operation identity is invented before preparation.</summary>
    public bool TryReserveOpening(Guid groupId, long observedNs) {
        if (groupId == Guid.Empty || observedNs <= 0) throw new ArgumentException("Actual group/time required.");
        while (true) {
            var prior = Read();
            if (prior.AdmissionState != EsDailyStrategyAdmissionState.Normal ||
                prior.PositionState != EsDailyWavePositionState.Flat || prior.SignedQuantity != 0) return false;
            var next = prior with { AdmissionRevision = checked(prior.AdmissionRevision + 1),
                PositionState = EsDailyWavePositionState.OpeningPending, HandoffGroupId = groupId,
                PositionId = null, OpeningOperationId = null, ClosingOperationId = null, AdjustmentOperationId = null,
                LastOutcome = "Pending", Reason = "HandoffAccepted" };
            if (ReferenceEquals(Interlocked.CompareExchange(ref current, next, prior), prior)) return true;
        }
    }
    /// <summary>Caller has proved this accepted group made no broker operation and the normal owner is flat.</summary>
    public bool TryReleaseUnusedHandoff(Guid groupId, long observedNs) {
        var prior = Read();
        if (groupId == Guid.Empty || prior.HandoffGroupId != groupId || prior.PositionState != EsDailyWavePositionState.OpeningPending ||
            prior.OpeningOperationId is not null || prior.SignedQuantity != 0 || observedNs <= 0) return false;
        return TryPublishObserved(prior with { PositionState = EsDailyWavePositionState.Flat,
            HandoffGroupId = null, LastOutcome = "NotDispatched", Reason = "NormalOwnerConfirmedNoPendingOperation",
            ObservedNs = Math.Max(prior.ObservedNs ?? 0, observedNs) }, prior.AdmissionRevision);
    }
    /// <summary>Off-path caller has obtained and reconciled normal coverage. A read begun before
    /// a newer reservation or gate transition cannot erase it with older Flat evidence.</summary>
    public bool TryPublishObserved(EsDailyWaveFinancialInput observed, long expectedAdmissionRevision) {
        ArgumentNullException.ThrowIfNull(observed);
        var prior = Read();
        if (prior.AdmissionRevision != expectedAdmissionRevision) return false;
        if (observed.RuntimeId!=prior.RuntimeId||observed.OwnerGeneration!=prior.OwnerGeneration||observed.Broker!=prior.Broker||observed.TradingValueDate!=prior.TradingValueDate||observed.Account != prior.Account || observed.PortfolioId != prior.PortfolioId || observed.FundId != prior.FundId ||
            observed.Contract != prior.Contract || observed.ObservedNs is not > 0 ||
            observed.ObservedNs < prior.ObservedNs || prior.FinancialRevision is not null && observed.FinancialRevision is null ||
            observed.FinancialRevision < prior.FinancialRevision || !Enum.IsDefined(observed.PositionState))
            throw new InvalidDataException("ES_DAILY.WAVE_POSITION.OBSERVED_SCOPE_OR_REVISION");
        var next = observed with { AdmissionRevision = checked(prior.AdmissionRevision + 1), AdmissionState = prior.AdmissionState };
        return ReferenceEquals(Interlocked.CompareExchange(ref current, next, prior), prior);
    }
}
