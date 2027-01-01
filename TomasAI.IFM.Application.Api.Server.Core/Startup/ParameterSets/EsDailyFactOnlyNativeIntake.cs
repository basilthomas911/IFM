using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using MessagePack;
using TomasAI.IFM.Application.MarketData.Contracts.Historical;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Commands;
using TomasAI.IFM.Domain.MarketData.Analytics.FuturesItiSignal.Command.Model;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Session;
namespace TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;

/// <summary>Normal ordered raw-source calculation without assignment, portfolio, broker, accepted decisions or history replay.</summary>
public sealed class EsDailyFactOnlyNativeIntake(EsDailyFactOnlyNativeMemory memory,IMarketSessionCalendar calendar,TimeProvider clock,int retainedSessions=8,bool typedRuntime=false):IEsDailyOrderedSourceConsumer
{
 public const string ProfileVersion="ES.Daily.FactOnlyOrderedNative.v1";
 public const string RuntimeProfileVersion="ES.Daily.FactOnlyOrderedNative.TypedProducerFields.v2";
 public bool TypedRuntimeEnabled=>typedRuntime;
 sealed record Owner(EsDailySessionDefinition State,long OriginalOrdinal,bool PrefixComplete,Guid? BullObservation,Guid? BearObservation,string ProfileHash,long? BullAtr=null,long? BearAtr=null,DateOnly? BullAtrDate=null,DateOnly? BearAtrDate=null,EsDailyNativeNumericPresence? BullPresence=null,EsDailyNativeNumericPresence? BearPresence=null);
 readonly object gate=new();readonly Dictionary<(string,DateOnly,Guid),Owner> owners=[];readonly Queue<(string,DateOnly,Guid)> order=[];
 readonly EsDailyCausalNativeBootstrapGate nativeBootstrap=new(new EsDailyOriginalAsymmetricDetector());
 readonly IEsDailyNativeDetector fixedBearDetector=new EsDailyOriginalAsymmetricDetector();long failures,priceDeliveryFailures;string? lastFailure,lastPriceDeliveryFailure;
 public long SourceFailures=>Interlocked.Read(ref failures);public string? LastSourceFailure=>Volatile.Read(ref lastFailure);
 public long PriceObservationDeliveryFailures=>Interlocked.Read(ref priceDeliveryFailures);public string? LastPriceObservationDeliveryFailure=>Volatile.Read(ref lastPriceDeliveryFailure);
 public int RetainedSessions{get{lock(gate)return owners.Count;}}
 public int AcceptedDecisions{get{lock(gate)return owners.Values.Sum(o=>o.State.Decisions.Count(d=>d.Accepted));}}
 public ValueTask ConsumeAsync(IReadOnlyList<GenerateFuturesItiSignalCommand> sources,CancellationToken token)
 {
  foreach(var source in sources){token.ThrowIfCancellationRequested();if(source.TimePeriod!=TimeFrameType.Daily||source.ContractId is not{Length:10}||!source.ContractId.StartsWith("ES",StringComparison.Ordinal))continue;
   try{lock(gate)Observe(source);}catch(Exception error)when(error is not OperationCanceledException){Interlocked.Increment(ref failures);Volatile.Write(ref lastFailure,error.GetType().Name+": "+error.Message);}}
  return ValueTask.CompletedTask;
 }
 /// <summary>Called only after the original financial source consumer accepted the batch. Never holds the detector lock or awaits a strategy.</summary>
 public void PublishAcceptedPriceObservations(IReadOnlyList<GenerateFuturesItiSignalCommand> sources,IEsDailyNativePriceObservationIngress ingress,CancellationToken token)
 {
  foreach(var source in sources){try{
   var cursor=source.SourceCursor;if(cursor is null||!memory.TryRead(cursor.Epoch,cursor.Ordinal,out var publication)||publication?.MilestoneObservation is null)continue;
   if(publication.Contract!=source.ContractId||publication.Session!=source.ValueDate||(typedRuntime?publication.OriginalSource is null||!EsDailyOriginalSourceIdentity.Same(publication.OriginalSource,source):publication.OriginalInputSha256!=LegacyInputHash(source)))throw new InvalidDataException("ES_DAILY.PRICE_OBSERVATION_ORIGINAL_INPUT_CONFLICT");
   // A shadow detector ITI flag is not an actual completion receipt. The shared ingress owns coalescing/claims.
   _=ingress.Enqueue(source,publication,token);
  }catch(Exception error){Interlocked.Increment(ref priceDeliveryFailures);Volatile.Write(ref lastPriceDeliveryFailure,error.GetType().Name+": "+error.Message);}}
 }
 void Observe(GenerateFuturesItiSignalCommand source)
 {
  if(retainedSessions<1)throw new ArgumentOutOfRangeException(nameof(retainedSessions));
  var cursor=source.SourceCursor??throw new InvalidDataException("ES_DAILY.FACT_SOURCE_CURSOR_UNAVAILABLE");
  var raw=source.EsDailyInputs?.Observation??source.MorningObservation;
  if(!source.InputsFrozen||raw is not{TradeUsable:true,ContractVerified:true,Size:>0,EventTimestampNanoseconds:>0}||raw.SourceId==Guid.Empty||cursor.Epoch==Guid.Empty||cursor.Ordinal<=0||cursor.Dataset!="GLBX.MDP3"||cursor.PublisherId<=0||cursor.InstrumentId<=0
   ||(typedRuntime?source.CommandId==Guid.Empty:source.CommandId!=EsDailyNativeCommandFactory.SourceIdentity(source.ContractId,source.ValueDate,cursor))||source.Timestamp.Kind!=DateTimeKind.Utc||cursor.EventAtUtc!=source.Timestamp||raw.EventTimestampNanoseconds/100!=source.Timestamp.Ticks-DateTime.UnixEpoch.Ticks
   ||!double.IsFinite(source.FuturesPrice)||source.FuturesPrice<=0)throw new InvalidDataException("ES_DAILY.FACT_ORIGINAL_RAW_SOURCE_UNAVAILABLE");
  var inputHash=typedRuntime?string.Empty:LegacyInputHash(source);
  if(memory.TryRead(cursor.Epoch,cursor.Ordinal,out var existing)&&existing is not null){if(typedRuntime?existing.OriginalSource is null||!EsDailyOriginalSourceIdentity.Same(existing.OriginalSource,source):existing.OriginalInputSha256!=inputHash)memory.Conflict(cursor.Epoch,cursor.Ordinal);return;}
  if(memory.IsConflict(cursor.Epoch,cursor.Ordinal))return;
  var key=(source.ContractId,source.ValueDate,cursor.Epoch);
  if(!owners.TryGetValue(key,out var owner)){
   var bounds=calendar.GetSession(source.ValueDate);if(!calendar.IsTradingDate(source.ValueDate)||bounds.ValueDate!=source.ValueDate||bounds.EndUtc<=bounds.StartUtc||calendar.GetValueDate(source.Timestamp)!=source.ValueDate)throw new InvalidDataException("ES_DAILY.FACT_CALENDAR_SOURCE_UNAVAILABLE");
   var eastern=TimeZoneInfo.FindSystemTimeZoneById("America/New_York");var open=TimeZoneInfo.ConvertTimeToUtc(source.ValueDate.ToDateTime(new(9,30)),eastern);
   // This is a fact-only calculation context, not a persisted trading root or financial activation.
   var state=new EsDailySessionDefinition{Id=new(Guid.Empty,source.ValueDate,source.ContractId,"RawTrades.v1"),Activation=new(){SourceEpoch=cursor.Epoch,CaptureOnly=true,RthOpenUtc=open,FlattenUtc=bounds.EndUtc.UtcDateTime,CalendarVersion="ES.Daily.ExchangeCalendar.v1",SourceResolution="RawTrades.v1"}};
   var profile=FormattableString.Invariant($"{ProfileVersion}|{source.ContractId}|{source.ValueDate:yyyyMMdd}|{bounds.StartUtc:O}|{bounds.EndUtc:O}|{open:O}|{calendar.GetType().Assembly.ManifestModule.ModuleVersionId:D}|{typeof(EsDailySessionCalculation).Assembly.ManifestModule.ModuleVersionId:D}|Bull=max(ATR14,10);Bear=15|{EsDailyCausalNativeBootstrapGate.Policy}|NoStrategyEligibility");
   owner=new(state,0,source.VerifiedEpochStart&&source.Timestamp<=open,null,null,typedRuntime?string.Empty:Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(profile))));owners.Add(key,owner);order.Enqueue(key);
   while(owners.Count>retainedSessions)owners.Remove(order.Dequeue());
  }
  if(cursor.Ordinal<=owner.OriginalOrdinal)throw new InvalidDataException("ES_DAILY.FACT_EVICTED_OR_REORDERED_ORIGINAL");
  var gap=owner.OriginalOrdinal>0&&cursor.Ordinal!=owner.OriginalOrdinal+1;var before=owner.State;
  if(gap)before=before with{BullNative=null,BearNative=null,BullWave=null,BearWave=null,HasPrecedingDownDc=false,RthFirstPrice=null,RthPriceVolume=0,RthVolume=0,PressureBars=null,UnfinishedSecondNs=0,UnfinishedSecondClose=0,UnfinishedSecondVolume=0,SourceInputsIncomplete=true};
  var atr=source.EsDailyInputs?.Atr??source.DailyAtr;
  var atrKnown=atr is{Value:>0}&&double.IsFinite(atr.Value)&&atr.ContractId==source.ContractId;
  var evidence=new EsDailyIndicatorEvidence{Ema20=(double)(raw.Ema20??0),Ema50=(double)(raw.Ema50??0),Ema200=(double)(raw.Ema200??0),Atr14=atrKnown?atr!.Value:0,BarEndNs=Ns(raw.EmaBarEndUtc),PublishedNs=Math.Max(Ns(raw.EmaPublishedAtUtc),Ns(atr?.CalculatedAtUtc))};
  var numericPresence=new EsDailyNativeNumericPresence(raw.Ema20.HasValue,raw.Ema50.HasValue,raw.Ema200.HasValue,atrKnown);
  var frame=new EsDailySourceFrame(before.LastOrdinal+1,raw.EventTimestampNanoseconds,checked((decimal)source.FuturesPrice),raw.Size,evidence){OriginalSourceOrdinal=cursor.Ordinal};
  var bullDetector=nativeBootstrap.At(atrKnown&&atr!.IsUsableAt(source.ContractId,source.Timestamp));
  var next=typedRuntime?EsDailySessionCalculation.ObserveFacts(before,frame,bullDetector,fixedBearDetector):EsDailySessionCalculation.ObserveFacts(before,frame,bullDetector);
  // Only bounded current facts are retained here; historical research rows and trading operations remain elsewhere.
  next=next with{HistoricalWaves=[],MorningRows=[],Decisions=[],Operations=[]};
  if(!owner.PrefixComplete||gap)next=next with{BullWave=next.BullWave is {} w?w with{GuardInput=null}:null};
  var bull=next.BullWave?.DcOrdinal!=owner.State.BullWave?.DcOrdinal?raw.EmaObservationId:owner.BullObservation;
  var bear=next.BearWave?.DcOrdinal!=owner.State.BearWave?.DcOrdinal?raw.EmaObservationId:owner.BearObservation;
  var atrDate=source.EsDailyInputs?.AtrValueDate is {} declared&&declared!=default?(DateOnly?)declared:null;
  var bullAtr=next.BullWave?.DcOrdinal!=owner.State.BullWave?.DcOrdinal?(atrKnown&&atr!.SourceSequence>0?atr.SourceSequence:(long?)null):owner.BullAtr;
  var bearAtr=next.BearWave?.DcOrdinal!=owner.State.BearWave?.DcOrdinal?(atrKnown&&atr!.SourceSequence>0?atr.SourceSequence:(long?)null):owner.BearAtr;
  var bullAtrDate=next.BullWave?.DcOrdinal!=owner.State.BullWave?.DcOrdinal?atrDate:owner.BullAtrDate;var bearAtrDate=next.BearWave?.DcOrdinal!=owner.State.BearWave?.DcOrdinal?atrDate:owner.BearAtrDate;
  var bullPresence=next.BullWave?.DcOrdinal!=owner.State.BullWave?.DcOrdinal?numericPresence:owner.BullPresence;var bearPresence=next.BearWave?.DcOrdinal!=owner.State.BearWave?.DcOrdinal?numericPresence:owner.BearPresence;
  var available=checked((clock.GetUtcNow().UtcTicks-DateTime.UnixEpoch.Ticks)*100);
  EsDailyWaveCheckpoint? Replaced(EsDailyWaveCheckpoint? previous,EsDailyWaveCheckpoint? current)=>previous is not null&&current is not null&&previous.DcOrdinal!=current.DcOrdinal?previous with{Replacement=EsDailyWaveSourceFacts.Tuple(frame)}:null;
  var facts=new EsDailyRetainedSourceFacts(cursor.Epoch,frame,next.BullWave,next.BearWave,Replaced(before.BullWave,next.BullWave),Replaced(before.BearWave,next.BearWave),available);
  var pressureFacts=next.PressureBars is {} pressureBars?EsDailyPriceVolume.Measure(pressureBars,frame.EventNs):null;
  memory.Publish(new(facts,source.ContractId,source.ValueDate,inputHash,bull==Guid.Empty?null:bull,bear==Guid.Empty?null:bear,typedRuntime?RuntimeProfileVersion:ProfileVersion,owner.ProfileHash,owner.PrefixComplete&&!gap,new(next.PressureBars,next.UnfinishedSecondNs,next.UnfinishedSecondClose,next.UnfinishedSecondVolume),bullAtr,bearAtr,bullAtrDate,bearAtrDate,pressureFacts,numericPresence,bullPresence,bearPresence,(typedRuntime?EsDailyNativeMilestonePublication.ExtractRuntime(facts,owner.PrefixComplete&&!gap,!ReferenceEquals(before.BullNative,next.BullNative)&&next.BullNative is not null||!ReferenceEquals(before.BearNative,next.BearNative)&&next.BearNative is not null):EsDailyNativeMilestonePublication.Extract(facts,owner.PrefixComplete&&!gap,!ReferenceEquals(before.BullNative,next.BullNative)&&next.BullNative is not null||!ReferenceEquals(before.BearNative,next.BearNative)&&next.BearNative is not null)),OriginalSource:typedRuntime?EsDailyOriginalSourceIdentity.Capture(source):null));
  owners[key]=owner with{State=next,OriginalOrdinal=cursor.Ordinal,PrefixComplete=owner.PrefixComplete&&!gap,BullObservation=bull,BearObservation=bear,BullAtr=bullAtr,BearAtr=bearAtr,BullAtrDate=bullAtrDate,BearAtrDate=bearAtrDate,BullPresence=bullPresence,BearPresence=bearPresence};
 }
 static string LegacyInputHash(GenerateFuturesItiSignalCommand source)=>Convert.ToHexStringLower(SHA256.HashData(MessagePackSerializer.Serialize(source)));
 static long Ns(DateTime? value)=>value is{Kind:DateTimeKind.Utc} at?checked((at.Ticks-DateTime.UnixEpoch.Ticks)*100):0;
}

/// <summary>Fact faults cannot suspend the pre-existing durable input/position-protection path.</summary>
public sealed class EsDailyCompositeOrderedSourceConsumer(EsDailyFactOnlyNativeIntake facts,IEsDailyOrderedSourceConsumer financial,IEsDailyNativePriceObservationIngress? priceObservations=null):IEsDailyOrderedSourceConsumer
{
 public async ValueTask ConsumeAsync(IReadOnlyList<GenerateFuturesItiSignalCommand> sources,CancellationToken token)
 {await facts.ConsumeAsync(sources,token).ConfigureAwait(false);await financial.ConsumeAsync(sources,token).ConfigureAwait(false);if(priceObservations is not null)facts.PublishAcceptedPriceObservations(sources,priceObservations,token);}
}

