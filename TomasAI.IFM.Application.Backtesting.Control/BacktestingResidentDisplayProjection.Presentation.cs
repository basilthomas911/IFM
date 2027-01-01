using TomasAI.IFM.Domain.MarketData.Analytics.Shared.FuturesBbSignal;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.ViewModels;
namespace TomasAI.IFM.Application.Backtesting.Control;
internal static partial class BacktestingResidentDisplayProjection
{
 // Cold read projection only: bounded prepared publications are selected by the consumed replay fence.
 internal static (MarketOutlookReadModel? Outlook,FuturesBbSignalReadModel[] Bollinger) PresentationAt(
  BacktestingPreparedPresentationHistory? source,long? through,DateOnly date)
 {
  if(source is null||through is not{} end)return(null,[]);
  var outlook=source.Outlook.LastOrDefault(x=>x.AvailableNs<=end&&x.Value.ValueDate==date)?.Value;
  var bands=source.Bollinger.Where(x=>x.AvailableNs<=end&&x.Value.Metadata.ValueDate<=date)
   .GroupBy(x=>x.Value.Metadata.ValueDate).Select(g=>g.Last().Value).OrderBy(x=>x.Metadata.ValueDate).TakeLast(40).ToArray();
  return(outlook,bands);
 }
}
public static partial class BacktestingPreparedConfigurationValidation
{
 static void PresentationHistory(BacktestingPreparedSessionPayload payload)
 {
  if(payload.PresentationHistory is not{} source)return;
  Require(source.Provenance.SourceSha256 is{Length:64}&&!string.IsNullOrWhiteSpace(source.Provenance.SourceId)&&
   !string.IsNullOrWhiteSpace(source.Provenance.ProducerVersion)&&!source.Outlook.IsDefault&&!source.Bollinger.IsDefault&&
   source.Outlook.Length<=4096&&source.Bollinger.Length<=8192,"PRESENTATION_SOURCE_PROVENANCE");
  long previous=0;
  foreach(var item in source.Outlook)
  {
   var value=item.Value;
   Require(value is not null&&item.AvailableNs>0&&item.AvailableNs>=previous&&value.ValueDate==payload.SessionDate&&
    payload.Instruments.Any(i=>i.Contract==value.ContractId)&&value.MarketDataAsOfUtc.Kind==DateTimeKind.Utc&&
    value.UpdatedAtUtc.Kind==DateTimeKind.Utc&&value.MarketDataAsOfUtc<=value.UpdatedAtUtc&&
    value.UpdatedAtUtc.Ticks-DateTime.UnixEpoch.Ticks<=item.AvailableNs/100,"PRESENTATION_OUTLOOK_CAUSAL_ORDER");
   previous=item.AvailableNs;
  }
  previous=0;
  foreach(var item in source.Bollinger)
  {
   var value=item.Value;
   Require(value is not null&&item.AvailableNs>0&&item.AvailableNs>=previous&&value.Price>0&&
    value.Metadata.ValueDate!=default&&value.Metadata.ValueDate<=payload.SessionDate&&
    value.Metadata.CalculatedAtUtc>=value.Metadata.MarketDataAsOfUtc&&
    value.Metadata.CalculatedAtUtc.UtcTicks-DateTime.UnixEpoch.Ticks<=item.AvailableNs/100,
    "PRESENTATION_BOLLINGER_CAUSAL_ORDER");
   previous=item.AvailableNs;
  }
 }
}
