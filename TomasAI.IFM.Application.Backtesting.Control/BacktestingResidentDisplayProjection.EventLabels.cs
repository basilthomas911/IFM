using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
namespace TomasAI.IFM.Application.Backtesting.Control;
internal static partial class BacktestingResidentDisplayProjection
{
 const string PriceMilestoneKind="ES.Daily.NativePriceMilestone.v1";
 static string EventLabel(BacktestingResidentOutput output,DisplayRow row,string kind,string mode)
 {
  if(kind!=PriceMilestoneKind)return string.IsNullOrEmpty(mode)?"Strategy Event":mode;
  EsDailyCanonicalValue? evidence=null;
  if(output.RuntimeView is{} runtime){foreach(var batch in runtime.Batches)if(batch.Result.Group.Snapshots.Any(s=>s.Identity.SnapshotId.ToString("D")==row.RowId)&&batch.Result.Group.SourceAudit is{} audit&&audit.ExtensionKey==PriceMilestoneKind){evidence=audit.MaterializeValue();break;}}
  else foreach(var batch in output.View?.Batches??[])foreach(var snapshot in batch.Snapshots)if(snapshot.Identity.SnapshotId==row.RowId)snapshot.Extensions.TryGetValue(PriceMilestoneKind,out evidence);
  var expected=row.Strategy switch{"MorningBull"=>"Bull.First25Crossing","MorningBear"=>"Bear.FirstHalfCrossing","AfternoonBullFade"=>"Bull.FirstExtension","AfternoonBearExtension"=>"Bear.FirstExtension",_=>""};
  if(evidence is EsDailyCanonicalValue.Map map&&map.Entries.FirstOrDefault(p=>p.Key=="Milestones").Value is EsDailyCanonicalValue.List milestones&&milestones.Values.OfType<EsDailyCanonicalValue.Map>().Any(m=>m.Entries.Any(p=>p.Key=="Kind"&&p.Value is EsDailyCanonicalValue.String s&&s.Value==expected)))return row.Strategy+"-Entry";
  return "Price Milestone";
 }
}
