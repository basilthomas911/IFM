using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Composition;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Runtime;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.RiskManagement;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.RiskManager.Model;
namespace TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Evaluation;

/// <summary>Public evidence materialization only, after computation or before an actual financial boundary.</summary>
public sealed partial class EsDailyRuntimePayloadMaterializer:IEsDailyRuntimePayloadMaterializer
{
 sealed record SelectionExport(EsDailyRuntimeSelectionGroup Source,EsDailySelectionGroupEvidence Wire);
 readonly ConditionalWeakTable<EsDailyRuntimeWireContext,SelectionExport> selections=new();
 public EsDailyOperatorResult Augment(EsDailyRuntimeDecision runtime,EsDailyOperatorResult wire,EsDailyRuntimeWireContext context)
 {
  wire=wire with{Checks=Checks(runtime.Checks,context)};
  if(runtime.Payload is EsDailyRuntimeSelectionPayload selection){
   var export=selections.GetValue(context,_=>new(selection.Evidence,Selection(selection.Evidence,context)));if(!ReferenceEquals(export.Source,selection.Evidence))throw new InvalidDataException("Foreign selection group at materialization.");
   return wire with{CandidateAssessment=export.Wire.Assessments.Single(p=>p.Identity.StrategyCode==runtime.Snapshot.Strategy),GroupEvidence=export.Wire};
  }
  if(runtime.Payload is EsDailyRuntimeCandidate candidate){
   var selected=context.GetDecision(candidate.SelectionDecision);var value=candidate.Values.ToWire(selected.DecisionId+":composition",wire.SnapshotHash,selected.DecisionId);
   return wire with{Checks=Replace(wire.Checks,EsDailyComposedCandidateCodec.CheckCode,EsDailyComposedCandidateCodec.Write(value),new EsDailyCanonicalValue.String(EsDailyComposedCandidateCodec.Version))};
  }
  if(runtime.Payload is EsDailyRuntimeRiskProposal risk){
   var composed=context.GetDecision(risk.Composition);var riskCandidate=EsDailyComposedCandidateCodec.Read(composed);
   var funding=EmulatorMarginModel.QuoteSnapshot(risk.Policy,EsDailyCanonical.Hash(EsDailyComposedCandidateCodec.Write(riskCandidate),context.Limits),1,risk.AccountAlias,risk.Environment,risk.Funding.ObservedAtUtc,risk.Funding.ValidUntilUtc).Single();
   var sizing=new RiskSizingResult(risk.Sizing.StrategyUnits,risk.Sizing.Requirements is{} requirements?RiskSizingModel.Materialize(requirements):null,funding.Evidence,risk.Sizing.Reasons);
   var proposal=new EsDailySnapshotRiskProposal(EsDailySnapshotRiskProposalCodec.Version,wire.Identity.EvaluationId,wire.SnapshotHash,composed.DecisionId,riskCandidate.CandidateId,EsDailyCapturedRiskAuthorityCodec.Hash(risk.Captured,context.Limits),risk.ConfigurationHash,risk.FundingRecipeId,risk.FundingRecipeHash,risk.RequiredAllocationCapital,risk.Unit,sizing,funding,risk.Environment,risk.AccountAlias,false);
   return wire with{Checks=Replace(wire.Checks,EsDailySnapshotRiskProposalCodec.CheckCode,EsDailySnapshotRiskProposalCodec.Write(proposal),new EsDailyCanonicalValue.String(EsDailySnapshotRiskProposalCodec.Version))};
  }
  if(runtime.Payload is not null)throw new InvalidDataException("Unknown typed decision payload.");return wire;
 }
}

