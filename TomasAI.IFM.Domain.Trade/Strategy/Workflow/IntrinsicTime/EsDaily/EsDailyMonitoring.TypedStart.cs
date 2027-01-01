using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
namespace TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily;
/// <summary>Frozen protection facts from a verified committed opening input. No strategy eligibility or Accepted flag.</summary>
public sealed record EsDailyFillProtectionInput(Guid DecisionId,string Policy,string Contract,DateOnly Date,Guid SourceEpoch,int TradeDirection,long SignalOrdinal,long SignalNs,double Threshold,decimal TrailDistance,decimal? SignalTarget,DateTime EntryWindowEndUtc,DateTime FlattenAtUtc,decimal? PublishedCashDrawdownUsd,bool NativeExtensionExit=false)
{
 [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
 public string? ExitPolicyVersion {get;init;}
 [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
 public EsDailyFrozenFillExitFacts? FrozenFillExitFacts {get;init;}
 [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
 public EsDailyFrozenEntryThresholdExitFacts? FrozenEntryThresholdExitFacts {get;init;}
}
public static partial class EsDailyMonitoring
{
    public static EsDailyPositionMonitoring Start(EsDailyFillProtectionInput input, Guid executionId, decimal fill,
        long fillNs, long firstEligibleOrdinal, decimal approvedDistance, bool verifiedAnchor, DateTime authorizationEndUtc, decimal openingCostsUsd = 0)
    {
        ArgumentNullException.ThrowIfNull(input);
        var direction = Direction(input.Policy);
        var morningBear = input.Policy == EsDailyPolicyIds.MorningBear;
        var dual=EsDailyExitPolicyVersions.IsMorningBullDual(input.ExitPolicyVersion);
        var entryThreshold=EsDailyExitPolicyVersions.IsEntryThresholdDual(input.ExitPolicyVersion);
        var bear1750=input.ExitPolicyVersion==EsDailyExitPolicyVersions.MorningBear1750;
        if(input.ExitPolicyVersion is not null&&!(dual&&input.Policy==EsDailyPolicyIds.Morning||bear1750&&morningBear)||input.ExitPolicyVersion!=EsDailyExitPolicyVersions.MorningBullDual&&input.FrozenFillExitFacts is not null||!entryThreshold&&input.FrozenEntryThresholdExitFacts is not null)
            throw new ArgumentException("ES_DAILY.SELECTED_EXIT_VERSION_INVALID");
        if(input.NativeExtensionExit && input.Policy!=EsDailyPolicyIds.Morning)throw new ArgumentException("ES_DAILY.NATIVE_ONLY_PROTECTION_POLICY_INVALID");
        if (morningBear && (input.PublishedCashDrawdownUsd != (bear1750?1750m:2000m) || openingCostsUsd < 0))
            throw new ArgumentException("ES_DAILY.MORNING_BEAR_FILL_POLICY_INVALID");
        if (input.DecisionId == Guid.Empty || input.TradeDirection != direction || executionId == Guid.Empty
            || input.SourceEpoch == Guid.Empty || fill <= 0 || fill % .25m != 0 || fillNs < input.SignalNs
            || firstEligibleOrdinal <= input.SignalOrdinal || input.TrailDistance <= 0 || input.TrailDistance % .25m != 0
            || input.EntryWindowEndUtc.Kind != DateTimeKind.Utc || input.FlattenAtUtc.Kind != DateTimeKind.Utc
            || authorizationEndUtc.Kind != DateTimeKind.Utc || input.Threshold <= 0)
            throw new ArgumentException("ES_DAILY.FILL_EVIDENCE_INVALID");
        var required = morningBear ? input.PublishedCashDrawdownUsd!.Value / 50m : (decimal)(Math.Ceiling((input.Threshold - 1e-10) * 4) / 4);
        if (input.TrailDistance != required || input.Policy is EsDailyPolicyIds.BearExtension or EsDailyPolicyIds.MorningBear && input.Threshold != 15)
            throw new ArgumentException("ES_DAILY.FROZEN_TRAIL_INVALID");
        var at = DateTime.UnixEpoch.AddTicks(fillNs / 100);
        var target = input.Policy == EsDailyPolicyIds.BearExtension ? fill - 7.5m : input.SignalTarget;
        var cash = morningBear ? new EsDailyCashDrawdown(input.PublishedCashDrawdownUsd!.Value, openingCostsUsd, 0) : null;
        var reason = !verifiedAnchor ? "ENTRY.PROTECTION.HANDOFF_UNVERIFIED"
            : at >= input.EntryWindowEndUtc || at >= input.FlattenAtUtc || at >= authorizationEndUtc ? "ENTRY.PROTECTION.LATE_FILL"
            : !morningBear && !dual && !input.NativeExtensionExit && (target is null || direction * (target.Value - fill) <= 0) ? "ENTRY.PROTECTION.TARGET_PASSED"
            : approvedDistance < required ? "ENTRY.PROTECTION.RISK_EXCEEDED"
            : cash is not null && cash.OpeningCostsUsd >= cash.MaximumUsd ? "PLAN.ES_DAILY.TRAILING_DRAWDOWN" : null;
        return new()
        {
            DecisionId = input.DecisionId, Policy = input.Policy, Contract = input.Contract, Date = input.Date,
            SourceEpoch = input.SourceEpoch, Direction = direction, ExecutionId = executionId, FillNs = fillNs, FillPrice = fill,
            TrailDistance = required, Extreme = fill, Stop = cash is null ? fill - direction * required : CashStop(fill, cash), Target = target, CashDrawdown = cash,
            LastOrdinal = firstEligibleOrdinal - 1, LastNs = fillNs, LastPrice = fill,
            FlattenUtc = input.FlattenAtUtc, ExitReason = reason, ExitNs = reason is null ? null : fillNs,
            ExitPolicyVersion=input.ExitPolicyVersion,MorningBullDualStop=dual?(entryThreshold?StartEntryThresholdDual(input,executionId,fill,fillNs):StartDual(input.FrozenFillExitFacts,fill,fillNs)):null,LastObservationAvailableNs=dual?fillNs:null
        };
    }

}

