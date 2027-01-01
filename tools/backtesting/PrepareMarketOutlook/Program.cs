using System.Collections.Immutable;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using TomasAI.IFM.Application.Backtesting.Control;
using TomasAI.IFM.Application.MarketData.MarketOutlook;
using TomasAI.IFM.Domain.MarketData.Analytics.FuturesBbSignal.Command.Model;
using TomasAI.IFM.Domain.MarketData.Analytics.FuturesEmaSignal.Command.Model;
using TomasAI.IFM.Domain.MarketData.Analytics.MarketOutlookSnapshot.Model;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Common;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.FuturesBbSignal;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.FuturesEmaSignal;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.FuturesTradeSessionBarSignal;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.ViewModels;
using TomasAI.IFM.Domain.MarketData.Shared.ViewModels;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Shared.MarketData.Definitions;

if(args.Length!=1)throw new ArgumentException("One preparation request JSON required.");
var request=JsonSerializer.Deserialize<MarketOutlookPreparationRequest>(File.ReadAllBytes(args[0]),new JsonSerializerOptions{PropertyNameCaseInsensitive=true})!;
var paths=new[]{request.PayloadPath,request.DailyOhlcPath,request.PrefixFactsPath,Path.Combine(request.OutputDirectory,"presentation-history.json")};
if(Directory.Exists(request.OutputDirectory))throw new InvalidOperationException("Preserve existing preparation outputs");
Directory.CreateDirectory(request.OutputDirectory);
if(File.Exists(paths[3]))throw new InvalidOperationException("Existing preparation output preserved.");
var json=BacktestingPreparedConfigurationValidation.Json;
var p=JsonSerializer.Deserialize<BacktestingPreparedSessionPayload>(File.ReadAllBytes(paths[0]),json)??throw new InvalidDataException("Payload missing");
var source=p.CausalSource??throw new InvalidDataException("Authentic causal source required");
var rawBytes=File.ReadAllBytes(paths[1]);using var daily=JsonDocument.Parse(rawBytes);
using var prefix=JsonDocument.Parse(File.ReadAllBytes(paths[2]));var pf=prefix.RootElement.GetProperty("prefix");
if(DateOnly.Parse(prefix.RootElement.GetProperty("date").GetString()!)!=p.SessionDate||prefix.RootElement.GetProperty("contract").GetString()!=source.Contract||prefix.RootElement.GetProperty("asOfAvailableNs").GetInt64()>source.Trades[0].AvailableNs)throw new InvalidDataException("Prefix source mismatch or future evidence");
var history=daily.RootElement.GetProperty("bars").EnumerateArray().Where(b=>DateOnly.Parse(b.GetProperty("valueDate").GetString()!)<p.SessionDate).OrderBy(b=>b.GetProperty("valueDate").GetString()).ToArray();
if(history.Length<200)throw new InvalidDataException("At least 200 genuine prior daily price observations required");
var series=MarketSeriesIdentity.ForFuturesSeries(new("ES","LegacyResearch.SourceSessionContract.v1","Unadjusted",1));
DateTimeOffset Utc(long ns)=>DateTimeOffset.UnixEpoch.AddTicks(ns/100);
decimal Dec(JsonElement e,string name)=>decimal.Parse(e.GetProperty(name).GetString()!,CultureInfo.InvariantCulture);
FuturesTradeSessionBarReadModel Bar(DateOnly date,string contract,long start,long end,long available,decimal open,decimal high,decimal low,decimal close,long ordinal,bool complete)=>new(){
 MarketSeriesIdentity=series,ObservationId=FuturesTradeSessionBarId.Create(series,TimeFrameType.Daily,Utc(end),ordinal),ContractId=contract,ValueDate=date,TimeFrame=TimeFrameType.Daily,
 IntervalStartUtc=Utc(start),IntervalEndUtc=Utc(end),FirstMarketEventUtc=Utc(start),LastMarketEventUtc=Utc(end-100),CalculatedAtUtc=Utc(available),
 Open=open,High=high,Low=low,Close=close,Volume=0,TradeCount=0,PriceVolumeSum=0,FirstSourceSequence=ordinal,LastSourceSequence=ordinal,SchemaVersion=1,
 CalculationVersion="HistoricalOriginalRawPriceDailyOHLC.PriceOnly.UnadjustedOriginalContractRoster.v1",CalculationMethod=MarketSignalCalculationMethod.NormalizedHistoricalAggregate,IsComplete=complete,IsValid=true};
