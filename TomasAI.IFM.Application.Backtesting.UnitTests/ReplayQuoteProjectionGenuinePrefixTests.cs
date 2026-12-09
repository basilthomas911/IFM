using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using TomasAI.IFM.Application.Backtesting.Control;
using TomasAI.IFM.Application.Backtesting.MarketData;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.MarketData.Rust.Delivery;
using TomasAI.IFM.Application.MarketData.Rust.Publication;
using TomasAI.IFM.Application.MarketData.Rust.Replay;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.FuturesMarketPrice.Events;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.TickAggregation;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.TickAggregation.Events;
using TomasAI.IFM.Framework.MarketData.DataBento.TickAggregation.Contracts;
using TomasAI.IFM.Framework.MarketData.TickAggregation;
using TomasAI.IFM.Shared.MarketData.Contracts.TickAggregation;

namespace TomasAI.IFM.Application.Backtesting.UnitTests;

/// <summary>Exact source/projection component parity, not full actor, financial,
/// strategy or profitability qualification. No provider, NATS or database writes.</summary>
public sealed class ReplayQuoteProjectionGenuinePrefixTests
{
    sealed class PrefixFactAttribute:FactAttribute
    {
        public PrefixFactAttribute()
        {
            if(Environment.GetEnvironmentVariable("IFM_QUOTE_PROJECTION_PREFIX_REPORT") is not {Length:>0}
                ||Environment.GetEnvironmentVariable("IFM_TEST_REPLAY_DATASET") is not {Length:>0})
                Skip="Requires explicit bounded genuine prefix component qualification.";
        }
    }
    sealed class Capture:ITickAggregationEventPublisher,ITickLiveEventPublisher
    {
        public readonly List<FuturesTickQuoteData> Quotes=[],Inline=[];
        public readonly List<FuturesTickTradeData> InlineTrades=[];
        public readonly List<TickDataId> Trades=[];
        public int Batches,MaximumBatch;
        public bool IsRunning=>true;
        public ValueTask StartAsync()=>ValueTask.CompletedTask;
        public ValueTask StopAsync()=>ValueTask.CompletedTask;
        public ValueTask DisposeAsync()=>ValueTask.CompletedTask;
        public ValueTask PublishAsync(FuturesMarketPriceUpdatedRealtimeEvent value)
        {if(value.SourceTrade is{} trade)Trades.Add(trade.TickDataId);return ValueTask.CompletedTask;}
        public ValueTask PublishAsync(FuturesTickTradeDataChangedEvent value)=>ValueTask.CompletedTask;
        public ValueTask PublishAsync(FuturesTickQuoteDataChangedEvent value,ITickQuoteBufferLease lease)
        {
            Batches++;MaximumBatch=Math.Max(MaximumBatch,value.QuoteData.Count);
            Quotes.AddRange(value.QuoteData.Buffer.Take(value.QuoteData.Count));lease.Dispose();return ValueTask.CompletedTask;
        }
        public ValueTask PublishAsync(LiveTickQuoteServiceEvent value)
        {Inline.Add(value.Quote);return ValueTask.CompletedTask;}
        public ValueTask PublishAsync(LiveTickTradeServiceEvent value){InlineTrades.Add(value.Trade);return ValueTask.CompletedTask;}
    }
    sealed record Trial(bool Buffered,long Frames,long Acknowledged,int NativePublications,int Quotes,int Trades,
        int InlineQuotes,int Batches,int MaximumBatch,string QuoteSha256,string TradeIdSha256,string InlineSha256,
        string NativeBookSha256,int NativeTradeOutputs,string NativeTradeSourceSha256,string RawTradeSha256,double Seconds,long ManagedAllocatedBytes);

    [PrefixFact]
    public Task ActualPinnedChildPrefixPreservesNativeBookRawRowsTradeIdsAndInlineDelivery()
        =>CompareSource(Environment.GetEnvironmentVariable("IFM_TEST_REPLAY_DATASET")!,5000,false,
            Environment.GetEnvironmentVariable("IFM_QUOTE_PROJECTION_PREFIX_REPORT")!,"GenuinePrefixNativeProjectionComponentOnly");

