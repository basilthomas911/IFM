using System.Collections.Immutable;
using System.Globalization;
using TomasAI.IFM.Domain.Portfolio.Shared.Execution.EsDaily;
using TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Command.Model;
using TomasAI.IFM.Domain.Portfolio.Shared.Financial;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Composition;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.RiskManagement;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.TradeSelection;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.RiskManager.Model;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Evaluation;

namespace TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
public sealed partial class EsDailyPortfolioRiskEvaluator
{
 EsDailyPortfolioRiskEvaluation CalculateSnapshot(Prepared prepared,EsDailyExecutionGrant grant,EsDailyExecutionProposal proposal,DateTime atUtc)
 {
  try{
   var envelope=EsDailySnapshotRiskInputCodec.Decode(proposal.RiskCalculationInput);var s=envelope.Snapshot;
   var candidate=EsDailyComposedCandidateCodec.Read(envelope.ActualResults.Single(r=>r.Operator==EsDailyOperator.OrderComposition));
   var pure=EsDailySnapshotRiskProposalCodec.Read(envelope.ActualResults.Single(r=>r.Operator==EsDailyOperator.RiskManagement));
   var captured=EsDailyCapturedRiskAuthorityCodec.Read(s.Extensions[EsDailyCapturedRiskAuthorityCodec.ExtensionKey]);
   if(captured.Authority.PortfolioId!=grant.PortfolioId||captured.Authority.FundId!=grant.FundId)return Reject("SnapshotPortfolioFundScopeMismatch");
   long Read(EsDailyField<EsDailyNumber> f)=>f is{Status:EsDailyFieldStatus.Present,Value:{NumericType:EsDailyNumericType.Int64,ExactText:{} t}}?long.Parse(t,CultureInfo.InvariantCulture):throw new InvalidDataException("Missing exact coordinate.");
   decimal Decimal(EsDailyField<EsDailyNumber> f)=>f is{Status:EsDailyFieldStatus.Present,Value:{NumericType:EsDailyNumericType.Decimal,ExactText:{} t}}?decimal.Parse(t,CultureInfo.InvariantCulture):throw new InvalidDataException("Missing exact cost.");
   var expectedStrategy=s.Identity.StrategyCode switch{EsDailyStrategyCode.MorningBull=>EsDailyExecutionPolicy.MorningBull,EsDailyStrategyCode.MorningBear=>EsDailyExecutionPolicy.MorningBear,EsDailyStrategyCode.AfternoonBullFade=>EsDailyExecutionPolicy.AfternoonBullFade,EsDailyStrategyCode.AfternoonBearExtension=>EsDailyExecutionPolicy.AfternoonBearExtension,_=>throw new InvalidDataException("Unknown strategy.")};
   var cut=s.ObservationCut.Value??throw new InvalidDataException("Missing cut.");var observed=DateTime.UnixEpoch.AddTicks(Read(cut.KnowledgeCutNs)/100);var created=DateTime.UnixEpoch.AddTicks(Read(cut.SignalCreatedNs)/100);var valid=DateTime.UnixEpoch.AddTicks(candidate.ValidUntilNs/100);
   if(envelope.TechnicalDecisionId!=proposal.DecisionId||expectedStrategy!=proposal.Strategy||candidate.Contract!=proposal.Contract||candidate.Contract!=grant.ExactContract||candidate.OrderDirection!=proposal.SignedQuantity||proposal.LimitPrice!=candidate.OrderDirection*candidate.SignedWorst||proposal.SourceOrdinal!=Read(cut.SourceOrdinal)||proposal.EvidenceAtUtc!=observed||proposal.ValidUntilUtc!=valid||created>atUtc||atUtc-created>TimeSpan.FromSeconds(2)||atUtc>=valid||proposal.ConsumptionKey!=$"{grant.GrantId:N}/snapshot/{envelope.EvaluationId}"||pure.AccountAlias!=grant.AccountAlias||pure.Environment!="Emulator"||pure.RequiredAllocationCapital!=50000m||candidate.MaximumUnits!=1||candidate.Multiplier!=50||candidate.Tick!=.25m)return Reject("SnapshotPortfolioRiskInputBindingInvalid");
   var config=s.Configuration.Value??throw new InvalidDataException("Missing published configuration.");var catalog=s.Catalog.Value??throw new InvalidDataException("Missing catalog.");
   if(!EsDailySnapshotProtectionMath.Matches(s,candidate))return Reject("SnapshotFrozenProtectionMismatch");
   if(config.RiskPolicy.Value!=prepared.Policy.Hash()||prepared.Authority.PortfolioId!=grant.PortfolioId||prepared.Authority.FundId!=grant.FundId||TradeSelectionContracts.KeyText(prepared.Authority.DeploymentKey)!=catalog.DeploymentId.Value||prepared.Financial.AuthorityEpoch!=grant.AuthorityEpoch||prepared.Authority.ValidUntilUtc<valid||prepared.Financial.ValidUntilUtc<valid||prepared.Policy.MarginPerGrossContract<25000m)return Reject("SnapshotPublishedPortfolioPolicyMismatch");
   var authority=prepared.Authority with{EvaluatedAtUtc=atUtc,ValidUntilUtc=valid,AvailableCash=Math.Min(prepared.Authority.AvailableCash,grant.AvailableCash)};
   if(authority.AvailableCash<50000m||authority.RiskCapital<50000m)return Reject("SnapshotAllocationCapitalUnavailable");
   // Reassess only financial arithmetic under the actor owner's installed policy/current authority.
   // The actual immutable strategy decisions/protection are consumed as evidence, never replayed.
   var market=s.Market.Value??throw new InvalidDataException("Missing captured market.");var mid=(Decimal(market.Bid)+Decimal(market.Ask))/2m;
   ImmutableArray<RiskLegInput> legs=[new(candidate.Contract,authority.UnderlyingId,true,false,0,candidate.OrderDirection,50,mid,0,0,0,1,0,0,0)];
   var fee=Decimal(config.CostSettings.Value!.Items.Single(i=>i.Name=="FeePerContract").Value);
   var unit=EsDailyStopRiskModel.CalculateSnapshotStop(legs,candidate.SignedWorst,candidate.OneSideEstimatedCost,fee,prepared.Policy.IncrementalLossReserve,candidate.PlannedLoss,candidate.StressLoss,prepared.Policy.Sizing(),candidate.TrailDistance);
   var candidateHash=EsDailyCanonical.Hash(EsDailyComposedCandidateCodec.Write(candidate),EsDailySnapshotRiskInputCodec.Limits);
   var funding=EmulatorMarginModel.QuoteSnapshot(prepared.Policy,candidateHash,1,grant.AccountAlias,"Emulator",atUtc,valid);
   var sizing=RiskSizingModel.Calculate(unit,prepared.Policy.Sizing(),authority,1,funding,1m);
   return sizing.StrategyUnits==1&&sizing.Requirements is {} requirements?new(true,"PublishedSnapshotPortfolioPolicyApproved",requirements,new(prepared.Policy.ParameterSetId,prepared.Policy.Version,prepared.Policy.Hash(),prepared.SourceEventId,requirements.ContentHash)):Reject(sizing.Reasons.FirstOrDefault()??"SnapshotPortfolioPolicyRejected");
  }catch(Exception e)when(e is ArgumentException or InvalidDataException or InvalidOperationException or System.Text.Json.JsonException or FormatException or OverflowException or KeyNotFoundException or InvalidCastException){return Reject(e is RiskCalculationException risk?risk.ReasonCode:"SnapshotPortfolioRiskInputInvalid");}
 }
}
