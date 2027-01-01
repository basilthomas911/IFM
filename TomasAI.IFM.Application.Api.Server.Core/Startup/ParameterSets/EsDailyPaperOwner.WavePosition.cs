using TomasAI.IFM.Application.TradeBroker.Contracts;
using TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Command.Actor;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Runtime;
namespace TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
public sealed partial class EsDailyPaperOwner
{
    public EsDailyWaveFinancialInput ReadWaveFinancialInput() => wavePosition.Read();
    public string? WaveOpeningBlockReason => wavePosition.OpeningBlockReason;
    long WaveNowNs => checked((clock.GetUtcNow().UtcTicks - DateTimeOffset.UnixEpoch.UtcTicks) * 100);
    public void InitializeFreshWavePosition() {
        var active = running;
        if (!Ready || active is null || active.Session.OpeningBlockReason is not null || replay?.RamSource?.OpeningCount != 0)
            throw new InvalidOperationException("ES_DAILY.WAVE_POSITION.ACTUAL_FRESH_OWNER_REQUIRED");
        wavePosition.InitializeFreshNormal(new() { PositionState = EsDailyWavePositionState.Flat, SignedQuantity = 0,
            Account = active.Grant.AccountAlias, PortfolioId = active.Grant.PortfolioId, FundId = active.Grant.FundId,
            Contract = active.Grant.ExactContract, TradingValueDate=active.Id.Date, RuntimeId=active.Id.ScopeId.ToString("D"), OwnerGeneration=active.Grant.OwnerGeneration, Broker="Emulator", ObservedNs = WaveNowNs, LastOutcome = "FreshNormalFinancialInitialization" });
    }
    /// <summary>Bind only the already reserved selected workflow; a later signal cannot change an open position owner.</summary>
    public void BindWaveStrategyOwner(EsDailyRuntimeGroupResult runtime) {
        if(runtime.Group.Snapshots.Length!=1)throw new InvalidDataException("ES_DAILY.ROUTER.SINGLE_SELECTED_SNAPSHOT_REQUIRED");
        var prior=wavePosition.Read();
        if(prior.HandoffGroupId!=runtime.Group.GroupId||prior.PositionState!=EsDailyWavePositionState.OpeningPending||prior.SignedQuantity!=0)
            throw new InvalidDataException("ES_DAILY.ROUTER.PENDING_OWNER_MISMATCH");
        var facts=runtime.Group.Snapshots[0].Facts;
        var wave=facts.Identity.StrategyCode switch {
            TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.EsDailyStrategyCode.MorningBull=>facts.MorningBull.Value?.Wave.Value,
            TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.EsDailyStrategyCode.MorningBear=>facts.MorningBear.Value?.Wave.Value,
            TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.EsDailyStrategyCode.AfternoonBullFade=>facts.AfternoonBullFade.Value?.Wave.Value,
            _=>facts.AfternoonBearExtension.Value?.Wave.Value};
        if(wave?.ClockId.Value is not{} clockId||facts.Configuration.Value?.PolicyVersion.Value is not{} policy)
            throw new InvalidDataException("ES_DAILY.ROUTER.POSITION_LINEAGE_REQUIRED");
        var waveId=wave.WaveId.Value;
        if(string.IsNullOrEmpty(waveId)) {
            var dc=wave.Dc.Value?.SourceOrdinal.Value;
            var parsed=dc is null?default:EsDailyRuntimeNumber.Parse(dc);
            var epoch=facts.ObservationCut.Value?.SourceEpoch.Value;
            if(dc is null||!parsed.Parsed||parsed.Int64<=0||string.IsNullOrEmpty(epoch))throw new InvalidDataException("ES_DAILY.ROUTER.POSITION_DC_LINEAGE_REQUIRED");
            waveId=epoch+"|"+clockId+"|"+parsed.Int64.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }
        if(!wavePosition.TryPublishObserved(prior with {OwnedStrategy=facts.Identity.StrategyCode,OwnerClockId=clockId,OwnerWaveId=waveId,OwnerPolicyVersion=policy},prior.AdmissionRevision))
            throw new InvalidOperationException("ES_DAILY.ROUTER.POSITION_BINDING_CHANGED");
    }
    public bool TryReserveWaveOpening(Guid groupId) => wavePosition.TryReserveOpening(groupId, WaveNowNs);
    public void ReleaseUnusedWaveHandoff(Guid groupId) {
        if (replay?.RamSource?.OpeningCount == 0 && running?.Session.OpeningBlockReason is null)
            wavePosition.TryReleaseUnusedHandoff(groupId, WaveNowNs);
    }
    public void MarkWaveRecoveryPending(string reason) => wavePosition.MarkRecoveryPending(reason, WaveNowNs);
    public void PublishWaveFinancialRevision(long revision) {
        var prior = wavePosition.Read();
        if (prior.AdmissionRevision == 0 || prior.FinancialRevision == revision) return;
        wavePosition.TryPublishObserved(prior with { FinancialRevision = revision }, prior.AdmissionRevision);
    }
    void PublishPreparedWaveOpening(Guid operationId) {
        var prior = wavePosition.Read();
        if (prior.AdmissionRevision == 0) return;
        wavePosition.TryPublishObserved(prior with { PositionState = EsDailyWavePositionState.OpeningPending,
            OpeningOperationId = operationId, LastOutcome = "Prepared", Reason = "OpeningAdmissionPending" }, prior.AdmissionRevision);
    }
    void PublishWaveDefinitiveNonDispatch(EsDailySubmissionResult result) {
        var prior = wavePosition.Read();
        if (prior.AdmissionRevision == 0 || prior.SignedQuantity != 0 ||
            prior.OpeningOperationId is {} id && result.IntentId != Guid.Empty && id != result.IntentId ||
            replay?.RamSource?.OpeningCount != 0 || running?.Session.OpeningBlockReason is not null) return;
        wavePosition.TryPublishObserved(prior with { PositionState = EsDailyWavePositionState.Flat,
            OpeningOperationId = null, ClosingOperationId = null, AdjustmentOperationId = null, HandoffGroupId = null,
            OwnedStrategy=null, OwnerClockId=null, OwnerWaveId=null, OwnerPolicyVersion=null, EsOpenPositionCount=0, EsPendingOperationCount=0, LastOutcome = result.Outcome, Reason = result.Category, ObservedNs = WaveNowNs }, prior.AdmissionRevision);
    }
    void PublishWaveCoverage(Active active, BrokerSubmissionRecovery coverage, long expectedRevision) {
        var prior = wavePosition.Read();
        if (prior.AdmissionRevision == 0 || prior.AdmissionRevision != expectedRevision) return;
        var orders = coverage.Orders.Where(o => o.Identity?.GrantId == active.Grant.GrantId).ToArray();
        var quantity = coverage.Account.Positions.Where(p => p.ContractId == active.Grant.ExactContract).Sum(p => p.SignedQuantity);
        var working = orders.FirstOrDefault(o => !o.Filled && !o.Cancelled);
        var opening = orders.LastOrDefault(o => !o.Request.IsClosing && o.Filled &&
            o.Request.Legs[0].SignedQuantity+orders.Where(c=>c.Request.IsClosing&&c.Identity?.TradeId==o.Identity?.TradeId).Sum(c=>Math.Sign(c.Request.Legs[0].SignedQuantity)*c.FilledUnits)!=0);
        var currentTrade = opening?.Identity?.TradeId ?? working?.Identity?.TradeId ??
            orders.FirstOrDefault(o => !o.Request.IsClosing && o.Request.OperationId == prior.OpeningOperationId)?.Identity?.TradeId;
        var close = EsDailyWavePositionCoverage.MatchingClose(orders, currentTrade);
        var state = !coverage.Account.Complete || coverage.Receipts.Any(r => r.Outcome == BrokerDispatchOutcome.OutcomeUnknown)
            ? EsDailyWavePositionState.UnavailableUnresolved
            : working is not null ? working.Request.IsClosing ? EsDailyWavePositionState.ClosingAdjustmentPending : EsDailyWavePositionState.OpeningPending
            : quantity != 0 ? EsDailyWavePositionState.Open
            : replay?.RamSource?.OpeningCount > 0 ? (prior.PositionState == EsDailyWavePositionState.ClosingAdjustmentPending || close is not null
                ? EsDailyWavePositionState.ClosingAdjustmentPending : EsDailyWavePositionState.OpeningPending)
            : EsDailyWavePositionState.Flat;
        wavePosition.TryPublishObserved(prior with { PositionState = state, SignedQuantity = quantity,
            ObservedNs = Math.Max(prior.ObservedNs ?? 0, checked((coverage.Account.AsOfUtc.Ticks - DateTime.UnixEpoch.Ticks) * 100)),
            EsOpenPositionCount=coverage.Account.Positions.Count(p=>p.SignedQuantity!=0&&p.ContractId.StartsWith("ES",StringComparison.Ordinal)),
            EsPendingOperationCount=coverage.Orders.Count(o=>!o.Filled&&!o.Cancelled),
            OwnedStrategy=state==EsDailyWavePositionState.Flat?null:prior.OwnedStrategy,
            OwnerClockId=state==EsDailyWavePositionState.Flat?null:prior.OwnerClockId,
            OwnerWaveId=state==EsDailyWavePositionState.Flat?null:prior.OwnerWaveId,
            OwnerPolicyVersion=state==EsDailyWavePositionState.Flat?null:prior.OwnerPolicyVersion,
            PositionId = opening?.Identity?.TradeId.ToString() ?? (quantity != 0 ? prior.PositionId : null),
            OpeningOperationId = working is { Request.IsClosing: false } ? working.Request.OperationId : opening?.Request.OperationId,
            ClosingOperationId = close?.Request.OperationId,
            HandoffGroupId = state == EsDailyWavePositionState.Flat ? null : prior.HandoffGroupId,
            LastOutcome = state switch { EsDailyWavePositionState.Flat => "ReconciledFlat", EsDailyWavePositionState.Open => "Filled", _ => "Pending" },
            Reason = state == EsDailyWavePositionState.UnavailableUnresolved ? "BrokerCoverageIncompleteOrUnknown" :
                state is EsDailyWavePositionState.OpeningPending or EsDailyWavePositionState.ClosingAdjustmentPending ? "NormalFinancialOwnershipPending" : null
        }, expectedRevision);
    }
}

/// <summary>Read-model projection only; old round-trip receipts cannot label a new opening as Closing.</summary>
public static class EsDailyWavePositionCoverage
{
    public static BrokerRecoveredSubmission? MatchingClose(BrokerRecoveredSubmission[] orders, int? tradeId)
        => tradeId is {} id ? orders.LastOrDefault(o => o.Request.IsClosing && !o.Cancelled && o.Identity?.TradeId == id) : null;
}
