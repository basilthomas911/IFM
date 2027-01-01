using TomasAI.IFM.Application.Backtesting.CaseSupervision;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.ViewModels;
namespace TomasAI.IFM.Application.Backtesting.RunHost.Charts;
/// <summary>Preserves the normal sealed reader and its publication acknowledgement. This adapter never filters or fabricates chart data.</summary>
public sealed class W10BoundedChartProjectionReader(IBacktestingChartProjectionReader inner,AttemptSupervisor owner):IBacktestingChartProjectionReader
{
 public void Reset()=>inner.Reset();
 public void ConfirmPublished(BacktestingChartProjectionBatch batch)=>inner.ConfirmPublished(batch);
 public async Task<BacktestingChartProjectionBatch> ReadAsync(BacktestingChartReadContext context,CommittedMarketChartCursor? after,int limit,CancellationToken token)
 {
  owner.RequireAdmission();if(limit<1||limit>Math.Min(2048,owner.Profile.PageItems)){owner.FailResource("SUPERVISION.CHART_SOURCE_PAGE");throw new SupervisionException("SUPERVISION.CHART_SOURCE_PAGE");}
  using var linked=CancellationTokenSource.CreateLinkedTokenSource(token,owner.AdmissionToken);
  var batch=await inner.ReadAsync(context,after,limit,linked.Token).ConfigureAwait(false);
  if(batch.Points.Length>owner.Profile.Chart.TotalPoints){owner.FailResource("SUPERVISION.CHART_BATCH_POINTS");throw new SupervisionException("SUPERVISION.CHART_BATCH_POINTS");}
  _=W10BoundedJson.Serialize(new{batch.Outlook,batch.Calendar,batch.Financial,batch.NoCoverage,batch.BollingerHistory},owner.Profile.Chart.MetadataBytes,owner,"SUPERVISION.CHART_METADATA_BYTES");
  return batch;
 }
}
