using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
namespace TomasAI.IFM.Application.Backtesting.Research.Runner;
/// <summary>Health is reduced from actual shared-operator outputs; a technical stop cannot become an explained No Trade.</summary>
public sealed class ResearchActualHealthAccumulator
{
 long groups,snapshots,decisions,technical,missing;bool financial;
 public void Record(ResearchWorkflowGroupOutcome group){groups++;snapshots+=group.Actual.Snapshots.Length;decisions+=group.Actual.Decisions.Length;missing+=Math.Max(0,20-group.Actual.Decisions.Select(d=>(d.Identity.StrategyCode,d.Operator)).Distinct().Count());financial|=group.Actual.FinancialActionsPerformed||group.BrokerHandoffAvailable;technical+=group.Actual.Decisions.LongCount(d=>d.ExecutionStatus!=EsDailyExecutionStatus.Evaluated||d.IncidentCategory is not null||d.BusinessDecision is null or EsDailyBusinessDecision.InputUnavailable or EsDailyBusinessDecision.ConfigurationUnavailable or EsDailyBusinessDecision.NoDecision);}
 public ResearchActualCorpusHealth Capture()=>new(groups,snapshots,decisions,technical,missing,financial);
}
