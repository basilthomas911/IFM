using System.Collections.Immutable;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Composition;
namespace TomasAI.IFM.Application.Backtesting.Research.Runner;
public sealed record ResearchPreparedOpportunity(EsDailyStrategySnapshot Snapshot,EsDailyOperatorResult Selection,EsDailyOperatorResult Composition,EsDailyOperatorResult Risk,EsDailySelectedNativeEntry Entry,EsDailyComposedSnapshotCandidate Instruction);
public sealed record ResearchWorkflowGroupOutcome(HistoricalSnapshotGroupResult Actual,ImmutableArray<ResearchPreparedOpportunity> Prepared,bool ResearchSimulationOnly=true,bool BrokerHandoffAvailable=false);
/// <summary>Eligibility is evaluated only by the unchanged shared workflow. Outputs are instructions, never orders or authority.</summary>
public sealed class HistoricalResearchWorkflowRunner:IDisposable
{
 readonly HistoricalSnapshotWorkflowEvaluator actual;
 public HistoricalResearchWorkflowRunner(EsDailyCanonicalLimits limits,TimeProvider physicalClock,TimeSpan budget,int groups,int claims)=>actual=new(limits,physicalClock,budget,groups,claims);
 public async Task<ResearchWorkflowGroupOutcome> EvaluateAsync(IReadOnlyList<EvaluateEsDailyStrategySnapshotCommand> commands,CancellationToken token=default){var result=await actual.EvaluateGroupAsync(commands,token).ConfigureAwait(false);return new(result,ReadPrepared(result));}
 public static ImmutableArray<ResearchPreparedOpportunity> ReadPrepared(HistoricalSnapshotGroupResult result)
 {
  if(result.FinancialActionsPerformed||result.ObservedMarketAndFinancialParityQualified||result.Route!=ResearchSnapshotRoutes.SnapshotWorkflowResearchComparison||result.Snapshots.Length!=4||result.Decisions.Length!=20)throw new InvalidDataException("RESEARCH.SHARED_FOUR_TARGET_TWENTY_DECISIONS_REQUIRED");
  var prepared=ImmutableArray.CreateBuilder<ResearchPreparedOpportunity>();
  foreach(var snapshot in result.Snapshots){var stages=result.Decisions.Where(d=>d.Identity==snapshot.Identity&&d.SnapshotHash==snapshot.SnapshotHash).ToArray();if(stages.Length!=5||!stages.Select(d=>d.Operator).Order().SequenceEqual(Enum.GetValues<EsDailyOperator>().Order()))throw new InvalidDataException("RESEARCH.ACTUAL_FIVE_OPERATOR_RESULTS_REQUIRED");
   var risk=stages.Single(d=>d.Operator==EsDailyOperator.RiskManagement);if(risk.ExecutionStatus!=EsDailyExecutionStatus.Evaluated||risk.BusinessDecision!=EsDailyBusinessDecision.RiskApproved)continue;
   var selection=stages.Single(d=>d.Operator==EsDailyOperator.TradeSelection);var composition=stages.Single(d=>d.Operator==EsDailyOperator.OrderComposition);if(selection.BusinessDecision!=EsDailyBusinessDecision.Selected||composition.BusinessDecision!=EsDailyBusinessDecision.Composed||stages.Any(d=>d.ExecutionStatus!=EsDailyExecutionStatus.Evaluated))throw new InvalidDataException("RESEARCH.INCONSISTENT_ACTUAL_PREPARED_CHAIN");
   var entry=EsDailySelectedNativeEntryCodec.Read(selection);var instruction=EsDailyComposedCandidateCodec.Read(composition);if(entry.SnapshotHash!=snapshot.SnapshotHash||instruction.SnapshotHash!=snapshot.SnapshotHash||instruction.SelectionDecisionId!=selection.DecisionId||instruction.Contract!=snapshot.InstrumentSession.Value?.Contract.Value||instruction.MaximumUnits!=1)throw new InvalidDataException("RESEARCH.INSTRUCTION_ACTUAL_SNAPSHOT_LINK_REQUIRED");prepared.Add(new(snapshot,selection,composition,risk,entry,instruction));}
  return prepared.ToImmutable();
 }
 public void Dispose()=>actual.Dispose();
}
