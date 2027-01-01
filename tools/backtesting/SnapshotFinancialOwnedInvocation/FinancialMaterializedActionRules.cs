using System.Collections.Immutable;
using System.Text.Json.Serialization;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
namespace Ifm.SnapshotFinancialOwnedInvocation;
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record FinancialMaterializedAction(Guid ActionId,long OriginalRawOrdinal,long SourceAvailableNs,int ActionSequence,string GroupId,string TriggerKind);
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record FinancialMaterializedActionTape(int Version,string Contract,string Classification,FinancialOwnedSubject Subject,WorkerPinnedFile SnapshotCase,WorkerPinnedFile OriginalRawSource,ImmutableArray<FinancialMaterializedAction> Actions);
public static class FinancialMaterializedActionRules
{
 public static void Require(FinancialMaterializedActionTape authored,FinancialMaterializedActionTape actual,FinancialMaterializedCaseDescriptor descriptor,ImmutableArray<EsDailyStrategySnapshot> before,ImmutableArray<EsDailyStrategySnapshot> after)
 {
  if(authored.Version!=1||actual.Version!=authored.Version||authored.Contract!="FinancialSnapshotActionTape.v1"||actual.Contract!=authored.Contract||actual.Classification!=authored.Classification||actual.Subject!=descriptor.Subject||authored.Subject!=descriptor.Subject||authored.SnapshotCase!=descriptor.OriginalTemplateCase||actual.SnapshotCase!=descriptor.OriginalTemplateCase||actual.OriginalRawSource!=authored.OriginalRawSource||authored.Actions.IsDefaultOrEmpty||actual.Actions.IsDefaultOrEmpty||authored.Actions.Length!=actual.Actions.Length)throw new InvalidDataException("FINANCIAL.MATERIALIZED.EXACT_AUTHORED_ACTION_TAPE_REQUIRED");
  var groupMap=new Dictionary<string,string>(StringComparer.Ordinal);foreach(var map in descriptor.EvaluationMap){var b=before.Single(x=>x.Identity.EvaluationId==map.TemplateEvaluationId);var a=after.Single(x=>x.Identity.EvaluationId==map.MaterializedEvaluationId);if(groupMap.TryGetValue(b.Identity.GroupId,out var g)&&g!=a.Identity.GroupId)throw new InvalidDataException("FINANCIAL.MATERIALIZED.GROUP_BIJECTION_REQUIRED");groupMap[b.Identity.GroupId]=a.Identity.GroupId;}
  if(groupMap.Values.Distinct(StringComparer.Ordinal).Count()!=groupMap.Count||authored.Actions.Select(x=>x.ActionId).Distinct().Count()!=authored.Actions.Length||authored.Actions.Select(x=>x.GroupId).ToHashSet(StringComparer.Ordinal).Count!=groupMap.Count)throw new InvalidDataException("FINANCIAL.MATERIALIZED.EXACT_ACTION_GROUP_ROSTER_REQUIRED");
  for(var i=0;i<authored.Actions.Length;i++){var b=authored.Actions[i];var a=actual.Actions[i];if(b.ActionId==Guid.Empty||b.OriginalRawOrdinal<1||b.SourceAvailableNs<1||b.TriggerKind!="ExplicitSnapshotCaseAction"||!groupMap.TryGetValue(b.GroupId,out var g)||a!=b with{GroupId=g})throw new InvalidDataException("FINANCIAL.MATERIALIZED.ACTION_ID_ORDER_COORDINATE_OR_TIME_CHANGED");}
 }
}

