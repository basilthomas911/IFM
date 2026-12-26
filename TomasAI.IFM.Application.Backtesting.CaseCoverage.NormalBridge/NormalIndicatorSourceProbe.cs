using System.Globalization;
using TomasAI.IFM.Shared.MarketData.Contracts.Historical;
using System.Text.Json.Nodes;
using TomasAI.IFM.Application.MarketData.Contracts.Historical;
using TomasAI.IFM.Application.MarketData.Databento.Historical;
using TomasAI.IFM.Application.MarketData.Historical;
using TomasAI.IFM.Domain.MarketData.Analytics.FuturesEmaSignal.Command.Model;
using TomasAI.IFM.Domain.MarketData.Analytics.FuturesAtrSignal.Command.Model;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.FuturesEmaSignal;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.FuturesTradeSessionBarSignal;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.ViewModels;

namespace TomasAI.IFM.Application.Backtesting.CaseCoverage;

/// <summary>Read-only original-data replay through unchanged EMA/Wilder models; returns evidence, never a workflow or order input.</summary>
public static class NormalIndicatorSourceProbe
{
    public static JsonObject Calculate(FuturesTradeSessionBarReadModel[] seeds,JsonArray originalTradeMinuteBars,DateTimeOffset cut,string providerSymbol,uint instrument,ushort publisher)
    {
        if(seeds.Length<300||seeds.Any(bar=>bar.TimeFrame!=TimeFrameType.FiveMinutes||!bar.IsValid||!bar.IsComplete||bar.IntervalEndUtc>cut))throw new InvalidDataException("Normal 300 completed five-minute seeds required.");
        FuturesEmaAccumulatorCheckpoint? ema=null;FuturesEmaSignalReadModel? signal=null;FuturesAtrAccumulatorCheckpoint? atr=null;FuturesAtrWilderResult? range=null;
        var values=seeds.ToList();var calendar=new CmeFuturesMarketSessionCalendar();var last=seeds[^1].IntervalEndUtc;var contract=seeds[0].ContractId;
        for(var start=last;start.AddMinutes(5)<=cut;start=start.AddMinutes(5))
        {
            var end=start.AddMinutes(5);var records=new List<HistoricalProviderRecord>();
            foreach(var row in originalTradeMinuteBars)
            {
                var at=DateTimeOffset.UnixEpoch.AddTicks(row!["eventNs"]!.GetValue<long>()/100);if(at<start||at>=end)continue;
                records.Add(new(){Kind=HistoricalProviderRecordKind.Ohlcv,Symbol=providerSymbol,InstrumentId=instrument.ToString(CultureInfo.InvariantCulture),PublisherId=publisher.ToString(CultureInfo.InvariantCulture),EventTimestampUtc=at,Open=row["open"]!.GetValue<long>()/1000000000m,High=row["high"]!.GetValue<long>()/1000000000m,Low=row["low"]!.GetValue<long>()/1000000000m,CloseOrPrice=row["close"]!.GetValue<long>()/1000000000m,VolumeOrSize=row["volume"]!.GetValue<long>()});
            }
            if(records.Count!=5||records.Select(row=>row.EventTimestampUtc).Distinct().Count()!=5)throw new InvalidDataException("Original live minute trade coverage gap before requested cut.");
            values.Add(HistoricalMinuteSeedBarFactory.Create(contract,TimeFrameType.FiveMinutes,new(calendar.GetValueDate(start),start,end),cut,records.OrderBy(row=>row.EventTimestampUtc).ToArray(),false));
        }
        foreach(var bar in values)
        {
            var update=FuturesEmaAccumulator.Apply(ema,bar);ema=update.FuturesEmaCheckpoint;signal=update.FuturesEmaSignal??signal;
            if(FuturesAtrWilderAccumulator.TryApply(bar,14,atr,out var next)){atr=next.Checkpoint;range=next;}
        }
        if(signal is not{IsWarm:true,Ema20:not null,Ema50:not null,Ema200:not null}||range is not{IsWarm:true,AtrValue:>0})throw new InvalidDataException("Normal source models not warm.");
        return new(){["contract"]=contract,["cutUtc"]=cut.ToString("O",CultureInfo.InvariantCulture),["seedBars"]=seeds.Length,["liveCompletedBars"]=values.Count-seeds.Length,
            ["lastIntervalEndUtc"]=values[^1].IntervalEndUtc.ToString("O",CultureInfo.InvariantCulture),["ema20"]=signal.Ema20,["ema50"]=signal.Ema50,["ema200"]=signal.Ema200,["atr14"]=range.AtrValue,
            ["emaWarm"]=true,["atrWarm"]=true,["normalEmaOwner"]=typeof(FuturesEmaAccumulator).FullName,["normalAtrOwner"]=typeof(FuturesAtrWilderAccumulator).FullName,["derivedWorkflowInputInjected"]=false};
    }
}
