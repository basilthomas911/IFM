using System.Text.Json;
using System.Text.Json.Serialization;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Capture;
namespace Ifm.SnapshotFinancialOwnedInvocation;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record FinancialActualFinancialExport(int Version,string Contract,FinancialOwnedSubject Subject,Guid ActionId,
 long OriginalKnowledgeCutNs,long LogicalUtcKnowledgeCutNs,string Publisher,EsDailySnapshotAuxiliaryPublication? Publication);

/// <summary>Reconstruct the only accepted post-ACK financial overlay with the normal auxiliary capture algorithm.</summary>
public static class FinancialActualFinancialExportRules
{
 public const string PublisherType="TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets.EsDailySnapshotFinancialOwner";
 public const string OwnedPublisherType="Ifm.SnapshotFinancialNormalRoot.FinancialOwnedStandingGrantProjection";
 public const string AuthorityKey="ES.Daily.CapturedRiskSizingAuthority.v1";
 public static EsDailyStrategySnapshot Apply(EsDailyStrategySnapshot template,FinancialActualActionOriginReceipt origin,
  FinancialActualFinancialExport export,EsDailyCanonicalLimits limits)
 {
  var publication=export.Publication;var raw=origin.ActualAvailableNs;
  var logical=checked((ReplayInputMerge.ClockInstant(raw).UtcTicks-DateTime.UnixEpoch.Ticks)*100);
  if(export.Version!=1||export.Contract!="FinancialActualFinancialExport.v1"||export.Subject!=origin.Subject||export.ActionId!=origin.ActionId||export.OriginalKnowledgeCutNs!=raw||export.LogicalUtcKnowledgeCutNs!=logical||!(export.Publisher.StartsWith(PublisherType+",",StringComparison.Ordinal)||export.Publisher.StartsWith(OwnedPublisherType+", SnapshotFinancialNormalRoot,",StringComparison.Ordinal))||(publication is not null&&(publication.Namespace!=template.Identity.Namespace||publication.EvaluationScopeId!=template.Identity.EvaluationScopeId||publication.Contract!=origin.Subject.Contract||publication.AvailableNs!=logical||publication.EffectiveFromNs>logical||publication.Targets.Count!=4||!publication.Targets.Keys.ToHashSet().SetEquals(Enum.GetValues<EsDailyStrategyCode>()))))throw new InvalidDataException("FINANCIAL.ACTION.EXACT_ACTUAL_PUBLISHER_AND_TIM03_CUT_REQUIRED");
  foreach(var target in publication?.Targets.Values??[])
   if(target.InstrumentSession is not null||target.Configuration is not null||target.Catalog is not null||target.Preparation is not null||target.MorningBullGuard is not null||target.History is not null||target.Market is not null||target.Extensions.Count!=1||!target.Extensions.ContainsKey(AuthorityKey))throw new InvalidDataException("FINANCIAL.ACTION.FINANCIAL_PUBLISHER_AUTHORITY_ONLY");
  var before=FinancialActualOriginRules.BindOriginFields(template,origin);
  if(before.ObservationCut.Value is not{} cut)throw new InvalidDataException("FINANCIAL.ACTION.LOGICAL_KNOWLEDGE_FIELD_REQUIRED");
  var originalKnowledge=cut.KnowledgeCutNs.Value;
  if(originalKnowledge?.ExactText!=raw.ToString(System.Globalization.CultureInfo.InvariantCulture))throw new InvalidDataException("FINANCIAL.ACTION.AUTHORED_KNOWLEDGE_CUT_MUST_MATCH_ACTUAL_ACK");
  var mapped=originalKnowledge with{ExactText=logical.ToString(System.Globalization.CultureInfo.InvariantCulture),BitsHex=null};
  before=before with{ObservationCut=before.ObservationCut with{Value=cut with{KnowledgeCutNs=cut.KnowledgeCutNs with{Value=mapped}}}};
  var trigger=new EsDailySnapshotCaptureTrigger(before.Identity.Namespace,before.Identity.EvaluationScopeId,before.Identity.OriginalTriggerId,
   EventNs:origin.EventNs??raw,KnowledgeCutNs:logical,InstrumentFacts:before.InstrumentSession);
  var actual=publication is null?before with{FinancialObservation=new(){Status=EsDailyFieldStatus.NotCaptured,Reason="Actual financial publisher has no publication at the captured cut."},Extensions=before.Extensions.SetItem(AuthorityKey,new EsDailyCanonicalValue.Null())}:EsDailySnapshotAuxiliaryCapture.Apply(before,trigger,[publication]);
  return actual with{SnapshotHash=EsDailyCanonical.Hash(EsDailyCanonical.SnapshotValue(actual),limits)};
 }
 public static void Require(EsDailyStrategySnapshot before,EsDailyStrategySnapshot after,FinancialActualActionOriginReceipt origin,FinancialActualFinancialExport export,EsDailyCanonicalLimits limits)
 {
  var expected=Apply(before,origin,export,limits);
  if(!JsonElement.DeepEquals(JsonSerializer.SerializeToElement(expected,EsDailySnapshotJson.CreateOptions()),JsonSerializer.SerializeToElement(after,EsDailySnapshotJson.CreateOptions())))throw new InvalidDataException("FINANCIAL.ACTION.UNLISTED_ACTUAL_FINANCIAL_OVERLAY_CHANGE");
 }
}
