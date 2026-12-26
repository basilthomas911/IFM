using System.Collections.Immutable;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
namespace TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
/// <summary>Pure post-decision request preparation, with no grant, account service or financial mutation.</summary>
public sealed class EsDailySnapshotOpeningPreparation:IEsDailySnapshotOpeningPreparation
{
 public bool TryPrepare(EsDailyStrategySnapshot snapshot,ImmutableArray<EsDailyOperatorResult> results,out EsDailySnapshotRiskInputEnvelope? request,out string reason)
 {
  request=null;reason="SnapshotFinancialInputInvalid";
  var candidate=new EsDailySnapshotRiskInputEnvelope(EsDailySnapshotRiskInputCodec.Version,Guid.NewGuid(),snapshot.Identity.EvaluationId,snapshot,results);
  EsDailySnapshotRiskInputCodec.Validate(candidate);
  request=candidate;reason="FrozenSnapshotOpeningIntent";return true;
 }
}
