using System.Collections.Immutable;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.RiskManagement;

namespace TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.RiskManager.Model;

/// <summary>Admits an ES/Daily unit against its frozen actual-fill-anchored
/// trailing distance. The stress scenario is disclosed separately, not erased.
/// Neither the stop nor this budget guarantees a maximum execution loss.</summary>
public static class EsDailyStopRiskModel
{
    public static RiskUnitResult Calculate(ImmutableArray<RiskLegInput> legs, decimal worstDebit,
        decimal composerCostReserve, decimal composerIncludedEntryFees, decimal incrementalLossReserve,
        decimal? plannedFutureLoss, decimal? composerFutureStressLoss, RiskSizingPolicy policy,
        EsDailyEntryEvidence evidence, CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(policy); ArgumentNullException.ThrowIfNull(evidence);
        var decision = evidence.Decision;
        RiskUnitModel.Require(policy.Horizon == TimeFrameType.Daily && policy.MaximumUnits == 1
            && policy.FuturesLossBasis == EsDailyStopRiskPolicy.Basis
            && policy.FuturesRoundTripCommissionUsd is >= 0 and <= 2000
            && policy.FuturesExecutionAllowanceTicks is >= 0 and <= 10000
            && composerIncludedEntryFees >= 0 && policy.FuturesRoundTripCommissionUsd >= composerIncludedEntryFees,
            "RM.ES_DAILY.STOP_POLICY_INVALID");
        int direction = decision.Policy switch { EsDailyPolicyIds.Morning => 1,
            EsDailyPolicyIds.MorningBear or EsDailyPolicyIds.BullFade or EsDailyPolicyIds.BearExtension => -1, _ => 0 };
        RiskUnitModel.Require(legs.Length == 1 && legs[0].IsFuture && legs[0].Multiplier == 50
            && legs[0].SignedRatio == direction && direction != 0
            && legs[0].InstrumentId.StartsWith("ES", StringComparison.Ordinal)
            && evidence.SessionId.Contract == legs[0].InstrumentId && evidence.SourceEpoch != Guid.Empty
            && evidence.DecisionEventLogId > 0 && evidence.DecisionStreamVersion > 0 && evidence.DecisionSourceEventId != Guid.Empty
            && decision.Id != Guid.Empty && decision.Accepted && decision.TradeDirection == direction
            && decision.DcOrdinal > 0 && decision.SignalOrdinal > decision.DcOrdinal && decision.SignalNs >= decision.DcNs
            && double.IsFinite(decision.Threshold) && decision.Threshold > 0
            && decision.TrailDistance > 0 && decision.TrailDistance % .25m == 0,
            "RM.ES_DAILY.STOP_EVIDENCE_INVALID");
        var morningBear = decision.Policy == EsDailyPolicyIds.MorningBear;
        RiskUnitModel.Require(!morningBear || decision.MorningBear is { Policy.IsResearchedPolicy: true, SignalIndicators.Atr14: >= 10 }
            && decision.Threshold == 15 && decision.EntryFraction == .5m, "RM.ES_DAILY.MORNING_BEAR_EVIDENCE_INVALID");
        var required = morningBear ? decision.MorningBear!.Policy.TrailingDrawdownUsd / 50m
            : (decimal)(Math.Ceiling((decision.Threshold - 1e-10) * 4) / 4);
        RiskUnitModel.Require(decision.TrailDistance == required
            && (decision.Policy != EsDailyPolicyIds.BearExtension || decision.Threshold == 15)
            && plannedFutureLoss == required * 50m + composerCostReserve,
            "RM.ES_DAILY.FROZEN_STOP_MISMATCH");
        return CalculateFrozenStopCore(legs,worstDebit,composerCostReserve,composerIncludedEntryFees,incrementalLossReserve,plannedFutureLoss,composerFutureStressLoss,policy,required,token);
    }

    /// <summary>Pure arithmetic for an actual snapshot-selected/composed stop. It grants no financial authority.
    /// The snapshot adapter owns source/group/protection validation; no legacy Accepted event is manufactured.</summary>
    public static RiskUnitResult CalculateSnapshotStop(ImmutableArray<RiskLegInput> legs,decimal worstDebit,
        decimal composerCostReserve,decimal composerIncludedEntryFees,decimal incrementalLossReserve,
        decimal? plannedFutureLoss,decimal? composerFutureStressLoss,RiskSizingPolicy policy,decimal required,CancellationToken token=default)
    {
        ArgumentNullException.ThrowIfNull(policy);
        RiskUnitModel.Require(policy.Horizon==TimeFrameType.Daily&&policy.MaximumUnits==1&&policy.FuturesLossBasis==EsDailyStopRiskPolicy.Basis
            &&policy.FuturesRoundTripCommissionUsd is >=0 and <=2000&&policy.FuturesExecutionAllowanceTicks is >=0 and <=10000
            &&composerIncludedEntryFees>=0&&policy.FuturesRoundTripCommissionUsd>=composerIncludedEntryFees,"RM.ES_DAILY.STOP_POLICY_INVALID");
        RiskUnitModel.Require(legs.Length==1&&legs[0].IsFuture&&legs[0].Multiplier==50&&Math.Abs(legs[0].SignedRatio)==1
            &&legs[0].InstrumentId.StartsWith("ES",StringComparison.Ordinal)&&required>0&&required%.25m==0
            &&plannedFutureLoss==required*50m+composerCostReserve,"RM.ES_DAILY.FROZEN_STOP_MISMATCH");
        return CalculateFrozenStopCore(legs,worstDebit,composerCostReserve,composerIncludedEntryFees,incrementalLossReserve,plannedFutureLoss,composerFutureStressLoss,policy,required,token);
    }

    static RiskUnitResult CalculateFrozenStopCore(ImmutableArray<RiskLegInput> legs,decimal worstDebit,
        decimal composerCostReserve,decimal composerIncludedEntryFees,decimal incrementalLossReserve,
        decimal? plannedFutureLoss,decimal? composerFutureStressLoss,RiskSizingPolicy policy,decimal required,CancellationToken token)
    {
        var stress = RiskUnitModel.Calculate(legs, worstDebit, composerCostReserve, incrementalLossReserve,
            plannedFutureLoss, composerFutureStressLoss, token);
        var allowance = policy.FuturesExecutionAllowanceTicks!.Value * .25m * 50m;
        var fees = policy.FuturesRoundTripCommissionUsd!.Value;
        return stress with { LossCharge = RiskUnitModel.CeilingMoney(required * 50m + fees + allowance + incrementalLossReserve),
            ComposerFeeReserve = composerIncludedEntryFees, LossBasis = EsDailyStopRiskPolicy.Basis,
            InitialTrailingStopDistance = required, RoundTripCommissionUsd = fees, ExecutionAllowanceUsd = allowance };
    }
}
