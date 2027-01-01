using System.Collections.Immutable;
using System.Globalization;
using TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Command.Model;
using TomasAI.IFM.Domain.Portfolio.Shared.Execution.EsDaily;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Composition;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;

namespace TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
public sealed partial class EsDailyExecutionCommandProducer
{
 public bool TryPrepare(EsDailyStrategySnapshot snapshot,ImmutableArray<EsDailyOperatorResult> actualResults,out SubmitEsDailyOpeningCommand? command,out string reason)
  =>TryPrepareEnvelope(new(EsDailySnapshotRiskInputCodec.Version,Guid.NewGuid(),snapshot.Identity.EvaluationId,snapshot,actualResults),out command,out reason);

 /// <summary>Financially permitted adapter binds a previously frozen grant-free envelope to current real owner authority.</summary>
 public bool TryPrepareEnvelope(EsDailySnapshotRiskInputEnvelope envelope,out SubmitEsDailyOpeningCommand? command,out string reason)
 {
  command=null;reason="ProducerNotReady";var prepared=Volatile.Read(ref current);var now=clock.GetUtcNow().UtcDateTime;
  if(prepared is null||prepared.Grant.ValidUntilUtc<=now||prepared.Exposure.SignedPosition!=0||prepared.Exposure.ObservedAtUtc>now||now-prepared.Exposure.ObservedAtUtc>TimeSpan.FromSeconds(2))return false;
  try{
   var technicalDecision=envelope.TechnicalDecisionId;var payload=EsDailySnapshotRiskInputCodec.Encode(envelope);
   var frozen=EsDailySnapshotRiskInputCodec.Decode(payload);var s=frozen.Snapshot;
   if(frozen.Protection is not{} protection||protection.GrantId!=prepared.Grant.GrantId||protection.FinancialOwnerGeneration!=prepared.Grant.OwnerGeneration){reason="SnapshotProtectionOwnerNotReady";return false;}
   var candidate=EsDailyComposedCandidateCodec.Read(frozen.ActualResults.Single(r=>r.Operator==EsDailyOperator.OrderComposition));
   var risk=EsDailySnapshotRiskProposalCodec.Read(frozen.ActualResults.Single(r=>r.Operator==EsDailyOperator.RiskManagement));
   var captured=EsDailyCapturedRiskAuthorityCodec.Read(s.Extensions[EsDailyCapturedRiskAuthorityCodec.ExtensionKey]);
   if(captured.Authority.PortfolioId!=prepared.Grant.PortfolioId||captured.Authority.FundId!=prepared.Grant.FundId){reason="SnapshotPortfolioFundScopeMismatch";return false;}
   long Read(EsDailyField<EsDailyNumber> field)=>field is{Status:EsDailyFieldStatus.Present,Value:{NumericType:EsDailyNumericType.Int64,ExactText:{} text}}?long.Parse(text,CultureInfo.InvariantCulture):throw new InvalidDataException("Original source coordinate unavailable.");
   var cut=s.ObservationCut.Value??throw new InvalidDataException("Missing observation cut.");var at=DateTime.UnixEpoch.AddTicks(Read(cut.KnowledgeCutNs)/100);var created=DateTime.UnixEpoch.AddTicks(Read(cut.SignalCreatedNs)/100);var valid=DateTime.UnixEpoch.AddTicks(candidate.ValidUntilNs/100);
   if(candidate.Contract!=prepared.Grant.ExactContract||candidate.MaximumUnits!=1||risk.AccountAlias!=prepared.Grant.AccountAlias||risk.Environment!="Emulator"||at>now||created>now||now-at>TimeSpan.FromSeconds(2)||now-created>TimeSpan.FromSeconds(2)||valid<=now){reason="SnapshotCandidateExpiredOrScopeMismatch";return false;}
   var flatten=DateTime.UnixEpoch.AddTicks(Read(s.InstrumentSession.Value!.FlattenNs)/100);
   if(prepared.Grant.CapitalPolicy is not null && (s.InstrumentSession.Value.IsShortened.Value is not{} shortened ||
       !DateOnly.TryParseExact(s.InstrumentSession.Value.ValueDate.Value,"yyyy-MM-dd",CultureInfo.InvariantCulture,System.Globalization.DateTimeStyles.None,out var sessionDate) ||
       flatten!=EsDailyQuantityModel.FlatByUtc(sessionDate,shortened.Value))){reason="StoneXSessionFlatByMismatch";return false;}
   if(now>=flatten.AddSeconds(-1)){reason="SessionFlattenReleaseReached";return false;}
   var strategy=s.Identity.StrategyCode switch{EsDailyStrategyCode.MorningBull=>EsDailyExecutionPolicy.MorningBull,EsDailyStrategyCode.MorningBear=>EsDailyExecutionPolicy.MorningBear,EsDailyStrategyCode.AfternoonBullFade=>EsDailyExecutionPolicy.AfternoonBullFade,EsDailyStrategyCode.AfternoonBearExtension=>EsDailyExecutionPolicy.AfternoonBearExtension,_=>throw new InvalidDataException("Unknown strategy.")};
   var quantity=1;
   if(prepared.Grant.CapitalPolicy is not null)
   {
    var field=s.Configuration.Value!.RiskLimit.Value!;
    var fraction=decimal.Parse(field.ExactText!,CultureInfo.InvariantCulture);
    if(field.NumericType!=EsDailyNumericType.Decimal||fraction is <=0 or >1||risk.Sizing.Requirements is not{} unit){reason="CapturedQuantitySizingUnavailable";return false;}
    quantity=EsDailyQuantityModel.SizeWithinAuthority(prepared.Grant,Math.Min(prepared.Grant.AvailableCash,prepared.Exposure.ConfirmedCash),unit,
      Math.Min(captured.Authority.PerTradeLossBudget,captured.Authority.RiskCapital*fraction));
   }
   if(quantity==0){reason="BufferedCapitalUnavailable";return false;}
   var proposal=new EsDailyExecutionProposal{IntentId=Guid.NewGuid(),DecisionId=technicalDecision,ConsumptionKey=$"{prepared.Grant.GrantId:N}/snapshot/{s.Identity.EvaluationId}",Strategy=strategy,Contract=candidate.Contract,RootSymbol="ES",Horizon="Daily",SignedQuantity=candidate.OrderDirection*quantity,LimitPrice=candidate.OrderDirection*candidate.SignedWorst,ValidUntilUtc=valid,PolicyHash=prepared.Grant.PolicyHash,BrokerOwnerEpoch=prepared.Exposure.BrokerOwnerEpoch,SnapshotRevision=prepared.Exposure.SnapshotRevision,EvidenceAtUtc=at,SourceOrdinal=Read(cut.SourceOrdinal),RiskCalculationInput=payload};
   proposal=proposal with{PayloadHash=EsDailyExecutionPayloadHash.Compute(proposal)};
   command=new(){CommandId=Guid.NewGuid(),EntityId=new(prepared.Grant.Lane),OwnerGeneration=prepared.Grant.OwnerGeneration,Subject=new(ActorType.Command,SubmitEsDailyOpeningCommand.Actor,SubmitEsDailyOpeningCommand.Verb,prepared.Grant.Lane),Proposal=proposal};reason="FrozenSnapshotCandidate";return true;
  }catch(Exception e)when(e is ArgumentException or InvalidDataException or InvalidOperationException or System.Text.Json.JsonException or FormatException or OverflowException or KeyNotFoundException or InvalidCastException){reason="SnapshotProducerInputInvalid";return false;}
 }
}