FuturesEmaAccumulatorCheckpoint? emaCheckpoint=null;FuturesBbAccumulatorCheckpoint? bbCheckpoint=null;FuturesBbSignalReadModel? priorBb=null;
var bb=ImmutableArray.CreateBuilder<BacktestingPreparedBollingerObservation>();long seq=0;
foreach(var row in history){var available=row.GetProperty("availableNs").GetInt64();if(available>=source.Trades[0].AvailableNs)throw new InvalidDataException("Prior history not available before selected source");
 var b=Bar(DateOnly.Parse(row.GetProperty("valueDate").GetString()!),row.GetProperty("contract").GetString()!,row.GetProperty("startNs").GetInt64(),row.GetProperty("lastEventNs").GetInt64()+100,available,Dec(row,"open"),Dec(row,"high"),Dec(row,"low"),Dec(row,"close"),++seq,true);
 var e=FuturesEmaAccumulator.Apply(emaCheckpoint,b);emaCheckpoint=e.FuturesEmaCheckpoint;
 if(e.FuturesEmaSignal is{} es){var v=FuturesBbAccumulator.Apply(bbCheckpoint,b,es);bbCheckpoint=v.FuturesBbCheckpoint;priorBb=v.FuturesBbSignal;
 if(priorBb?.Upper20 is not null)bb.Add(new(available,priorBb));}
}
if(emaCheckpoint is null||bbCheckpoint is null||priorBb is null)throw new InvalidDataException("Daily baseline unavailable");
decimal open=Dec(pf,"open"),high=Dec(pf,"high"),low=Dec(pf,"low");long volume=pf.GetProperty("volume").GetInt64();
var extras=new PreparedTechnicalInputs(request,p);
var outlook=ImmutableArray.CreateBuilder<BacktestingPreparedOutlookObservation>();long lastBucket=long.MinValue;
for(var i=0;i<source.Trades.Length;i++){
 var trade=source.Trades[i];extras.Advance(trade);high=Math.Max(high,trade.Price);low=Math.Min(low,trade.Price);volume=checked(volume+trade.Quantity);
 var bucket=trade.EventNs/15_000_000_000L;if(bucket==lastBucket&&i!=source.Trades.Length-1)continue;lastBucket=bucket;
 var at=Utc(trade.AvailableNs);var b=Bar(p.SessionDate,source.Contract,pf.GetProperty("firstEventNs").GetInt64(),trade.EventNs+100,trade.AvailableNs,trade.Price,trade.Price,trade.Price,trade.Price,trade.OriginalSourceOrdinal,false)with{Volume=trade.Quantity,TradeCount=1,PriceVolumeSum=trade.Price*trade.Quantity};
 var ep=FuturesEmaAccumulator.Apply(emaCheckpoint,b).FuturesEmaSignal!;
 var bp=FuturesBbAccumulator.Apply(bbCheckpoint,b,ep).FuturesBbSignal!;
 ep=ep with{IsProvisional=true,BaselineValueDate=priorBb.Metadata.ValueDate,LivePriceAsOfUtc=Utc(trade.EventNs)};
 bp=bp with{IsProvisional=true,BaselineValueDate=priorBb.Metadata.ValueDate,LivePriceAsOfUtc=Utc(trade.EventNs)};
 var position=new MarketOutlookSourcePosition(Guid.Empty,trade.OriginalSourceOrdinal,Utc(trade.EventNs).UtcDateTime);
 var state=new MarketOutlookInputState{EntityId=new(source.Contract,p.SessionDate),CurrentEsPrice=trade.Price,MarketDataAsOfUtc=Utc(trade.EventNs).UtcDateTime,
 FuturesEodData=new(){ContractId=source.Contract,Symbol="ES",ValueDate=p.SessionDate,OpenPrice=open,HighPrice=high,LowPrice=low,ClosePrice=trade.Price,Volume=volume},
 FuturesEmaSignal=ep,FuturesBbSignal=bp,PriorDailyBbStandardDeviation=priorBb.StandardDeviation20,FeedHealth="Healthy",FeedHealthReason="Prepared original historical observations; no live feed started.",
 Positions=ImmutableDictionary<MarketOutlookComponentType,MarketOutlookSourcePosition>.Empty.Add(MarketOutlookComponentType.EsTrade,position)};
 state=extras.Apply(state,trade);
 var five=extras.FiveMinuteAt(trade);
 var result=extras.Finish(MarketOutlookComposer.Compose(state,MarketOutlookRefreshTrigger.EsTrade,at.UtcDateTime,ep,bp,five),state,trade);
 outlook.Add(new(trade.AvailableNs,result));bb.Add(new(trade.AvailableNs,bp));
}
var provenance=new BacktestingPreparedProvenance("OriginalResearchDailyPriceOHLCAndSelectedRawTrades",Convert.ToHexStringLower(SHA256.HashData(rawBytes)),"Production.SeededFiveMinuteTechnical.ExactSessionVwap.SourceNative.MarketOutlookComposer.v2",true,"Original research contract roster, unadjusted; prior daily availability next UTC midnight; historical daily input is price-only, current-day OHLCV from original CSV prefix and selected trades. Normal seeded five-minute technical inputs, exact session price-volume and original source-only native ITI publications attached; explicit selected clock provenance retained. Current provisional observations available only at original trade availability.");
var presentation=new BacktestingPreparedPresentationHistory(provenance,outlook.ToImmutable(),bb.ToImmutable());
File.WriteAllBytes(paths[3],JsonSerializer.SerializeToUtf8Bytes(presentation,json));
File.WriteAllBytes(Path.Combine(request.OutputDirectory,"coverage.json"),JsonSerializer.SerializeToUtf8Bytes(extras.Coverage(presentation),json));
Console.WriteLine(JsonSerializer.Serialize(new{Prepared=true,p.SessionDate,HistoryRows=history.Length,Outlook=outlook.Count,Bollinger=bb.Count,DailyBaseline=priorBb.Metadata.ValueDate,UsedNormalBackendCalculators=true,NoStrategyOrFinancialExecution=true,Output=paths[3]},json));
