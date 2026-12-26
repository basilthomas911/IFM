using System.Collections.Immutable;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
namespace TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Financial;
/// <summary>After the five real operator results. Financial receipts remain separate from RiskApproved.</summary>
public interface IEsDailySnapshotPostDecisionHandoff
{
 ValueTask DispatchAsync(EsDailyStrategySnapshot snapshot,ImmutableArray<EsDailyOperatorResult> actualResults,CancellationToken cancellationToken);
}
