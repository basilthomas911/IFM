using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.ViewModels;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using System.Collections.Immutable;
using TomasAI.IFM.Domain.MarketData.Analytics.FuturesItiSignal.Command.Model;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Capture;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Session;
namespace TomasAI.IFM.Application.Backtesting.Research.Runner;
public static class ResearchSnapshotRoutes
{
 public const string LegacyResearchCompatibility="LegacyResearchCompatibility";
 public const string SnapshotWorkflowResearchComparison="SnapshotWorkflowResearchComparison";
}
/// <summary>Independent explicit model, never an observed ITI publication receipt.</summary>
public sealed record HistoricalNativeAvailability(string ModelId,string ModelVersion,string ModelSha256,string SourceSha256,long AvailableNs);
public sealed record HistoricalObservedPrice(long OriginalRow,long EventNs,decimal Price);
public sealed record HistoricalNativeSourceUpdate(EsDailyRetainedSourceFacts Facts,FuturesItiSignalV2ReadModel? BullSignal,FuturesItiSignalV2ReadModel? BearSignal,bool SessionCompleted,EsDailyPriceVolumeState? PriceVolume,bool OriginalPrefixComplete);
public sealed record HistoricalIndicatorPresence(bool Ema20,bool Ema50,bool Ema200,bool Atr14);
/// <summary>Preserved Raw12 ordering/quarterticks. No invented volume, quote, receipt or native ID.</summary>
public static class LegacyRaw12PriceReader
{
 public static IEnumerable<HistoricalObservedPrice> Read(Stream source)
 {
  using var reader=new BinaryReader(source,System.Text.Encoding.UTF8,true);long row=0,last=0;
  while(source.Position<source.Length){if(source.Length-source.Position<12)throw new InvalidDataException("RESEARCH.RAW12.PARTIAL_RECORD");var ns=reader.ReadInt64();var quarters=reader.ReadInt32();if(ns<=0||ns<last||quarters<=0)throw new InvalidDataException("RESEARCH.RAW12.ORDER_OR_PRICE");last=ns;yield return new(++row,ns,quarters/4m);}
 }
}
/// <summary>Normal native source calculation with CaptureOnly; no old entry eligibility or expected-outcome input.</summary>
public sealed class HistoricalNativeSnapshotAdapter
{
 readonly EsDailySourceFactStore retained;readonly EsDailyCausalNativeBootstrapGate nativeBootstrap=new(new EsDailyOriginalAsymmetricDetector());readonly EsDailyCanonicalLimits limits;
 sealed record NumericView(HistoricalIndicatorPresence Current,HistoricalIndicatorPresence? Bull,HistoricalIndicatorPresence? Bear);
 readonly Dictionary<long,HistoricalNativeAvailability> models=[];readonly Dictionary<long,bool> prefixes=[];readonly Dictionary<long,NumericView> numeric=[];readonly Queue<long> modelOrder=[];readonly int capacity;
 HistoricalIndicatorPresence? bullPresence,bearPresence;NumericView? numericView;
 HistoricalNativeSourceUpdate? lastUpdate;public HistoricalNativeSourceUpdate CurrentSourceUpdate=>lastUpdate??throw new InvalidOperationException("RESEARCH.SOURCE.OBSERVATION_REQUIRED");
 EsDailySessionDefinition state;long lastOriginalOrdinal;bool sourcePrefixComplete=true;
 public HistoricalNativeSnapshotAdapter(EsDailySessionEntityId id,EsDailySessionActivation activation,EsDailyCanonicalLimits limits,int retainedViews):this(id,activation,limits,retainedViews,null){}
 public HistoricalNativeSnapshotAdapter(EsDailySessionEntityId id,EsDailySessionActivation activation,EsDailyCanonicalLimits limits,int retainedViews,EsDailyHistoricalNativeSourceSeed? sourceSeed)
 {
  if(id.ScopeId==Guid.Empty||id.Date==default||id.Contract is not{Length:10}||!id.Contract.StartsWith("ES",StringComparison.Ordinal)||activation.SourceEpoch==Guid.Empty||retainedViews<1)throw new ArgumentException("Explicit historical source/session identity and retention required.");
  this.limits=limits;capacity=retainedViews;retained=new(retainedViews);state=new(){Id=id,Activation=activation with{CaptureOnly=true}};
  if(sourceSeed is not null)RestoreSourceSeed(sourceSeed);
 }
 /// <summary>Cold explicit preparation boundary; never contains strategy or financial decisions.</summary>
 public EsDailyHistoricalNativeSourceSeed ExportSourceSeed()
 {
  if(!state.Activation.CaptureOnly||state.LastOrdinal<1||state.Completed||state.Decisions.Length!=0||state.CapacityDecisionId is not null||state.Settlements.Length!=0)throw new InvalidOperationException("RESEARCH.SOURCE.SEED_CAPTURE_ONLY_REQUIRED");
  static EsDailySourceIndicatorPresence? Presence(HistoricalIndicatorPresence? p)=>p is null?null:new(p.Ema20,p.Ema50,p.Ema200,p.Atr14);
  return new(){SessionDate=state.Id.Date,Contract=state.Id.Contract,RthOpenUtc=state.Activation.RthOpenUtc,FlattenUtc=state.Activation.FlattenUtc,LastSessionOrdinal=state.LastOrdinal,LastOriginalSourceOrdinal=lastOriginalOrdinal,LastEventNs=state.LastEventNs,LastPrice=state.LastPrice,BullNative=state.BullNative,BearNative=state.BearNative,BullWave=state.BullWave,BearWave=state.BearWave,HasPrecedingDownDc=state.HasPrecedingDownDc,DownDcPathLow=state.DownDcPathLow,VariationFromDownLow=state.VariationFromDownLow,RthFirstPrice=state.RthFirstPrice,RthPriceVolume=state.RthPriceVolume,RthVolume=state.RthVolume,PressureFirstSourceEndNs=state.PressureBars?.FirstSourceEndNs,PressureBars=state.PressureBars?.Bars.ToImmutableArray()??[],UnfinishedSecondNs=state.UnfinishedSecondNs,UnfinishedSecondClose=state.UnfinishedSecondClose,UnfinishedSecondVolume=state.UnfinishedSecondVolume,SourcePrefixComplete=sourcePrefixComplete,SourceInputsIncomplete=state.SourceInputsIncomplete,BullPresence=Presence(bullPresence),BearPresence=Presence(bearPresence)};
 }
 void RestoreSourceSeed(EsDailyHistoricalNativeSourceSeed seed)
 {
  if(seed.Version!=1||seed.SessionDate!=state.Id.Date||seed.Contract!=state.Id.Contract||seed.RthOpenUtc!=state.Activation.RthOpenUtc||seed.FlattenUtc!=state.Activation.FlattenUtc||seed.LastSessionOrdinal<1||seed.LastOriginalSourceOrdinal<seed.LastSessionOrdinal||seed.LastEventNs<=0||seed.LastPrice<=0||seed.LastPrice%.25m!=0||DateTime.UnixEpoch.AddTicks(seed.LastEventNs/100)>=state.Activation.FlattenUtc||seed.PressureBars.IsDefault||(seed.PressureFirstSourceEndNs is null)!=seed.PressureBars.IsEmpty)throw new InvalidDataException("RESEARCH.SOURCE.SEED_BINDING_INVALID");
  foreach(var signal in new[]{seed.BullNative,seed.BearNative})if(signal is not null&&(signal.TradeState!=IntrinsicTimeTradeState.Ready||signal.ContractId!=seed.Contract||signal.ValueDate!=seed.SessionDate||signal.TimePeriod!=TimeFrameType.Daily||signal.IntrinsicTime>DateTime.UnixEpoch.AddTicks(seed.LastEventNs/100)))throw new InvalidDataException("RESEARCH.SOURCE.SEED_NATIVE_STATE_INVALID");
  static HistoricalIndicatorPresence? Presence(EsDailySourceIndicatorPresence? p)=>p is null?null:new(p.Ema20,p.Ema50,p.Ema200,p.Atr14);
  state=state with{LastOrdinal=seed.LastSessionOrdinal,LastEventNs=seed.LastEventNs,LastPrice=seed.LastPrice,BullNative=seed.BullNative,BearNative=seed.BearNative,BullWave=seed.BullWave,BearWave=seed.BearWave,HasPrecedingDownDc=seed.HasPrecedingDownDc,DownDcPathLow=seed.DownDcPathLow,VariationFromDownLow=seed.VariationFromDownLow,RthFirstPrice=seed.RthFirstPrice,RthPriceVolume=seed.RthPriceVolume,RthVolume=seed.RthVolume,PressureBars=seed.PressureFirstSourceEndNs is{} first?new(first,seed.PressureBars.ToArray()):null,UnfinishedSecondNs=seed.UnfinishedSecondNs,UnfinishedSecondClose=seed.UnfinishedSecondClose,UnfinishedSecondVolume=seed.UnfinishedSecondVolume,SourceInputsIncomplete=seed.SourceInputsIncomplete};
  lastOriginalOrdinal=seed.LastOriginalSourceOrdinal;sourcePrefixComplete=seed.SourcePrefixComplete;bullPresence=Presence(seed.BullPresence);bearPresence=Presence(seed.BearPresence);
 }
 public long LastSessionOrdinal=>state.LastOrdinal;
 public long LastOriginalSourceOrdinal=>lastOriginalOrdinal;
 public int LegacyEntryDecisions=>state.Decisions.Length;
 public void Observe(EsDailySourceFrame original,HistoricalNativeAvailability? availability,HistoricalIndicatorPresence? numericPresence=null)
 {
  if(original.OriginalSourceOrdinal is not>0||original.OriginalSourceOrdinal<=lastOriginalOrdinal)throw new InvalidDataException("RESEARCH.ORIGINAL_SOURCE_ORDINAL_REQUIRED");
  if(availability is not null&&(string.IsNullOrWhiteSpace(availability.ModelId)||string.IsNullOrWhiteSpace(availability.ModelVersion)||!Hash(availability.ModelSha256)||!Hash(availability.SourceSha256)||availability.AvailableNs<original.EventNs))throw new InvalidDataException("RESEARCH.EXPLICIT_AVAILABILITY_MODEL_REQUIRED");
  var gap=original.OriginalSourceOrdinal!=lastOriginalOrdinal+1;
  var complete=sourcePrefixComplete&&!gap&&!(lastOriginalOrdinal==0&&DateTime.UnixEpoch.AddTicks(original.EventNs/100)>state.Activation.RthOpenUtc);
  var before=gap?state with{BullNative=null,BearNative=null,BullWave=null,BearWave=null,HasPrecedingDownDc=false,RthFirstPrice=null,RthPriceVolume=0,RthVolume=0,PressureBars=null,UnfinishedSecondNs=0,UnfinishedSecondClose=0,UnfinishedSecondVolume=0,SourceInputsIncomplete=true}:state;
  var frame=original.Indicators is null?original with{Indicators=new()}:original;
  var supplied=numericPresence??new HistoricalIndicatorPresence(original.Indicators is not null,original.Indicators is not null,original.Indicators is not null,original.Indicators is not null);
  var indicator=frame.Indicators;
  if(!supplied.Ema20&&BitConverter.DoubleToUInt64Bits(indicator.Ema20)!=0||!supplied.Ema50&&BitConverter.DoubleToUInt64Bits(indicator.Ema50)!=0||!supplied.Ema200&&BitConverter.DoubleToUInt64Bits(indicator.Ema200)!=0||!supplied.Atr14&&BitConverter.DoubleToUInt64Bits(indicator.Atr14)!=0)
   frame=frame with{Indicators=indicator with{Ema20=supplied.Ema20?indicator.Ema20:0,Ema50=supplied.Ema50?indicator.Ema50:0,Ema200=supplied.Ema200?indicator.Ema200:0,Atr14=supplied.Atr14?indicator.Atr14:0}};
  var next=EsDailySessionCalculation.ObserveFacts(before,frame,nativeBootstrap.At(supplied.Atr14&&frame.Indicators.Atr14>0&&frame.Indicators.PublishedNs>0&&frame.Indicators.PublishedNs<=frame.EventNs));
  if(next.HistoricalWaves.Length!=0||next.MorningRows.Length!=0||next.Operations.Length!=0)next=next with{HistoricalWaves=[],MorningRows=[],Operations=[]};
  if(!complete&&next.BullWave is{GuardInput:not null} unqualified)next=next with{BullWave=unqualified with{GuardInput=null}};
  if(gap)next=next with{BullWave=next.BullWave is {} bull?bull with{SourceFactsCompleteSinceDc=false}:null,BearWave=next.BearWave is {} bear?bear with{SourceFactsCompleteSinceDc=false}:null};
  if(next.Decisions.Length!=0)throw new InvalidDataException("RESEARCH.LEGACY_ELIGIBILITY_MUST_NOT_RUN");
  retained.Record(next.Activation.SourceEpoch,frame,next.BullWave,next.BearWave,before.BullWave,before.BearWave,availability?.AvailableNs??0);
  if(gap){bullPresence=null;bearPresence=null;}if(next.BullWave?.DcOrdinal!=before.BullWave?.DcOrdinal)bullPresence=supplied;if(next.BearWave?.DcOrdinal!=before.BearWave?.DcOrdinal)bearPresence=supplied;
  state=next;sourcePrefixComplete=complete;lastOriginalOrdinal=original.OriginalSourceOrdinal.Value;if(!retained.TryGet(next.Activation.SourceEpoch,lastOriginalOrdinal,out var exact)||exact is null)throw new InvalidOperationException("RESEARCH.SOURCE.EXACT_UPDATED_FACTS_REQUIRED");lastUpdate=new(exact,!ReferenceEquals(before.BullNative,next.BullNative)?next.BullNative:null,!ReferenceEquals(before.BearNative,next.BearNative)?next.BearNative:null,next.Completed,next.PressureBars,complete);
  var row=original.OriginalSourceOrdinal.Value;prefixes[row]=sourcePrefixComplete;if(numericView is null||numericView.Current!=supplied||numericView.Bull!=bullPresence||numericView.Bear!=bearPresence)numericView=new(supplied,bullPresence,bearPresence);numeric[row]=numericView;if(availability is not null)models[row]=availability;modelOrder.Enqueue(row);
  while(prefixes.Count>capacity){var oldest=modelOrder.Dequeue();models.Remove(oldest);prefixes.Remove(oldest);numeric.Remove(oldest);}
 }
 public ImmutableArray<EsDailyStrategySnapshot> Capture(EsDailySnapshotCaptureTrigger trigger,IReadOnlyList<EsDailySnapshotAuxiliaryPublication>? publications=null)
 {
  EsDailySnapshotSourceView? view=null;HistoricalNativeAvailability? model=null;var completePrefix=false;NumericView? presence=null;
  if(Guid.TryParse(trigger.SourceEpoch,out var epoch)&&trigger.SourceOrdinal is {} ordinal&&retained.TryGet(epoch,ordinal,out var facts)&&facts is not null){view=facts.Frame.Indicators is null?null:EsDailyRetainedFactsSnapshotAdapter.TryCreate(facts,trigger,limits);models.TryGetValue(ordinal,out model);prefixes.TryGetValue(ordinal,out completePrefix);numeric.TryGetValue(ordinal,out presence);if(view is not null)view=EsDailySnapshotWaveAbsencePublication.Apply(view,facts,completePrefix,trigger);}
  return EsDailySnapshotCapture.Capture(trigger,view,limits,publications).Select(s=>{
   var entries=new Dictionary<string,EsDailyCanonicalValue>{{"route",new EsDailyCanonicalValue.String(ResearchSnapshotRoutes.SnapshotWorkflowResearchComparison)},{"classification",new EsDailyCanonicalValue.String(model is null?"SourceAvailabilityAbsent":"IndependentHistoricalDerivation")},{"observedNativePublication",new EsDailyCanonicalValue.Boolean(false)},{"availabilityModel",model is null?new EsDailyCanonicalValue.Null():new EsDailyCanonicalValue.String(model.ModelId+"/"+model.ModelVersion)},{"availabilityModelSha256",model is null?new EsDailyCanonicalValue.Null():new EsDailyCanonicalValue.String(model.ModelSha256)},{"sourceSha256",model is null?new EsDailyCanonicalValue.Null():new EsDailyCanonicalValue.String(model.SourceSha256)},{"exactObservedMarketOrFinancialParity",new EsDailyCanonicalValue.Boolean(false)}};
   entries.Add("nativeBootstrapPolicy",new EsDailyCanonicalValue.String(EsDailyCausalNativeBootstrapGate.Policy));
   entries.Add("originalSourcePrefixComplete",new EsDailyCanonicalValue.Boolean(completePrefix));
   var dcMask=s.Identity.StrategyCode is EsDailyStrategyCode.MorningBull or EsDailyStrategyCode.AfternoonBullFade?presence?.Bull:presence?.Bear;
   var result=s with{SnapshotHash=null,DcIndicators=Mask(s.DcIndicators,dcMask),MorningBear=s.MorningBear.Value is {} bear?s.MorningBear with{Value=bear with{SignalIndicators=Mask(bear.SignalIndicators,presence?.Current)}}:s.MorningBear,Extensions=s.Extensions.SetItem("Research.SourceQualification.v1",new EsDailyCanonicalValue.Map(entries.ToImmutableArray()))};return result with{SnapshotHash=EsDailySnapshotWire.Hash(result,limits)};
  }).ToImmutableArray();
 }
 static bool Hash(string value)=>value.Length==64&&value.All(Uri.IsHexDigit);
 static EsDailyField<EsDailyIndicatorFacts> Mask(EsDailyField<EsDailyIndicatorFacts> facts,HistoricalIndicatorPresence? present)=>facts.Value is not {} f?facts:facts with{Value=f with{Ema20=present?.Ema20==true?f.Ema20:new(),Ema50=present?.Ema50==true?f.Ema50:new(),Ema200=present?.Ema200==true?f.Ema200:new(),Atr14=present?.Atr14==true?f.Atr14:new()}};
}

