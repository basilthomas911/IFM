using System.Globalization;
using TomasAI.IFM.Application.TradeBroker.Contracts;
using TomasAI.IFM.Domain.Portfolio.Shared.Execution.EsDaily;
using TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Command.Model;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Composition;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily;
namespace TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;

/// <summary>Original committed protection facts; no Accepted session decision is synthesized.</summary>
public sealed partial record EsDailySnapshotProtectionInput(EsDailySnapshotRiskInputEnvelope Envelope,EsDailyComposedSnapshotCandidate Candidate,
    string Policy,string NativeEpoch,long NativeOrdinal,long SignalNs,DateOnly Date,DateTime FlattenUtc,double Threshold)
{
    public int ExpectedSignedQuantity { get; init; } = Candidate.OrderDirection;
    public void ValidateActualFill(BrokerOrderRequest order,BrokerObservation fill,BrokerObservation fee)
    {
        if(order.IsClosing||order.Legs.Length!=1||fill.Kind!=BrokerObservationKind.Execution||fee.Kind!=BrokerObservationKind.Commission||
            fill.ObservationId==Guid.Empty||fee.ObservationId==Guid.Empty||fill.BrokerOrderId!=order.BrokerOrderId||fee.BrokerOrderId!=order.BrokerOrderId||
            fill.AccountAlias!=order.AccountAlias||fee.AccountAlias!=order.AccountAlias||fill.ContractId!=Candidate.Contract||fill.SignedQuantity!=ExpectedSignedQuantity||
            fill.Price<=0||fill.OccurredAtUtc.Kind!=DateTimeKind.Utc||fee.OccurredAtUtc.Kind!=DateTimeKind.Utc||fee.Commission<0||
            order.Shape!=BrokerOrderShape.FuturesOutright||order.Legs[0].ContractId!=Candidate.Contract||order.Legs[0].SignedQuantity!=ExpectedSignedQuantity||order.Legs[0].CashMultiplier!=50)
            throw new InvalidDataException("ES_DAILY.SNAPSHOT_PROTECTION.ACTUAL_FILL_SCOPE");
    }
    public static EsDailySnapshotProtectionInput Read(EsDailyExecutionProposal proposal)
    {
        if(proposal.PayloadHash!=EsDailyExecutionPayloadHash.Compute(proposal))throw new InvalidDataException("ES_DAILY.SNAPSHOT_PROTECTION.PAYLOAD_HASH");
        var envelope=EsDailySnapshotRiskInputCodec.Decode(proposal.RiskCalculationInput);var s=envelope.Snapshot;
        var candidate=EsDailyComposedCandidateCodec.Read(envelope.ActualResults.Single(r=>r.Operator==EsDailyOperator.OrderComposition));
        var cut=Present(s.ObservationCut);var instrument=Present(s.InstrumentSession);
        var (policy,strategy,wave)=s.Identity.StrategyCode switch {
            EsDailyStrategyCode.MorningBull=>(EsDailyPolicyIds.Morning,EsDailyExecutionPolicy.MorningBull,Present(Present(s.MorningBull).Wave)),
            EsDailyStrategyCode.MorningBear=>(EsDailyPolicyIds.MorningBear,EsDailyExecutionPolicy.MorningBear,Present(Present(s.MorningBear).Wave)),
            EsDailyStrategyCode.AfternoonBullFade=>(EsDailyPolicyIds.BullFade,EsDailyExecutionPolicy.AfternoonBullFade,Present(Present(s.AfternoonBullFade).Wave)),
            EsDailyStrategyCode.AfternoonBearExtension=>(EsDailyPolicyIds.BearExtension,EsDailyExecutionPolicy.AfternoonBearExtension,Present(Present(s.AfternoonBearExtension).Wave)),
            _=>throw new InvalidDataException("ES_DAILY.SNAPSHOT_PROTECTION.STRATEGY")};
        var ordinal=Int64(cut.SourceOrdinal);var signal=Int64(cut.ExchangeEventNs);
        if(proposal.DecisionId!=envelope.TechnicalDecisionId||proposal.Strategy!=strategy||proposal.SourceOrdinal!=ordinal||proposal.Contract!=candidate.Contract||Math.Sign(proposal.SignedQuantity)!=candidate.OrderDirection||Math.Abs((long)proposal.SignedQuantity) is <1 or >15||candidate.MaximumUnits!=1||candidate.Multiplier!=50||candidate.Tick!=.25m||proposal.ValidUntilUtc.Kind!=DateTimeKind.Utc||proposal.ValidUntilUtc!=DateTime.UnixEpoch.AddTicks(candidate.ValidUntilNs/100))
            throw new InvalidDataException("ES_DAILY.SNAPSHOT_PROTECTION.PROPOSAL_SCOPE");
        var n=Present(wave.LockedThreshold);var threshold=n.NumericType==EsDailyNumericType.Float64?BitConverter.UInt64BitsToDouble(ulong.Parse(n.BitsHex!,NumberStyles.HexNumber,CultureInfo.InvariantCulture)):double.Parse(n.ExactText!,CultureInfo.InvariantCulture);
        return new(envelope,candidate,policy,Present(cut.SourceEpoch),ordinal,signal,DateOnly.ParseExact(Present(instrument.ValueDate),"yyyy-MM-dd",CultureInfo.InvariantCulture),DateTime.UnixEpoch.AddTicks(Int64(instrument.FlattenNs)/100),threshold){ExpectedSignedQuantity=proposal.SignedQuantity};
    }
    public EsDailyFillProtectionInput Bind(EsDailyCommittedExitFrame source) => Bind(source, null);
    public EsDailyFillProtectionInput Bind(EsDailyCommittedExitFrame source, EsDailyFrozenFillExitFacts? frozenFillFacts)
        =>Bind(source,frozenFillFacts,null);
    public EsDailyFillProtectionInput Bind(EsDailyCommittedExitFrame source, EsDailyFrozenFillExitFacts? frozenFillFacts,EsDailyFrozenEntryThresholdExitFacts? entryThresholdFacts)
    {
        if(Envelope.Protection is{} original && original.Signal!=source)throw new InvalidDataException("ES_DAILY.SNAPSHOT_PROTECTION.ORIGINAL_JOURNAL_RECEIPT");
        if(!Guid.TryParse(NativeEpoch,out var epoch)||source.Frame.OriginalNativeEpoch!=epoch||source.Frame.OriginalNativeOrdinal!=NativeOrdinal||source.Frame.EventNs!=SignalNs||source.FramesObservedId==Guid.Empty||source.FramesObservedRevision<=0||source.Session.Contract!=Candidate.Contract||source.Session.Date!=Date)
            throw new InvalidDataException("ES_DAILY.SNAPSHOT_PROTECTION.NATIVE_JOURNAL_BINDING");
        if(EsDailyExitPolicyVersions.IsMorningBullDual(Candidate.ExitPolicyVersion) && source.Frame.TrendExtremeCoverage!=EsDailyExitPolicyVersions.CompleteTrendExtremeCoverage)
            throw new InvalidDataException("ES_DAILY.SELECTED_EXIT.EXPLICIT_NATIVE_CAPTURE_REQUIRED");
        if(Candidate.ExitPolicyVersion==EsDailyExitPolicyVersions.MorningBullDual &&
            (frozenFillFacts is null||frozenFillFacts.ActualFillNs<SignalNs||frozenFillFacts.IndicatorTimeframe!=EsDailyExitPolicyVersions.FillAtrTimeframe||
             frozenFillFacts.RoundTripCostUsd!=Candidate.DeclaredRoundTripCostUsd||frozenFillFacts.CostModelId!=Candidate.CostModelId||
             frozenFillFacts.CostPriceBasis!=Candidate.CostPriceBasis))
            throw new InvalidDataException("ES_DAILY.SELECTED_EXIT.EXACT_FROZEN_FILL_COSTS_REQUIRED");
        if(Candidate.ExitPolicyVersion!=EsDailyExitPolicyVersions.MorningBullDual && frozenFillFacts is not null)
            throw new InvalidDataException("ES_DAILY.SELECTED_EXIT.UNEXPECTED_FILL_FACTS");
        if(EsDailyExitPolicyVersions.IsEntryThresholdDual(Candidate.ExitPolicyVersion))
        {
            var f=entryThresholdFacts;
            if(f is null||f.ActualFillNs<SignalNs||f.FillObservationId==Guid.Empty||f.DecisionId!=Envelope.TechnicalDecisionId||f.JournalEpoch!=source.JournalEpoch||f.SignalOrdinal!=source.Frame.Ordinal||f.SignalNs!=SignalNs||f.NativeEpoch!=epoch||f.NativeOrdinal!=NativeOrdinal||f.SnapshotHash!=Envelope.Snapshot.SnapshotHash||BitConverter.DoubleToInt64Bits(f.LockedThreshold)!=BitConverter.DoubleToInt64Bits(Threshold)||f.RoundedDistance!=Candidate.TrailDistance||f.RoundedDistance!=EsDailyCalculations.ExecutableTrailDistance(Threshold)||f.RoundTripCostUsd!=Candidate.DeclaredRoundTripCostUsd||f.CostModelId!=Candidate.CostModelId||f.CostPriceBasis!=Candidate.CostPriceBasis)
                throw new InvalidDataException("ES_DAILY.SELECTED_EXIT.ENTRY_THRESHOLD_BINDING_CHANGED");
        }
        else if(entryThresholdFacts is not null)throw new InvalidDataException("ES_DAILY.SELECTED_EXIT.UNEXPECTED_ENTRY_THRESHOLD_FACTS");
        return new(Envelope.TechnicalDecisionId,Policy,Candidate.Contract,Date,source.JournalEpoch,Candidate.OrderDirection,source.Frame.Ordinal,SignalNs,Threshold,Candidate.TrailDistance,EsDailyExitPolicyVersions.IsMorningBullDual(Candidate.ExitPolicyVersion)?null:Candidate.LogicalTarget,DateTime.UnixEpoch.AddTicks(Candidate.ValidUntilNs/100),FlattenUtc,Candidate.DrawdownUsd,Candidate.ProtectionKind==EsDailySnapshotProtectionKind.FullTTrailNativeUp) { ExitPolicyVersion=Candidate.ExitPolicyVersion, FrozenFillExitFacts=frozenFillFacts,FrozenEntryThresholdExitFacts=entryThresholdFacts };
    }
    public EsDailyFrozenEntryThresholdExitFacts FreezeEntryThreshold(EsDailyCommittedExitFrame source,long actualFillNs,Guid fillObservationId)
    {
        if(!EsDailyExitPolicyVersions.IsEntryThresholdDual(Candidate.ExitPolicyVersion)||!Guid.TryParse(NativeEpoch,out var epoch))throw new InvalidDataException("ES_DAILY.SELECTED_EXIT.ENTRY_THRESHOLD_VERSION_REQUIRED");
        var facts=new EsDailyFrozenEntryThresholdExitFacts(actualFillNs,fillObservationId,Envelope.TechnicalDecisionId,Threshold,EsDailyCalculations.ExecutableTrailDistance(Threshold),source.JournalEpoch,source.Frame.Ordinal,SignalNs,epoch,NativeOrdinal,Envelope.Snapshot.SnapshotHash??throw new InvalidDataException("Original snapshot hash required"),Candidate.DeclaredRoundTripCostUsd??throw new InvalidDataException("Declared cost required"),Candidate.CostModelId??throw new InvalidDataException("Declared cost model required"),Candidate.CostPriceBasis??throw new InvalidDataException("Declared cost basis required"));
        _=Bind(source,null,facts);return facts;
    }
    static T Present<T>(EsDailyField<T> field) where T:class=>field is{Status:EsDailyFieldStatus.Present,Value:{} v}?v:throw new InvalidDataException("ES_DAILY.SNAPSHOT_PROTECTION.ORIGINAL_FACT_MISSING");
    static long Int64(EsDailyField<EsDailyNumber> field){var n=Present(field);return n.NumericType==EsDailyNumericType.Int64?long.Parse(n.ExactText!,CultureInfo.InvariantCulture):throw new InvalidDataException("Exact source coordinate required.");}
}
