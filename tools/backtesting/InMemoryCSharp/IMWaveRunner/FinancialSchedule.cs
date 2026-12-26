using System.Collections.Immutable;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.Backtesting.Research.Runner;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.ViewModels;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Capture;

namespace Ifm.InMemoryCSharp;

/// <summary>Data-only schedule. Source bytes are already loaded. Actual native commits and finance remain owned by the financial host.</summary>
public static class FinancialSchedule
{
 static readonly EsDailyCanonicalLimits Limits=new(128,1024*1024,100000);
 public static ImmutableArray<FinancialPreparedWaveItem> Prepare(PreparedWave prepared,FinancialPreparedWaveScope scope)
 {
  if(scope.RunId==Guid.Empty||scope.NativeTradeEpoch==Guid.Empty||scope.Contract!=prepared.Contract||scope.Session!=prepared.Day||string.IsNullOrWhiteSpace(scope.Namespace)||string.IsNullOrWhiteSpace(scope.EvaluationScopeId))
   throw new InvalidDataException("IM.FINANCIAL_SCHEDULE.EXACT_SCOPE_REQUIRED");
  var native=new HistoricalNativeSnapshotAdapter(new(scope.RunId,prepared.Day,prepared.Contract,"RawWithInitialBarCalibration.v1"),
   new(){CaptureOnly=true,SourceEpoch=scope.NativeTradeEpoch,RthOpenUtc=Utc(prepared.RthOpenNs),FlattenUtc=Utc(prepared.FlattenNs),SourceResolution="RawTrades.v1"},Limits,32);
  var reader=new WaveRunner.PreparedSourceViewReader(prepared,native,scope.EvaluationScopeId);
  var result=ImmutableArray.CreateBuilder<FinancialPreparedWaveItem>();long tradeOrdinal=0;
  foreach(var row in prepared.Source)
  {
   if(row.Action!="T")continue;tradeOrdinal++;var ready=prepared.PublishedIndicatorsNs<=row.EventNs;
   native.Observe(new(tradeOrdinal,row.EventNs,row.TradePrice,row.Size,new(){Atr14=prepared.Atr[row.Ordinal],Ema20=ready?prepared.Ema20:0,Ema50=ready?prepared.Ema50:0,Ema200=ready?prepared.Ema200:0,
     BarEndNs=ready?prepared.BarEndNs:0,PublishedNs=ready?prepared.PublishedIndicatorsNs:row.EventNs}){OriginalSourceOrdinal=tradeOrdinal},
    new("SyntheticControlled.PreparedAvailability.v1","1",prepared.Context.SourceSha256,prepared.Context.SourceSha256,row.ReceiveNs),new(ready,ready,ready,true));
   if(row.EventNs<prepared.OpeningNs)continue;
   var current=native.CurrentSourceUpdate;
   var milestone=EsDailyNativeMilestonePublication.Extract(current.Facts,current.OriginalPrefixComplete,current.BullSignal is not null||current.BearSignal is not null);
   void Add(string source,FuturesItiSignalV2ReadModel? signal,EsDailyNativeMilestoneObservation? price)
   {
    var id=new Guid(SHA256.HashData(Encoding.UTF8.GetBytes(scope.RunId.ToString("N")+"/"+source+"/"+row.Ordinal.ToString(CultureInfo.InvariantCulture))).AsSpan(0,16));
    var trigger=new EsDailySnapshotCaptureTrigger(scope.Namespace,scope.EvaluationScopeId,id,scope.NativeTradeEpoch.ToString("D"),tradeOrdinal,row.EventNs,row.ReceiveNs,row.ReceiveNs,row.ReceiveNs,
     PublicationKind:price?.SourceKind??"SyntheticControlled.ExistingAsymmetricIti.v1",PayloadSha256:row.Hash,PublicationId:price?.TechnicalIdentity,
     TriggerFacts:EsDailyField<EsDailyTrigger>.Present(new(){Price=EsDailyField<EsDailyNumber>.Present(new(EsDailyNumericType.Decimal,"points","OriginalControlledSource",ExactText:row.TradePrice.ToString(CultureInfo.InvariantCulture))),
      Size=EsDailySnapshotCapture.Number(row.Size,"contracts"),Mode=signal is null?new():EsDailyField<string>.Present(signal.IntrinsicTimeMode.ToString()),Trend=signal is null?new():EsDailyField<string>.Present(signal.IntrinsicTimeTrend.ToString())}),
     InstrumentFacts:prepared.InstrumentAt(row.Ordinal,row.ReceiveNs),SignalCreatedNs:row.ReceiveNs,OriginalCreatedOnNs:row.EventNs,GeneratedNs:row.ReceiveNs,ClockDomain:"UTC");
    reader.Set(row.EventNs,row.ReceiveNs,tradeOrdinal,row.Hash,price);
    var view=reader.Read(trigger)??throw new InvalidDataException("IM.FINANCIAL_SCHEDULE.EXACT_SOURCE_VIEW_REQUIRED");
    result.Add(new(row.Ordinal,trigger,view,[]));
   }
   if(current.BullSignal is not null)Add("Bull",current.BullSignal,null);
   if(current.BearSignal is not null)Add("Bear",current.BearSignal,null);
   if(milestone is{CoveredByActualIti:false})Add("Milestone",null,milestone);
  }
  if(native.LegacyEntryDecisions!=0||result.Count==0||result.Count>4096)throw new InvalidDataException("IM.FINANCIAL_SCHEDULE.FINITE_FACT_ONLY_WAVE_REQUIRED");
  if(result[0].OriginalRawOrdinal<=scope.LastPreparedRawOrdinal)throw new InvalidDataException("IM.FINANCIAL_SCHEDULE.OPENING_ALREADY_PASSED_BEFORE_ENTRY_ADMISSION");
  return result.ToImmutable();
 }
 static DateTime Utc(long ns)=>DateTime.UnixEpoch.AddTicks(ns/100);
}
