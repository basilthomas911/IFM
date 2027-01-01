using System.Runtime.CompilerServices;
using TomasAI.IFM.Application.Backtesting.MarketData;
using TomasAI.IFM.Application.MarketData.Contracts.Historical;
using TomasAI.IFM.Application.MarketData.Rust.Replay;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.ViewModels;

namespace TomasAI.IFM.Application.Backtesting.Replay;

/// <summary>Reads original SDK-decoded trades only from the exact applied native source prefix.
/// Seed OHLCV is never expanded into trades. Missing raw coverage fails explicitly.</summary>
public sealed class ReplayRawFuturesArchiveReader(IReplayMarketInputSource source, ReplayTimeProvider clock,
    ReplayCausalBarrier barrier, IMarketSessionCalendar calendar, string contract, DateOnly valueDate,
    uint instrument, ushort publisher, IReadOnlyCollection<uint> nativeSources,
    DateTimeOffset coverageStart, DateTimeOffset coverageEnd, ReplayInitialHistoryReceipt initialHistory)
{
    readonly (DateTimeOffset From,DateTimeOffset Until) primed=initialHistory.RequireRawReadPrefix(clock,source.SourceBindings);
    readonly object gate = new();
    readonly SemaphoreSlim readGate=new(1,1);
    readonly Dictionary<uint,ulong> applied = [];
    long queries, rows;
    public object Evidence => new { Contract=contract,ValueDate=valueDate,CoverageStartUtc=coverageStart,CoverageEndUtc=coverageEnd,
        PrimedFromUtc=primed.From,PrimedExclusiveCut=primed.Until,Queries=Interlocked.Read(ref queries),Rows=Interlocked.Read(ref rows),
        AppliedHeads=Snapshot(),OriginalTradeFieldsPreserved=true,SeedOhlcvExpandedToTrades=false };
    Dictionary<uint,ulong> Snapshot(){lock(gate)return new(applied);}
    /// <summary>Captures the exact applied source prefix for other typed file reads. Equal
    /// availability times do not admit a later source ordinal, and this view never advances.</summary>
    public Func<string,ulong,long,bool> CaptureRecordAdmission()
    {
        if(clock.ReplayFrameId is not{} frame)throw new InvalidOperationException("REPLAY.RAW_READ.FRAME_REQUIRED");
        barrier.RequireFrame(clock.Identity,frame);
        var cut=clock.GetUtcNow();var cutNs=Nanoseconds(cut);var heads=Snapshot();
        var bindings=new Dictionary<string,uint>(source.SourceBindings,StringComparer.Ordinal);
        var allowed=nativeSources.ToHashSet();var from=Nanoseconds(primed.From);var until=Nanoseconds(primed.Until);
        return (sourceId,ordinal,available)=>
        {
            barrier.RequireFrame(clock.Identity,frame);
            if(clock.GetUtcNow()!=cut||clock.ReplayFrameId!=frame)throw new InvalidOperationException("REPLAY.RAW_READ.CUT_CHANGED");
            if(!bindings.TryGetValue(sourceId,out var nativeSource)||!allowed.Contains(nativeSource))
                throw new ReplayNoCoverageException("RawFileAuthenticatedSourceBinding");
            return ordinal!=0&&available<=cutNs&&(available>=from&&available<until
                ||heads.TryGetValue(nativeSource,out var head)&&ordinal<=head);
        };
    }
    /// <summary>Called only after native.Apply succeeds, before its application effects are published.</summary>
    public void ObserveApplied(ReplayMarketFrame raw)
    {
        if(!nativeSources.Contains(raw.Source)||calendar.GetValueDate(clock.GetUtcNow())!=valueDate)return;
        if(clock.ReplayFrameId is not{} frame)throw new InvalidOperationException("REPLAY.RAW_READ.APPLIED_FRAME_REQUIRED");
        barrier.RequireFrame(clock.Identity,frame);
        if(raw.Instrument!=instrument||raw.Publisher!=publisher||raw.Ordinal==0||raw.AvailableNs>Nanoseconds(clock.GetUtcNow()))
            throw new InvalidDataException("REPLAY.RAW_READ.APPLIED_SOURCE_MISMATCH");
        lock(gate){if(applied.TryGetValue(raw.Source,out var previous)&&raw.Ordinal<=previous)
            throw new InvalidDataException("REPLAY.RAW_READ.SOURCE_ORDINAL_REGRESSION");applied[raw.Source]=raw.Ordinal;}
    }
    public async Task<IReadOnlyList<BootstrapTradeRow>> ReadAsync(string requestedContract,DateOnly date,TimeOnly from,TimeOnly through,CancellationToken token)
    {
        List<BootstrapTradeRow> result=[];
        await foreach(var row in StreamAsync(requestedContract,date,from,through,token).ConfigureAwait(false))result.Add(row);
        return result;
    }
    public async IAsyncEnumerable<BootstrapTradeRow> StreamAsync(string requestedContract,DateOnly date,TimeOnly from,TimeOnly through,
        [EnumeratorCancellation] CancellationToken token=default)
    {
        if(clock.ReplayFrameId is not{} frame)throw new InvalidOperationException("REPLAY.RAW_READ.FRAME_REQUIRED");
        barrier.RequireFrame(clock.Identity,frame);
        if(requestedContract!=contract||date!=valueDate||from>through)throw new ReplayNoCoverageException("RawFileContractOrDate");
        var cut=clock.GetUtcNow();var heads=Snapshot();var session=calendar.GetSession(date);
        Interlocked.Increment(ref queries);long selected=0;
        await readGate.WaitAsync(token).ConfigureAwait(false);
        try
        {
        for(var day=session.StartUtc.UtcDateTime.Date;day<=session.EndUtc.UtcDateTime.Date;day=day.AddDays(1))
        {
            var start=new DateTimeOffset(day+from.ToTimeSpan(),TimeSpan.Zero);
            var end=new DateTimeOffset(day+through.ToTimeSpan(),TimeSpan.Zero).AddTicks(1);
            if(start<session.StartUtc)start=session.StartUtc;if(end>session.EndUtc)end=session.EndUtc;
            if(end>cut)end=cut;if(start>=end)continue;
            if(start<coverageStart||start<primed.From||end>coverageEnd)throw new ReplayNoCoverageException("RawFileCompleteIntervalCoverage");
            // Availability is not event time: include every already-applied late record
            // through the captured cut, then select its original event timestamp below.
            var availableEnd=cut.AddTicks(1)<coverageEnd?cut.AddTicks(1):coverageEnd;
            var selectedSource=source is ReplayUniverseInputSource universe
                ? universe.ReadContractRange(contract,start,availableEnd,TimeSpan.FromSeconds(30))
                :source.ReadRange(start,availableEnd,TimeSpan.FromSeconds(30));
            await foreach(var item in selectedSource.WithCancellation(token).ConfigureAwait(false))
            {
                barrier.RequireFrame(clock.Identity,frame);
                if(clock.GetUtcNow()!=cut||clock.ReplayFrameId!=frame)throw new InvalidOperationException("REPLAY.RAW_READ.CUT_CHANGED");
                var raw=item.Payload;
                if(!nativeSources.Contains(raw.Source)||raw.Instrument!=instrument||raw.Publisher!=publisher)continue;
                if((raw.AvailableNs<Nanoseconds(primed.From)||raw.AvailableNs>=Nanoseconds(primed.Until))
                    &&(!heads.TryGetValue(raw.Source,out var head)||raw.Ordinal>head))continue;
                if(raw.AvailableNs>Nanoseconds(cut)||(raw.Presence&2)==0||(raw.TradeFlags&2)!=0||raw.Action!=(byte)'T'
                    ||raw.TradeSize==0||raw.Price<=0||raw.Price==long.MaxValue)continue;
                var at=DateTimeOffset.UnixEpoch.AddTicks(raw.EventNs/100);
                if(at<start||at>=end)continue;
                if(++selected>1_000_000)throw new InvalidDataException("REPLAY.RAW_READ.BOUNDED_WINDOW_EXCEEDED");
                Interlocked.Increment(ref rows);
                yield return new(date,raw.Price/1_000_000_000m,raw.TradeSize,raw.ProviderSequence,raw.EventNs,raw.ReceiveNs,
                    raw.Action,raw.DbnFlags,raw.Instrument,raw.Publisher){AggregationTimeUtc=TimeOnly.FromDateTime(at.UtcDateTime)};
            }
        }
        }
        finally{readGate.Release();}
    }
    static long Nanoseconds(DateTimeOffset at)=>checked((at.UtcTicks-DateTimeOffset.UnixEpoch.UtcTicks)*100);
}
