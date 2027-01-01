using System.Collections.Immutable;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using TomasAI.IFM.Application.Backtesting.Control;
using TomasAI.IFM.Application.Backtesting.Research.Runner;
using TomasAI.IFM.Application.MarketData.MarketOutlook;
using TomasAI.IFM.Application.MarketData.Databento.Historical;
using TomasAI.IFM.Application.MarketData.Historical;
using TomasAI.IFM.Domain.MarketData.Analytics.FuturesRsiSignal.Command.Model;
using TomasAI.IFM.Domain.MarketData.Analytics.FuturesAtrSignal.Command.Model;
using TomasAI.IFM.Domain.MarketData.Analytics.FuturesAdxSignal.Command;
using TomasAI.IFM.Domain.MarketData.Analytics.FuturesMacdSignal.Command;
using TomasAI.IFM.Domain.MarketData.Analytics.FuturesTdiSignal.Command;
using TomasAI.IFM.Domain.MarketData.Analytics.FuturesVwapSignal.Command.Model;
using TomasAI.IFM.Domain.MarketData.Analytics.FuturesTradeSignal.Command.Model;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Commands;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Common;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.ViewModels;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.FuturesTradeSessionBarSignal;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.FuturesVwapSignal;
using TomasAI.IFM.Domain.MarketData.Shared.FuturesVwapSignal;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Shared.MarketData.Definitions;
public sealed record MarketOutlookPreparationRequest(string PayloadPath,string DailyOhlcPath,string PriorFiveMinuteBarsCsv,string PrefixFactsPath,string SourceFactsPath,string ItiClock,string OutputDirectory);
internal sealed class PreparedTechnicalInputs
{
 readonly MarketOutlookPreparationRequest request;readonly BacktestingPreparedSessionPayload payload;readonly BacktestingPreparedCausalSource source;readonly MarketSeriesIdentity series=MarketSeriesIdentity.ForFuturesSeries(new("ES","LegacyResearch.SourceSessionContract.v1","Unadjusted",1));
 readonly CmeFuturesMarketSessionCalendar calendar=new();readonly Guid epoch=Guid.NewGuid();readonly HistoricalNativeSnapshotAdapter native;readonly JsonElement facts;
 readonly List<FuturesAdxSignalReadModel> ah=[];readonly List<FuturesMacdSignalReadModel> mh=[];readonly List<FuturesRsiSignalReadModel> rh=[];
 FuturesRsiAccumulatorCheckpoint? rc;FuturesAtrAccumulatorCheckpoint? ac;FuturesRsiSignalReadModel? rsi;FuturesAtrSignalReadModel? atr;FuturesAdxSignalReadModel? adx;FuturesMacdSignalReadModel? macd;FuturesTdiSignalReadModel? tdi;
 FuturesItiSignalV2ReadModel? latest,direction,extreme,reversal;long latestAvailable;int ci=-1;readonly EsDailyIndicatorFacts[] cohorts;readonly string modelHash;
 readonly (long Ns,decimal Price)[] vx;int vi=-1;decimal? vxOpen;decimal pv;long volume,count;FuturesVwapCheckpoint? vc;
 long currentStart=-1,seq;decimal bo,bh,bl,bc;long bf,be;int completed,signals;bool seeded;readonly SortedDictionary<long,FuturesTradeSessionBarReadModel> actualBars=[];
 static DateTimeOffset Utc(long ns)=>DateTimeOffset.UnixEpoch.AddTicks(ns/100);
 static long Ns(DateTimeOffset at)=>checked((at.UtcTicks-DateTime.UnixEpoch.Ticks)*100);
 static decimal Dec(string s)=>decimal.Parse(s,CultureInfo.InvariantCulture);
 static long Num(EsDailyField<EsDailyNumber> f)=>long.Parse(f.Value!.ExactText!,CultureInfo.InvariantCulture);
 static double Number(EsDailyField<EsDailyNumber> f)=>f.Value?.ExactText is{} e?double.Parse(e,CultureInfo.InvariantCulture):BitConverter.Int64BitsToDouble(unchecked((long)Convert.ToUInt64(f.Value!.BitsHex,16)));
 public PreparedTechnicalInputs(MarketOutlookPreparationRequest q,BacktestingPreparedSessionPayload p)
 {
  request=q;payload=p;source=p.CausalSource!;if(q.ItiClock is not("Bull"or"Bear"))throw new InvalidDataException("Explicit existing source clock required");
  using var doc=JsonDocument.Parse(File.ReadAllBytes(q.SourceFactsPath));facts=doc.RootElement.GetProperty("cases").EnumerateArray().First(x=>x.GetProperty("date").GetString()==p.SessionDate.ToString("yyyy-MM-dd")&&(!x.TryGetProperty("firstReplayTrade",out var ft)||ft.GetProperty("t").GetInt64()==source.Trades[0].EventNs)).Clone();
  if(facts.TryGetProperty("esPrefix",out var esp)){var vxFacts=facts.GetProperty("vx");var prefixFields=esp.GetProperty("wholeSessionPrefix").EnumerateObject().ToDictionary(x=>x.Name,x=>(object)x.Value.Clone());prefixFields["throughExclusiveNs"]=esp.GetProperty("throughExclusiveNs").GetInt64();facts=JsonSerializer.SerializeToElement(new{es=facts.GetProperty("contract").GetString(),date=facts.GetProperty("date").GetString(),esCsv=esp.GetProperty("sourceCsv").GetString(),esSourceSha256=esp.GetProperty("sourceSha256").GetString(),prefix=prefixFields,vx=vxFacts.GetProperty("contract").GetString(),vxCsv=vxFacts.GetProperty("sourceCsv").GetString(),vxSourceSha256=vxFacts.GetProperty("sourceSha256").GetString()});}
  if(facts.GetProperty("es").GetString()!=source.Contract)throw new InvalidDataException("Source mismatch");
  var prefix=facts.TryGetProperty("prefix",out var pr)?pr:facts.GetProperty("preRth");var cut=prefix.GetProperty("throughExclusiveNs").GetInt64();
  if(cut>source.Trades[0].EventNs||source.Trades[0].EventNs-cut>1_000_000_000)throw new InvalidDataException("Exact first-source session price-volume prefix required");
  pv=Dec(prefix.GetProperty("priceTimesVolumeExact").GetString()!);volume=prefix.GetProperty("volume").GetInt64();count=prefix.GetProperty("rows").GetInt64();
  var path=facts.GetProperty("vxCsv").GetString()!;if(Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(path)))!=facts.GetProperty("vxSourceSha256").GetString())throw new InvalidDataException("VX pin mismatch");
  vx=File.ReadLines(path).Select(l=>l.Split(',')).Select(f=>(long.Parse(f[2],CultureInfo.InvariantCulture),Dec(f[4]))).ToArray();
  var seed=ReadSeed().TakeLast(48).ToArray();var windows=RsiHistoricalSeedWindowModel.Create(TimeFrameType.FiveMinutes,48,Utc(source.Trades[0].EventNs),calendar);
  if(seed.Length!=48||windows.Length!=48||seed.Where((b,i)=>b.IntervalStartUtc!=windows[i].StartUtc||b.IntervalEndUtc!=windows[i].EndUtc).Any())throw new InvalidDataException("Normal48 completed five-minute seed windows missing");
  foreach(var b in seed)AdvanceBar(b);ah.RemoveRange(0,Math.Max(0,ah.Count-14));seeded=true;if(rsi is not null){rsi=rsi with{ValueDate=p.SessionDate,Metadata=rsi.Metadata is{} m?m with{ValueDate=p.SessionDate}:null};rh[^1]=rsi;}ComputeTdi();
  cohorts=source.Cohorts.Select(c=>c.Value!).OrderBy(c=>Num(c.AvailableNs)).ToArray();modelHash=Convert.ToHexStringLower(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(source.Provenance.AvailabilityModel)));
  native=new(new(Guid.NewGuid(),p.SessionDate,source.Contract,"PreparedOutlook.SourceOnly.v1"),new(){CaptureOnly=true,SourceEpoch=epoch,RthOpenUtc=Utc(p.Calendar.SessionOpenNs).UtcDateTime,FlattenUtc=Utc(Num(p.Calendar.FlattenNs!)).UtcDateTime,SourceResolution="RawTrades.v1"},new(128,1024*1024,100000),32,source.Seed);
  latest=q.ItiClock=="Bull"?source.Seed.BullNative:source.Seed.BearNative;
 }
 IEnumerable<FuturesTradeSessionBarReadModel> ReadSeed()
 {
  var bars=new SortedDictionary<long,FuturesTradeSessionBarReadModel>();
  if(File.Exists(request.PriorFiveMinuteBarsCsv))foreach(var line in File.ReadLines(request.PriorFiveMinuteBarsCsv).Skip(1)){var f=line.Split(',');var s=DateTimeOffset.Parse(f[0],CultureInfo.InvariantCulture);var e=DateTimeOffset.Parse(f[1],CultureInfo.InvariantCulture);if(e>Utc(source.Trades[0].EventNs))continue;bars[Ns(s)]=Bar(Ns(s),Ns(e),Ns(DateTimeOffset.Parse(f[6],CultureInfo.InvariantCulture)),Ns(DateTimeOffset.Parse(f[7],CultureInfo.InvariantCulture)),Dec(f[2]),Dec(f[3]),Dec(f[4]),Dec(f[5]),++seq);}
  var path=facts.GetProperty("esCsv").GetString()!;if(Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(path)))!=facts.GetProperty("esSourceSha256").GetString())throw new InvalidDataException("ES prefix CSV pin mismatch");
  long start=-1,first=0,last=0;decimal o=0,h=0,l=0,c=0;
  void Finish(){if(start>=0&&start+300_000_000_000L<=source.Trades[0].EventNs)bars[start]=Bar(start,start+300_000_000_000L,first,last,o,h,l,c,++seq);}
  foreach(var line in File.ReadLines(path)){
   var f=line.Split(',');if(f[0]=="event_ns")continue;var modern=long.TryParse(f[0],out var eventNs);var ns=modern?eventNs:long.Parse(f[2],CultureInfo.InvariantCulture);if(ns>=source.Trades[0].EventNs)break;
   if(modern&&long.Parse(f[1],CultureInfo.InvariantCulture)>=source.Trades[0].AvailableNs)continue;
   var price=Dec(f[modern?3:4]);var bucket=ns/300_000_000_000L*300_000_000_000L;
   if(start!=bucket){Finish();start=bucket;first=ns;o=h=l=c=price;}h=Math.Max(h,price);l=Math.Min(l,price);c=price;last=ns;
  }Finish();foreach(var item in bars)actualBars[Ns(item.Value.IntervalEndUtc)]=item.Value;return bars.Values;
 }
 FuturesTradeSessionBarReadModel Bar(long s,long e,long first,long last,decimal o,decimal h,decimal l,decimal c,long n)=>new(){MarketSeriesIdentity=series,ObservationId=FuturesTradeSessionBarId.Create(series,TimeFrameType.FiveMinutes,Utc(e),n),ContractId=source.Contract,ValueDate=calendar.GetValueDate(Utc(last)),TimeFrame=TimeFrameType.FiveMinutes,IntervalStartUtc=Utc(s),IntervalEndUtc=Utc(e),FirstMarketEventUtc=Utc(first),LastMarketEventUtc=Utc(last),CalculatedAtUtc=Utc(e),Open=o,High=h,Low=l,Close=c,FirstSourceSequence=n,LastSourceSequence=n,SchemaVersion=1,CalculationVersion="OriginalCompletedFiveMinuteOHLC.v1",CalculationMethod=MarketSignalCalculationMethod.NormalizedHistoricalAggregate,IsComplete=true,IsValid=true};
 void AdvanceBar(FuturesTradeSessionBarReadModel b){actualBars[Ns(b.IntervalEndUtc)]=b;var r=FuturesRsiWilderAccumulator.Apply(rc,b,13);rc=r.Checkpoint;rsi=FuturesRsiWilderSignalFactory.Create(b,13,r);if(rsi.IsWarm){rh.Add(rsi);if(rh.Count>256)rh.RemoveAt(0);}if(FuturesAtrWilderAccumulator.TryApply(b,14,ac,out var a)){ac=a.Checkpoint;atr=FuturesAtrWilderSignalFactory.Create(new(source.Contract,payload.SessionDate,TimeFrameType.FiveMinutes,14,TimeOnly.FromDateTime(b.LastMarketEventUtc.UtcDateTime)),b,a);}var cmd=new GenerateFuturesAdxSignalCommand(new(source.Contract,payload.SessionDate,TimeFrameType.FiveMinutes,14,TimeOnly.FromDateTime(b.LastMarketEventUtc.UtcDateTime)),b.Close,b,true);cmd.Compute(adx,ah,out var av);adx=cmd.CreateFuturesAdxSignalGeneratedEvent(av.SignalDirection,av,new FixedClock(b.CalculatedAtUtc)).FuturesAdxSignal;ah.Add(adx);if(seeded&&ah.Count>14)ah.RemoveRange(0,ah.Count-14);var mc=new GenerateFuturesMacdSignalCommand(new(source.Contract,payload.SessionDate,TimeFrameType.FiveMinutes,9,12,26,TimeOnly.FromDateTime(b.LastMarketEventUtc.UtcDateTime)),b.Close,b,true);mc.Compute(mh,out var mv);macd=mc.CreateFuturesMacdSignalGeneratedEvent(mv.SignalDirection,mv).FuturesMacdSignal;mh.Add(macd);ComputeTdi();completed++;}
 void ComputeTdi(){if(rh.Count<34)return;var c=new GenerateFuturesTdiSignalCommand(new(source.Contract,payload.SessionDate,TimeFrameType.FiveMinutes,rh[^1].Timestamp),rh.TakeLast(34).ToArray());if(c.Compute(tdi,out var v)&&v is not null)tdi=c.CreateFuturesTdiSignalGeneratedEvent(v).FuturesTdiSignal;}
 public void Advance(BacktestingPreparedCompactTrade t)
 {
  var start=t.EventNs/300_000_000_000L*300_000_000_000L;
  if(currentStart>=0&&start>currentStart){AdvanceBar(Bar(currentStart,currentStart+300_000_000_000L,bf,be,bo,bh,bl,bc,++seq)with{CalculatedAtUtc=Utc(t.AvailableNs)});currentStart=-1;}
  if(currentStart<0){currentStart=start;bo=bh=bl=bc=t.Price;bf=t.EventNs;}bh=Math.Max(bh,t.Price);bl=Math.Min(bl,t.Price);bc=t.Price;be=t.EventNs;
  pv=checked(pv+t.Price*t.Quantity);volume=checked(volume+t.Quantity);count++;
  while(vi+1<vx.Length&&vx[vi+1].Ns<=t.AvailableNs){vi++;vxOpen??=vx[vi].Price;}
  while(ci+1<cohorts.Length&&Num(cohorts[ci+1].AvailableNs)<=t.EventNs)ci++;
  var co=ci<0?null:cohorts[ci];var ready=co is not null&&Num(co.BarEndNs)==(t.EventNs-1_000_000_000)/300_000_000_000L*300_000_000_000L;
  var ind=ready?new EsDailyIndicatorEvidence{Atr14=Number(co!.Atr14),Ema20=Number(co.Ema20),Ema50=Number(co.Ema50),Ema200=Number(co.Ema200),BarEndNs=Num(co.BarEndNs),PublishedNs=Num(co.PublishedNs)}:new();
  native.Observe(new(native.LastSessionOrdinal+1,t.EventNs,t.Price,t.Quantity,ind){OriginalSourceOrdinal=t.OriginalSourceOrdinal},new(source.Provenance.AvailabilityModel,"1",modelHash,source.Provenance.SourceSha256,t.AvailableNs),new(ready,ready,ready,ready));
  var signal=request.ItiClock=="Bull"?native.CurrentSourceUpdate.BullSignal:native.CurrentSourceUpdate.BearSignal;
  if(signal is not null){latest=signal;latestAvailable=t.AvailableNs;signals++;switch(signal.IntrinsicTimeMode){case IntrinsicTimeModeType.TrendDirectionChanged:direction=signal;break;case IntrinsicTimeModeType.TrendExtremeChanged:case IntrinsicTimeModeType.TrendOvershootExtended:extreme=signal;break;case IntrinsicTimeModeType.TrendReversalChanged:case IntrinsicTimeModeType.TrendOvershootReversal:reversal=signal;break;}}
 }
 public MarketOutlookInputState Apply(MarketOutlookInputState state,BacktestingPreparedCompactTrade t)
 {
  var s=calendar.GetSession(payload.SessionDate);var v=FuturesVwapAccumulator.ApplySourceCheckpoint(new(source.Contract,payload.SessionDate,FuturesVwapConfiguration.Standard.ConfigurationId),vc,new(){StreamEpochId=epoch,LastTradeOrdinal=count,LastTradeSourceSequence=t.OriginalSourceOrdinal,AsOfUtc=Utc(t.EventNs),CumulativePriceVolume=pv,CumulativeVolume=volume,EligibleTradeCount=count,LastPrice=t.Price,IsValid=true,IsReplayComplete=true},FuturesVwapConfiguration.Standard,s.StartUtc,s.EndUtc);vc=v.FuturesVwapCheckpoint;
  atr=PublishedAtr(t);var positions=state.Positions;void Pos(MarketOutlookComponentType c,DateTime at)=>positions=positions.SetItem(c,new(epoch,t.OriginalSourceOrdinal,at));
  if(rsi?.Metadata is{} rm)Pos(MarketOutlookComponentType.Rsi,rm.MarketDataAsOfUtc.UtcDateTime);if(tdi is not null)Pos(MarketOutlookComponentType.Tdi,tdi.SourceEventTimestamp);
  if(adx?.Metadata is{} am)Pos(MarketOutlookComponentType.Adx,am.MarketDataAsOfUtc.UtcDateTime);if(atr?.Metadata is{} at)Pos(MarketOutlookComponentType.Atr,at.MarketDataAsOfUtc.UtcDateTime);if(macd?.Metadata is{} mm)Pos(MarketOutlookComponentType.Macd,mm.MarketDataAsOfUtc.UtcDateTime);
  Pos(MarketOutlookComponentType.Vwap,Utc(t.EventNs).UtcDateTime);if(latest is not null)Pos(MarketOutlookComponentType.ItiLatest,Utc(latestAvailable>0?latestAvailable:source.SeedAvailableNs).UtcDateTime);if(vi>=0)Pos(MarketOutlookComponentType.Vx,Utc(vx[vi].Ns).UtcDateTime);
  return state with{FuturesRsiSignal=rsi,FuturesAtrSignal=atr,FuturesAdxSignal=adx,FuturesMacdSignal=macd,FuturesTdiSignal=tdi,FuturesVwapSignal=v.FuturesVwapSignal,LatestItiTrendSignal=latest,TrendDirectionChange=direction,TrendExtremeChange=extreme,TrendReversalChange=reversal,VixFuturesPrice=vi>=0?vx[vi].Price:null,VixFuturesSessionOpenPrice=vxOpen,Positions=positions};
 }
 EsDailyIndicatorFacts? SharedCohort(BacktestingPreparedCompactTrade t){if(ci<0)return null;var c=cohorts[ci];return Num(c.AvailableNs)<=t.EventNs&&Num(c.BarEndNs)==(t.EventNs-1_000_000_000)/300_000_000_000L*300_000_000_000L?c:null;}
 static decimal PublishedDecimal(EsDailyField<EsDailyNumber> f)=>Dec(f.Value!.ExactText??Number(f).ToString("R",CultureInfo.InvariantCulture));
 public TomasAI.IFM.Domain.MarketData.Analytics.Shared.FuturesEmaSignal.FuturesEmaSignalReadModel? FiveMinuteAt(BacktestingPreparedCompactTrade t){var c=SharedCohort(t);return c is null?null:new(){Metadata=new(){ContractId=source.Contract,ValueDate=payload.SessionDate,SignalKey=new(series,MarketAnalyticsSignalKind.Ema,TimeFrameType.FiveMinutes,"OriginalPreparedCompletedFiveMinute.v1"),MarketDataAsOfUtc=Utc(Num(c.BarEndNs)),CalculatedAtUtc=Utc(Num(c.AvailableNs)),IsValid=true},Ema20=PublishedDecimal(c.Ema20),Ema50=PublishedDecimal(c.Ema50),Ema200=PublishedDecimal(c.Ema200),IsWarm=true};}
 FuturesAtrSignalReadModel? PublishedAtr(BacktestingPreparedCompactTrade t)
 {
  var c=SharedCohort(t);if(c is null||!actualBars.TryGetValue(Num(c.BarEndNs),out var original))return null;
  var end=Num(c.BarEndNs);var prior=cohorts.Where(x=>Num(x.BarEndNs)<end&&Num(x.AvailableNs)<=t.EventNs).TakeLast(20).Select(x=>PublishedDecimal(x.Atr14)).ToArray();
  if(prior.Length<20)return null;var value=PublishedDecimal(c.Atr14);var baseline=prior.Average();var previous=actualBars.LastOrDefault(x=>x.Key<end).Value?.Close;
  var tr=previous is{} pc?Math.Max(original.High-original.Low,Math.Max(Math.Abs(original.High-pc),Math.Abs(original.Low-pc))):original.High-original.Low;
  var bar=original with{ValueDate=payload.SessionDate,CalculatedAtUtc=Utc(Num(c.AvailableNs))};
  var checkpoint=new FuturesAtrAccumulatorCheckpoint{PeriodLength=14,PreviousClose=bar.Close,CurrentAtr=value,CompletedAtrValues=prior.Skip(1).Append(value).ToArray(),LastObservationId=bar.ObservationId,LastSourceSequence=bar.LastSourceSequence,LastMarketEventUtc=bar.LastMarketEventUtc,LastIntervalEndUtc=bar.IntervalEndUtc,ObservationCount=ci+1};
  var published=new FuturesAtrWilderResult(tr,value,prior[^1],baseline,baseline>0?value/baseline:null,true,checkpoint);
  return FuturesAtrWilderSignalFactory.Create(new(source.Contract,payload.SessionDate,TimeFrameType.FiveMinutes,14,TimeOnly.FromDateTime(bar.LastMarketEventUtc.UtcDateTime)),bar,published);
 }
 public MarketOutlookReadModel Finish(MarketOutlookReadModel result,MarketOutlookInputState state,BacktestingPreparedCompactTrade t){var cmd=new UpdateFuturesTradeSignalCommand(result.FuturesEodData,state.FuturesRsiSignal,state.FuturesTdiSignal,new FuturesItiSignalDataReadModel(state.TrendDirectionChange,state.TrendExtremeChange,state.TrendReversalChange),state.VixFuturesPrice??0m,TimeFrameType.FiveMinutes);return FuturesTradeSignalCompute.Create(cmd,out var compute,new FixedClock(Utc(t.AvailableNs)))?result with{FuturesTradeSignal=compute.FuturesTradeSignal}:result;}
 public object Coverage(BacktestingPreparedPresentationHistory output)=>new{Schema="IFM.HistoricalMarketOutlook.ColdPreparation.v2",FinancialExecution=false,DatabaseAccess=false,NormalFiveMinuteSeedCount=48,CompletedFiveMinuteBars=completed,NormalProfile="RSI13/TDIStandard/ADX14/MACD12-26-9 48bar startup; ATR14/EMA use actual shared prepared completed-cohort cache",SharedAtrSource="Original published ATR14 checkpoint; genuine OHLC true range and prior20 published baseline; existing factory projection, no 48bar reseed or final numeric replacement",SharedCohortAvailability="Same source event cutoff, published availability and existing one-second completed cohort policy as workflow",ItiClock=request.ItiClock,NativePublications=signals,NativeClockQualification="Existing asymmetric prepared source clock; no claim of unverified live Daily clock configuration equivalence",VwapSession="Normal CME18ET-17ET; exact genuine prefix+selected trades",VxContract=facts.GetProperty("vx").GetString(),VxAvailabilityModel="Original imported tick coordinate; no receive timestamp supplied",SourceFactsPath=request.SourceFactsPath,Observations=output.Outlook.Length,First=output.Outlook.First().Value,Last=output.Outlook.Last().Value,AbsentComponents=new[]{"No unavailable value is invented; availability follows normal composer"},InputFiles=new[]{request.PayloadPath,request.DailyOhlcPath,request.PriorFiveMinuteBarsCsv,request.PrefixFactsPath,request.SourceFactsPath}.Where(p=>!string.IsNullOrWhiteSpace(p)).Select(p=>new{Path=p,Sha256=Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(p)))})};
 sealed class FixedClock(DateTimeOffset now):TimeProvider{public override DateTimeOffset GetUtcNow()=>now;}
}
