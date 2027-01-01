using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Capture;
namespace TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Routing;
/// <summary>Actual routing result and source envelope. A routing exception is not a strategy snapshot or operator decision.</summary>
public sealed record EsDailyRoutingObservation(Guid GroupId,Guid OriginalTriggerId,string Namespace,string EvaluationScopeId,
 string? SourceEpoch,long? SourceOrdinal,long? GeneratedNs,string Contract,EsDailyStrategyRoutingResult Result)
{
 public bool IsVisibleException => Result.Kind is EsDailyRouteKind.Error or EsDailyRouteKind.BlockedNoTrade;
 public static EsDailyRoutingObservation Capture(Guid groupId,EsDailySnapshotCaptureTrigger trigger,EsDailyStrategyRoutingResult result)
  =>new(groupId,trigger.OriginalTriggerId,trigger.Namespace,trigger.EvaluationScopeId,trigger.SourceEpoch,trigger.SourceOrdinal,trigger.GeneratedNs,trigger.InstrumentFacts?.Value?.Contract.Value??"",result);
}