    sealed class DerivedFactAttribute:FactAttribute
    {
        public DerivedFactAttribute()
        {
            if(Environment.GetEnvironmentVariable("IFM_QUOTE_PROJECTION_DERIVED_SOURCE") is not {Length:>0}
                ||Environment.GetEnvironmentVariable("IFM_QUOTE_PROJECTION_DERIVED_REPORT") is not {Length:>0})
                Skip="Requires the explicitly synthetic offline same-source A/B fixture.";
        }
    }
    [DerivedFact]
    public async Task AllDerivedSyntheticRowsPreserveExactNativeBookRawQuotesTradeIdsAndInlineDelivery()
    {
        var path=Environment.GetEnvironmentVariable("IFM_QUOTE_PROJECTION_DERIVED_SOURCE")!;
        using var proof=JsonDocument.Parse(await File.ReadAllBytesAsync(Path.Combine(Path.GetDirectoryName(path)!,"SYNTHETIC-comparison-provenance-v1.json")));
        Assert.Equal("SyntheticControlledSameSourceProjectionComparison_NotHistoricalReturns",proof.RootElement.GetProperty("Scope").GetString());
        Assert.True(proof.RootElement.GetProperty("MarketSynthetic").GetBoolean());
        var identity=proof.RootElement.GetProperty("Dataset");var raw=await File.ReadAllBytesAsync(path);
        Assert.Equal(identity.GetProperty("Bytes").GetInt64(),raw.Length);
        Assert.Equal(identity.GetProperty("Sha256").GetString(),Convert.ToHexStringLower(SHA256.HashData(raw)));
        var report=Environment.GetEnvironmentVariable("IFM_QUOTE_PROJECTION_DERIVED_REPORT")!;
        var sharedGeneration=Guid.NewGuid();
        var derived=await CompareSource(path,proof.RootElement.GetProperty("DerivedRecords").GetInt32(),true,
            report,"SyntheticControlledDerivedNativeProjectionComponentOnly_NotHistoricalReturns",sharedGeneration);
        var originalRef=proof.RootElement.GetProperty("OriginalDataset");var originalPath=originalRef.GetProperty("Path").GetString()!;
        Assert.Equal(originalRef.GetProperty("Sha256").GetString(),Convert.ToHexStringLower(SHA256.HashData(await File.ReadAllBytesAsync(originalPath))));
        var original=await CompareSource(originalPath,proof.RootElement.GetProperty("OriginalRecords").GetInt32(),true,
            report+".original.json","SyntheticControlledOriginalNativeProjectionComponentOnly_NotHistoricalReturns",sharedGeneration,false);
        Assert.Equal(proof.RootElement.GetProperty("OriginalTradeRecords").GetInt32(),derived[0].NativeTradeOutputs);
        Assert.Equal(original[0].NativeTradeOutputs,derived[0].NativeTradeOutputs);
        Assert.Equal(original[0].NativeTradeSourceSha256,derived[0].NativeTradeSourceSha256);
        Assert.Equal(original[0].RawTradeSha256,derived[0].RawTradeSha256);
        var dataset=JsonSerializer.Deserialize<ReplayEsDataset>(raw)!;var directory=Path.Combine(Path.GetTempPath(),"ifm-derived-range-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(directory);
        try
        {
            await using var child=new BacktestingFileReplayProcess(dataset.ReplayExecutable!,directory,Guid.NewGuid(),1,Guid.NewGuid(),dataset.ValueDate,dataset.InitialHistoryStartUtc,TimeSpan.FromMinutes(2));
            var source=new ReplayMbp10ArchiveSource(child,"GLBX.MDP3",dataset.Instrument,dataset.Publisher,dataset.MarketArchives);
            var initialization=0;var business=0;var quoteOnly=0;var businessTrades=0;long? firstBusiness=null;long? lastInitialization=null;
            await foreach(var row in source.ReadRange(dataset.InitialHistoryStartUtc,dataset.BusinessStartUtc,TimeSpan.FromMinutes(2)))
            {initialization++;lastInitialization=row.AvailabilityNs;Assert.True(ReplayInputMerge.ClockInstant(row.AvailabilityNs)<dataset.BusinessStartUtc);}
            await foreach(var row in source.ReadRange(dataset.BusinessStartUtc,dataset.BusinessExclusiveEndUtc,TimeSpan.FromMinutes(2)))
            {
                business++;firstBusiness??=row.AvailabilityNs;Assert.True(ReplayInputMerge.ClockInstant(row.AvailabilityNs)>=dataset.BusinessStartUtc);
                if(row.Payload.Presence==1)quoteOnly++;if((row.Payload.Presence&2)!=0)businessTrades++;
            }
            var originalQuoteOnly=proof.RootElement.TryGetProperty("OriginalQuoteOnlyRecords",out var originalQuotes)?originalQuotes.GetInt32():0;
            Assert.Equal(proof.RootElement.GetProperty("AddedQuoteOnlyRecords").GetInt32()+originalQuoteOnly,quoteOnly);
            Assert.Equal(proof.RootElement.GetProperty("DerivedRecords").GetInt32(),initialization+business);
            Assert.Equal(proof.RootElement.GetProperty("OriginalTradeRecords").GetInt32(),initialization+businessTrades);
            await File.WriteAllBytesAsync(report+".range.json",JsonSerializer.SerializeToUtf8Bytes(new
            {EvidenceKind="SyntheticControlledActualNativeAndReplayInputMergeRangeProof_NotHistoricalReturns",Initialization=initialization,Business=business,
                AddedQuoteOnlyAdmitted=quoteOnly-originalQuoteOnly,OriginalQuoteOnlyAdmitted=originalQuoteOnly,AllQuoteOnlyAdmitted=quoteOnly,
                BusinessOriginalTrades=businessTrades,FirstBusinessAvailabilityNs=firstBusiness,LastInitializationAvailabilityNs=lastInitialization,
                dataset.BusinessStartUtc,NativeOriginalTradeOutputs=original[0].NativeTradeOutputs,NativeDerivedTradeOutputs=derived[0].NativeTradeOutputs,
                TradeSourceSha256=derived[0].NativeTradeSourceSha256,RawTradeSha256=derived[0].RawTradeSha256,FullHostParityQualified=false},new JsonSerializerOptions{WriteIndented=true}));
        }
        finally{Directory.Delete(directory,true);}
    }

    static async Task<Trial[]> CompareSource(string datasetPath,int expectedRows,bool readAll,string reportPath,string evidenceKind,Guid? fixedGeneration=null,bool requireReduction=true)
    {
        var dataset=JsonSerializer.Deserialize<ReplayEsDataset>(await File.ReadAllBytesAsync(datasetPath))!;
        var archive=dataset.MarketArchives[0];var engine=dataset.ReplayExecutable!;
        var directory=Path.Combine(Path.GetTempPath(),"ifm-projection-prefix-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(directory);
        var run=Guid.NewGuid();var generation=fixedGeneration??Guid.NewGuid();var rows=new List<ReplayMarketFrame>(expectedRows);
        try
        {
            var decodeDirectory=Path.Combine(directory,"decode");Directory.CreateDirectory(decodeDirectory);
            await using(var child=new BacktestingFileReplayProcess(engine,decodeDirectory,run,1,generation,dataset.ValueDate,
                archive.CoverageStartUtc,TimeSpan.FromMinutes(2)))
            await using(var verified=await VerifiedReplayArchive.OpenAsync(archive.Path,archive.Bytes,archive.Sha256,default))
            {
                await foreach(var row in child.ReadReplayMbp10Async(verified.Input,archive.Path,archive.Bytes,archive.Sha256,
                    "GLBX.MDP3",archive.NativeSource,TimeSpan.FromMinutes(2)))
                {
                    if(row.Instrument!=dataset.Instrument||row.Publisher!=dataset.Publisher)continue;
                    rows.Add(row);if(rows.Count>20000)throw new InvalidDataException("Bounded comparison row limit exceeded.");if(!readAll&&rows.Count==expectedRows)break;
                }
            }
            Assert.Equal(expectedRows,rows.Count);
            var trials=new List<Trial>();
            foreach(var buffered in new[]{false,true})
            {
                var trialDirectory=Path.Combine(directory,buffered?"buffered":"immediate");Directory.CreateDirectory(trialDirectory);
                await using var child=new BacktestingFileReplayProcess(engine,trialDirectory,run,1,generation,dataset.ValueDate,
                    ReplayInputMerge.ClockInstant(rows[0].AvailableNs),TimeSpan.FromMinutes(2));
                child.Register(dataset.Instrument,dataset.Publisher,dataset.Contract,250_000_000,true);
                child.RegisterSource(archive.NativeSource,[dataset.Instrument]);child.CompleteWarmup(dataset.Instrument);
                var capture=new Capture();var router=new TickLiveRouter(capture);router.Activate(dataset.Contract);
                using var pool=new TickQuoteBufferPool([(1,4),(512,4)]);
                using var publication=new NativeFuturesPublication(capture,pool,dataset.ValueDate,generation,
                    [(MarketDataLane.FuturesGlbx,new("GLBX.MDP3",dataset.ValueDate,dataset.Publisher,dataset.Instrument,dataset.Contract,AssetTypeId.Futures))],
                    buffered?(ushort)512:(ushort)1,(_,physical)=>physical==generation,router,replayProjection:buffered?new(()=>true):null);
                using var digest=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                using var tradeDigest=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);var nativeTrades=0;
                ulong count=0;var outputs=0;var allocated=GC.GetTotalAllocatedBytes(true);var timer=Stopwatch.StartNew();
                foreach(var row in rows)
                {
                    child.AdvanceClock(ReplayInputMerge.ClockInstant(row.AvailableNs));
                    var raw=row;raw.Sequence=++count;var output=child.Apply(raw);
                    for(var n=0;n<output.Count;n++)
                    {
                        var value=n==0?output.First:output.Second;var exact=new[]{value};
                        digest.AppendData(MemoryMarshal.AsBytes(exact.AsSpan()));outputs++;
                        if(value.Source.Kind==2){var exactTrade=new[]{value.Source};tradeDigest.AppendData(MemoryMarshal.AsBytes(exactTrade.AsSpan()));nativeTrades++;}
                        await publication.ProcessAsync(value);
                    }
                    child.Acknowledge(count);
                }
                await publication.FlushAsync(QuoteEmissionReason.TradeObserved,ReplayInputMerge.ClockInstant(rows[^1].AvailableNs));
                timer.Stop();allocated=GC.GetTotalAllocatedBytes(true)-allocated;
                Assert.Equal(0,publication.PendingQuoteCount);
                if(!buffered&&evidenceKind=="SyntheticControlledDerivedNativeProjectionComponentOnly_NotHistoricalReturns")
                {
                    var lower=dataset.InitializationPublicationStartUtc??throw new InvalidDataException("Explicit initialization publication cutoff required.");
                    var expected=capture.Quotes.Where(quote=>ReplayInputMerge.ClockInstant(Math.Max(quote.EventTimestampNanoseconds,quote.ReceiveTimestampNanoseconds))>=lower
                        &&ReplayInputMerge.ClockInstant(Math.Max(quote.EventTimestampNanoseconds,quote.ReceiveTimestampNanoseconds))<dataset.BusinessExclusiveEndUtc).ToArray();
                    await File.WriteAllBytesAsync(reportPath+".expected-quotes.json",JsonSerializer.SerializeToUtf8Bytes(new
                    {Version=1,Scope="OfflineNativeExpectedApplicationQuoteRows_NotStoredEvidence",SourceManifestSha256=Convert.ToHexStringLower(SHA256.HashData(await File.ReadAllBytesAsync(datasetPath))),
                        dataset.Contract,dataset.ValueDate,Rows=expected},new JsonSerializerOptions{WriteIndented=true}));
                }
                string Hash<T>(T value)=>Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(value)));
                trials.Add(new(buffered,rows.Count,(long)count,outputs,capture.Quotes.Count,capture.Trades.Count,capture.Inline.Count,
                    capture.Batches,capture.MaximumBatch,Hash(capture.Quotes),Hash(capture.Trades),Hash(capture.Inline),
                    Convert.ToHexStringLower(digest.GetHashAndReset()),nativeTrades,Convert.ToHexStringLower(tradeDigest.GetHashAndReset()),Hash(capture.InlineTrades),timer.Elapsed.TotalSeconds,allocated));
            }
            var baseline=trials[0];var candidate=trials[1];
            Assert.Equal(baseline.NativeBookSha256,candidate.NativeBookSha256);
            Assert.Equal(baseline.QuoteSha256,candidate.QuoteSha256);Assert.Equal(baseline.TradeIdSha256,candidate.TradeIdSha256);
            Assert.Equal(baseline.InlineSha256,candidate.InlineSha256);Assert.Equal(baseline.Acknowledged,candidate.Acknowledged);
            if(requireReduction)Assert.True(candidate.Batches<baseline.Batches);Assert.InRange(candidate.MaximumBatch,1,512);
            await File.WriteAllBytesAsync(reportPath,JsonSerializer.SerializeToUtf8Bytes(new
            {EvidenceKind=evidenceKind,TimingQualification="Diagnostic; may be contended; no full-host speedup established",
                EngineSha256=engine.Sha256,ArchiveSha256=archive.Sha256,Policy=ReplayQuoteProjectionPolicy.Version,Trials=trials,
                FinancialParityQualified=false,ActorParityQualified=false,Activated=false},new JsonSerializerOptions{WriteIndented=true}));
            return trials.ToArray();
        }
        finally{Directory.Delete(directory,true);}
    }
}
