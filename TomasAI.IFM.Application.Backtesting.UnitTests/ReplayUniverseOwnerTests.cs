using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using NSubstitute;
using TomasAI.IFM.Application.Backtesting.Control;
using TomasAI.IFM.Application.Backtesting.MarketData;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.Backtesting.Trading;
using TomasAI.IFM.Application.MarketData.Databento;
using TomasAI.IFM.Application.MarketData.Databento.Resiliency;
using TomasAI.IFM.Application.MarketData.Contracts;
using TomasAI.IFM.Application.MarketData.TradeStrategySymbols;
using TomasAI.IFM.Application.MarketData.Contracts.Historical;
using TomasAI.IFM.Application.MarketData.Databento.Historical;
using TomasAI.IFM.Application.MarketData.Historical;
using TomasAI.IFM.Application.MarketData.Pricing;
using TomasAI.IFM.Application.MarketData.Rust.Delivery;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.TickAggregation;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.TickAggregation.Events;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Framework.MarketData.DataBento;
using TomasAI.IFM.Framework.MarketData.DataBento.TickAggregation.Contracts;
using TomasAI.IFM.Framework.MarketData.TickAggregation;
using TomasAI.IFM.Framework.TradeBroker.InteractiveBrokers.Emulator.Engine;
using TomasAI.IFM.Shared.MarketData.Contracts.TickAggregation;

namespace TomasAI.IFM.Application.Backtesting.UnitTests;

/// <summary>Actual composed owner, Rust processes/DBN decoder/books/reference mapper and ordinary contract authority.
/// Inputs and publication transport are controlled. No workflow, database, order, or full trading lifecycle runs.</summary>
public sealed class ReplayUniverseOwnerTests
{
    sealed class UniverseFactAttribute : FactAttribute
    { public UniverseFactAttribute() { if (Environment.GetEnvironmentVariable("IFM_TEST_REPLAY_SESSION_PROCESS") is not { Length: > 0 }
        || Environment.GetEnvironmentVariable("IFM_TEST_NATIVE_REPLAY_LIBRARY") is not { Length: > 0 }) Skip = "Requires isolated native replay artifacts."; } }
    static readonly DateTimeOffset Start = DateTimeOffset.Parse("2026-11-04T14:30:00Z");
    static long Ns(DateTimeOffset at) => (at.UtcTicks-DateTimeOffset.UnixEpoch.UtcTicks)*100;
    static string Sha(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));
    static ReplayLocalFile File(string path) => new(path, new FileInfo(path).Length, Sha(System.IO.File.ReadAllBytes(path)));

    internal sealed class Fixture : IAsyncDisposable
    {
        public readonly string Root = Path.Combine(Path.GetTempPath(), "ifm-universe-owner-"+Guid.NewGuid().ToString("N"));
        public readonly ReplayTimeProvider Clock;
        readonly DateTimeOffset businessStart;
        public readonly List<BacktestingFileReplayProcess> Children = [];
        public ReplayEsDataset Dataset = null!;
        readonly int businessSeconds;
        public Fixture(int businessSeconds=2, DateTimeOffset? atUtc=null)
        {
            this.businessSeconds=businessSeconds;
            businessStart=atUtc??Start;
            Clock=new(businessStart.AddSeconds(businessSeconds>2?-60:-10),new(Guid.NewGuid(),1));
            Directory.CreateDirectory(Root);
            var es = Input("GLBX.MDP3", "ES20261218", "ESZ6", 42, 1, 250_000_000, 50, 7400m);
            // Deliberately reuse instrument 42 on another dataset; lane/source/publisher qualification is mandatory.
            var front = Input("XCBF.PITCH", "VX20261118", "VXX6", 42, 2, 50_000_000, 1000, 20m);
            var second = Input("XCBF.PITCH", "VX20261216", "VXZ6", 44, 2, 50_000_000, 1000, 21m);
            Dataset = new(2, File(Environment.GetEnvironmentVariable("IFM_TEST_NATIVE_REPLAY_LIBRARY")!), es.OriginalDefinitions, es.Definitions,
                es.OriginalWarmup, es.Warmup, es.MarketArchives, es.Contract, es.ProviderSymbol, es.Instrument, es.Publisher,
                new(2026,11,4), Clock.GetUtcNow(), businessStart, businessStart.AddSeconds(businessSeconds), ReplayExecutable: File(Environment.GetEnvironmentVariable("IFM_TEST_REPLAY_SESSION_PROCESS")!),
                CompanionFutures: [front, second]);
        }
        public BacktestingFileReplayProcess Child(MarketDataLane lane)
        {
            var child = new BacktestingFileReplayProcess(Dataset.ReplayExecutable!, Root, Clock.Identity.RunId, 1, Clock.WorkerGenerationId,
                Dataset.ValueDate, Clock.GetUtcNow(), TimeSpan.FromSeconds(20), lane: (uint)lane);
            Children.Add(child); return child;
        }
        ReplayLocalFile Write(string name, byte[] bytes)
        { var path = Path.Combine(Root,name); System.IO.File.WriteAllBytes(path,bytes); return new(path,bytes.Length,Sha(bytes)); }
        ReplayCompanionFuture Input(string dataset, string contract, string symbol, uint instrument, ushort publisher, long tick, int multiplier, decimal price)
        {
            var expiry = DateOnly.ParseExact(contract[2..],"yyyyMMdd");
            var original = Write(contract+"-definition.json", JsonSerializer.SerializeToUtf8Bytes(new {
                hd = new { rtype=19,publisher_id=publisher,instrument_id=instrument,ts_event=Ns(businessStart.AddMinutes(-1)).ToString() },
                ts_recv=Ns(businessStart.AddMinutes(-1)).ToString(),raw_symbol=symbol,asset=contract[..2],instrument_class="F",security_update_action="A",underlying_id=0,
                contract_multiplier=multiplier,min_price_increment=tick.ToString(),currency="USD",exchange=dataset=="GLBX.MDP3"?"XCME":"XCBF",
                maturity_year=expiry.Year,maturity_month=expiry.Month,maturity_day=expiry.Day,unit_of_measure="IPNT",
                unit_of_measure_qty=((long)multiplier*1_000_000_000).ToString(),display_factor="1000000000",
                min_price_increment_amount=(tick*multiplier).ToString(),expiration=Ns(new(expiry.ToDateTime(new(15,30)),TimeSpan.Zero)).ToString() }));
            var prepared = Write(contract+"-prepared-def.jsonl", Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new {
                Version=1,Dataset=dataset,SourceSha256=original.Sha256,Ordinal=1,Json=System.IO.File.ReadAllText(original.Path) })+"\n"));
            var bars = Enumerable.Range(0,250).Select(minute => JsonSerializer.Serialize(new { hd=new {rtype=33,publisher_id=publisher,instrument_id=instrument,
                ts_event=Ns(businessStart.AddMinutes(-250+minute)).ToString()},open=(price*1_000_000_000).ToString(),high=(price*1_000_000_000).ToString(),
                low=(price*1_000_000_000).ToString(),close=(price*1_000_000_000).ToString(),volume="17" })).ToArray();
            var originalBars = Write(contract+"-bars.json", Encoding.UTF8.GetBytes(string.Join('\n',bars)));
            var seed = Write(contract+"-seeds.jsonl", Encoding.UTF8.GetBytes(string.Concat(bars.Select((bar,index)=>JsonSerializer.Serialize(new {
                Version=1,Dataset=dataset,SourceSha256=originalBars.Sha256,Ordinal=index+1,Json=bar })+"\n"))));
            var raw = Write(contract+".dbn", Dbn(dataset,instrument,publisher,price,tick,businessSeconds,businessStart));
            var source = dataset=="GLBX.MDP3"?1u:contract=="VX20261118"?2u:3u;
            return new(original,new(dataset,original.Sha256,prepared.Path,prepared.Bytes,prepared.Sha256),originalBars,
                new(dataset,originalBars.Sha256,seed.Path,seed.Bytes,seed.Sha256,contract,symbol,instrument,publisher,businessStart.AddMinutes(-250),Start,
                    MinimumPriceIncrementNanounits:tick), [new(contract,source,raw.Path,raw.Bytes,raw.Sha256,businessStart.AddSeconds(businessSeconds>2?-60:-10),businessStart.AddSeconds(businessSeconds))],
                contract,symbol,instrument,publisher);
        }
        static byte[] Dbn(string name,uint instrument,ushort publisher,decimal price,long tick,int businessSeconds,DateTimeOffset businessStart)
        {
            using var bytes = new MemoryStream(); using var writer = new BinaryWriter(bytes);
            writer.Write("DBN\x03"u8);writer.Write(120u);var dataset=new byte[16];Encoding.ASCII.GetBytes(name).CopyTo(dataset,0);writer.Write(dataset);
            writer.Write((ushort)2);writer.Write(1ul);writer.Write(ulong.MaxValue);writer.Write(0ul);writer.Write((byte)255);writer.Write((byte)0);writer.Write((byte)0);
            writer.Write((ushort)71);writer.Write(new byte[53]);for(var i=0;i<5;i++)writer.Write(0u);
            uint ordinal=0;
            foreach(var second in businessSeconds==2?new[]{-9,-1,1}:new[]{-9,-1}.Concat(Enumerable.Range(1,businessSeconds-1)))
            {
                var ns=Ns(businessStart.AddSeconds(second));var quoteShift=businessSeconds==3&&second>0?tick:0;var eventNs=businessSeconds>2&&second==60?ns-30_000_000_000:ns;var value=(long)(price*1_000_000_000);
                writer.Write((byte)92);writer.Write((byte)10);writer.Write(publisher);writer.Write(instrument);writer.Write((ulong)(eventNs-2));writer.Write(value);writer.Write(2u);
                writer.Write((byte)'T');writer.Write((byte)'B');writer.Write((byte)128);writer.Write((byte)0);writer.Write((ulong)(ns-1));writer.Write(0);writer.Write(++ordinal);
                for(var level=0;level<10;level++){writer.Write(value-tick+quoteShift);writer.Write(value+quoteShift);writer.Write(5u);writer.Write(7u);writer.Write(1u);writer.Write(1u);}
            }
            return bytes.ToArray();
        }
        public async ValueTask DisposeAsync()
        { foreach(var child in Children)await child.DisposeAsync(); Directory.Delete(Root,true); }
    }

    [UniverseFact]
    public async Task Composed_owner_decodes_original_es_and_two_vx_files_and_joins_all_native_lanes()
    {
        await using var f = new Fixture(); var barrier=new ReplayCausalBarrier(f.Clock.Identity);var registry=new ReplayCausalWorkRegistry(f.Clock,barrier);
        var brokerClock=new BacktestingEmulatorClock(f.Clock); var store=new InMemoryEmulatorLedgerStore();
        var ledger=new EmulatorLedger(brokerClock.CreateScenario("CONTROLLED-UNIVERSE",50000,1,TimeSpan.FromSeconds(2)),brokerClock,store);
        var publisher=Substitute.For<IReplayTickAggregationEventPublisher>();publisher.BusinessClock.Returns(f.Clock);publisher.JoinsSourceFrame.Returns(true);publisher.IsRunning.Returns(true);
        var delivered=new List<string>();
        var held=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        async Task Publish(NSubstitute.Core.CallInfo call)
        {
            var packet=call.Arg<FuturesTickQuoteDataChangedEvent>();
            delivered.Add(packet.Dataset+"/"+packet.InstrumentId);call.Arg<ITickQuoteBufferLease>().Dispose();
            if(f.Clock.GetUtcNow()>Start&&packet.Dataset=="GLBX.MDP3") {held.TrySetResult();await release.Task;}
        }
        publisher.PublishAsync(Arg.Any<FuturesTickQuoteDataChangedEvent>(),Arg.Any<ITickQuoteBufferLease>(),Arg.Any<CancellationToken>())
            .Returns(call=>new ValueTask(Publish(call)));
        using var pool=new TickQuoteBufferPool([(1,16)]); var ready=false;var initialized=true;
        using var references=new ReplayReferenceDataTests.Fixture();var referenceSource=new ReplayReferenceData(references.Package,f.Clock);
        using var pricing=new TreasuryPricingProvider(referenceSource,f.Clock);
        var referenceBinding=new ReplayReferenceServiceBinding(referenceSource,token=>pricing.GetAsync(f.Clock.GetUtcNow(),0,
            references.Package.TreasuryPublications,references.Package.TreasuryConvention,token));
        using var history=new ReplayHistoricalProviderTests.Fixture();
        var historyProvider=new ReplayHistoricalProvider(history.Root,[history.Input],f.Clock,new(f.Clock.Identity.RunId,1,Path.Combine(f.Root,"historical")));
        var historyOptions=new DatabentoHistoricalOptions {SeriesProfiles=history.Options.SeriesProfiles,MaximumBatchRecords=1,StagingRoot=Path.Combine(f.Root,"historical","staging")};
        var historicalApi=new DatabentoHistoricalApi(historyProvider,new ConfiguredHistoricalSeriesRequestResolver(historyOptions,history.Calendar),
            history.Calendar,historyOptions,f.Clock);
        var historyStates=Substitute.For<IHistoricalDataLoaderStore>();
        var historyLoader=new HistoricalDataLoader(historicalApi,historyStates,Substitute.For<IHistoricalObservationStore>(),
            new NullHistoricalReplayPublisher(),history.Calendar,f.Clock);
        ReplayEsMarketDataOwner? current=null;
        var definitionStore=Substitute.For<IInstrumentDefinitionStore>();
        var products=new List<TradeStrategyProduct>();
        definitionStore.PublishAsync(Arg.Any<InstrumentDefinitionSnapshot>(),Arg.Any<IReadOnlyCollection<TradeStrategyProduct>>(),Arg.Any<CancellationToken>())
            .Returns(call=>{products.AddRange(call.Arg<IReadOnlyCollection<TradeStrategyProduct>>());return Task.CompletedTask;});
        using var refresh=new InstrumentDefinitionRefresh(new ReplayInstrumentDefinitionProvider(()=>current!.PreparedUniverseDefinitions,f.Clock),definitionStore,
            new(){FeedOptions=DatabentoFeedOptions.ForProfile(FeedDeploymentProfile.Development,"GLBX.MDP3"),TradeStrategySymbolDatasets=["GLBX.MDP3","XCBF.PITCH"],Contracts=[]},f.Clock);
        var state=new InMemoryMarketDataServiceStore();var registrations=new DatabentoContractRegistrationRegistry([],new(){ FeedOptions=DatabentoFeedOptions.ForProfile(FeedDeploymentProfile.Development,"GLBX.MDP3"),Contracts=[] });
        await using var owner=await ReplayEsMarketDataOwner.PrepareAsync(f.Dataset,f.Clock,barrier,registry,publisher,pool,Substitute.For<ITickLiveEventSink>(),
            ledger,brokerClock,()=>ready,TimeSpan.FromSeconds(2),TimeSpan.FromSeconds(20),default,new(state,registrations),initializationReady:()=>initialized,
            replayNativeServices:f.Child(MarketDataLane.FuturesGlbx),nativeLaneFactory:lane=>f.Child(lane),referenceRefresh:()=>refresh,
            referenceData:referenceBinding,historical:new(()=>historicalApi,()=>historyLoader));
        current=owner;
        var catalog=await owner.Api.RefreshInstrumentDefinitionsAsync();
        Assert.Equal(3,catalog.RecordCount);Assert.Equal(new[]{"GLBX.MDP3","XCBF.PITCH"},catalog.Datasets);
        Assert.Equal(new[]{"ES","VX"},products.Select(product=>product.Symbol).Order().ToArray());
        Assert.Null(Assert.Single(await owner.Api.ReadEconomicCalendarAsync(f.Dataset.ValueDate,f.Dataset.ValueDate,["US"])).Actual);
        Assert.Equal(new DateOnly(2026,11,3),(await owner.Api.ReadTreasuryCurveAsync(f.Dataset.ValueDate))!.ValueDate);
        Assert.Single(await owner.Api.ReadTreasuryCurvesAsync(new(2026,11,3),f.Dataset.ValueDate));
        Assert.True((await owner.Api.WarmTreasuryPricingAsync()).Succeeded);
        Assert.Equal(history.ProviderRequest.EndUtc,await owner.Api.GetHistoricalAvailableEndAsync(history.Request));
        Assert.Equal(2,(await owner.Api.EstimateHistoricalAsync(history.Request)).EstimatedRecords);
        Assert.Equal(HistoricalDataLoaderStatus.Completed,(await owner.Api.LoadHistoricalAsync(history.Request)).Status);
        Assert.Empty(delivered);Assert.Equal(Start,f.Clock.GetUtcNow());Assert.Equal(6ul,owner.InitialHistoryInputs);
        var contracts=await owner.Api.PrepareSessionAsync(f.Dataset.ValueDate);
        RequiredFuturesContractSet.EsAndVx.Require(contracts,f.Clock);
        Assert.Equal(3,(await state.ListAssignmentsAsync()).Count);
        Assert.True(owner.Api.TryGetOnTheRunFuturesContract("VX",out var front));Assert.Equal("VX20261118",front.ContractId);
        Assert.True(owner.Api.TryGetFuturesTermStructureContracts("VX",out _));
        Assert.Equal(48,(await owner.Api.ReadIndicatorSeedBarsAsync("VX20261118",TimeFrameType.FiveMinutes)).Length);
        var admissions=new DatasetWorkerAdmissionRegistry();
        foreach(var dataset in new[]{"GLBX.MDP3","XCBF.PITCH"})
        {var identity=new DatasetWorkerAdmission(dataset,f.Dataset.ValueDate,f.Clock.Identity.RunId,f.Clock.WorkerGenerationId,7);admissions.Admit(identity);owner.BindDatasetAdmission(admissions,identity);}
        await owner.Api.StartAsync(f.Dataset.ValueDate);
        var backend=await owner.Api.GetBackendStatusAsync();Assert.True(backend.Ready);
        Assert.All(backend.Datasets,dataset=>{Assert.Equal(f.Clock.Identity.RunId,dataset.WorkerInstanceId);Assert.Equal(7,dataset.ManifestRevision);Assert.True(dataset.Healthy);});
        Assert.Equal(f.Children[0].ProcessIdentity.ProcessId,backend.Datasets.Single(dataset=>dataset.Dataset=="GLBX.MDP3").ProcessId);
        Assert.Equal(f.Children[1].ProcessIdentity.ProcessId,backend.Datasets.Single(dataset=>dataset.Dataset=="XCBF.PITCH").ProcessId);
        var snapshot=await owner.Api.GetBackendReadSnapshotAsync();
        var repeated=await owner.Api.GetBackendReadSnapshotAsync();
        Assert.Equal(MessagePack.MessagePackSerializer.Serialize(snapshot),MessagePack.MessagePackSerializer.Serialize(repeated));
        Assert.Equal(2,snapshot.Manifests.Length);Assert.Equal(3,snapshot.Contracts.Length);
        Assert.Equal(3,snapshot.CurrentValues.Count(value=>value.Kind==TomasAI.IFM.Application.MarketData.Databento.Workers.DatasetPublicationKind.MarketPrice));
        Assert.Empty(delivered);Assert.Equal(6ul,owner.InitialHistoryInputs);Assert.Equal(Start,f.Clock.GetUtcNow());
        var mirror=new TomasAI.IFM.Application.MarketData.Remote.MarketDataReadMirror(Substitute.For<IOptionChainCache>(),f.Clock);
        Assert.True(mirror.Apply(repeated));Assert.True(mirror.TryGetFuturesTermStructureContracts("VX",out var copiedPair));
        Assert.Equal("VX20261118",copiedPair.Front.ContractId);
        Assert.True(mirror.TryGetLastTickPrice("VX20261118",out var vxFrontCopy));Assert.Equal(20m,vxFrontCopy.Trade!.Value.LastPrice);
        Assert.True(mirror.TryGetLastTickPrice("VX20261216",out var vxSecondCopy));Assert.Equal(21m,vxSecondCopy.Trade!.Value.LastPrice);
        Assert.True(mirror.TryGetLastTickPrice("ES20261218",out var esCopy));
        Assert.True(owner.Api.TryGetLastTickPrice("ES20261218",out var esOriginal));
        // LocalReceivedAtUtc is deliberately process-local and excluded by the existing wire contract.
        Assert.Equal(MessagePack.MessagePackSerializer.Serialize(esOriginal),MessagePack.MessagePackSerializer.Serialize(esCopy));
        Assert.Equal(esOriginal.Quote!.Value.EventTimestamp,esCopy.Quote!.Value.EventTimestamp);
        snapshot.CurrentValues[0].Payload[0]^=255;
        Assert.Equal(MessagePack.MessagePackSerializer.Serialize(repeated),MessagePack.MessagePackSerializer.Serialize(await owner.Api.GetBackendReadSnapshotAsync()));
        var frame=barrier.BeginFrame(f.Clock.Identity,1);
        using(registry.EnterRoot(frame))await owner.PublishInitializationAsync(frame,default);
        frame.CompleteAfterDurableEffectsRegistered();await barrier.WaitForQuiescenceAsync(default);
        Assert.Equal(new[]{"GLBX.MDP3/42","XCBF.PITCH/42","XCBF.PITCH/44"},delivered.Distinct().Order().ToArray());
        ready=true;var running=owner.RunAsync(TimeSpan.FromSeconds(5),TimeSpan.FromSeconds(20),default);
        try
        {
            await held.Task.WaitAsync(TimeSpan.FromSeconds(3));Assert.False(running.IsCompleted);Assert.Equal(Start.AddSeconds(1),f.Clock.GetUtcNow());
            Assert.True(owner.Api.TryGetLastTickPrice("VX20261118",out var unchanged));Assert.True(unchanged.Trade!.Value.EventTimestamp<Start);
        }
        finally{release.TrySetResult();}
        var replay=await running.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.Equal(3,replay.InputFrames);Assert.Equal(Start.AddSeconds(2),f.Clock.GetUtcNow());Assert.Equal(0,barrier.OutstandingCount);
        Assert.Equal(20m,await owner.Api.GetFuturesPriceAsync("VX20261118"));Assert.Equal(21m,await owner.Api.GetFuturesPriceAsync("VX20261216"));
        Assert.Empty(store.Load()?.Orders ?? []); // No trading lifecycle is part of this test.
        f.Clock.AdvanceClockTo(f.Clock.GetUtcNow().AddSeconds(5));
        Assert.True((await owner.Api.GetBackendStatusAsync()).Ready); // Native owners are still alive, although their quotes are stale.
        Assert.False(owner.Api.GetFuturesMarketHealth("ES20261218").Healthy);
        Assert.True(mirror.Apply(await owner.Api.GetBackendReadSnapshotAsync()));
        await f.Children[0].DisposeAsync();
        Assert.False((await owner.Api.GetBackendStatusAsync()).Datasets.Single(dataset=>dataset.Dataset=="GLBX.MDP3").Healthy);
        Assert.False(owner.Api.GetFuturesMarketHealth("ES20261218").Healthy);
        var identities=f.Children.Select(child=>child.ProcessIdentity).ToArray();await owner.DisposeAsync();
        var retired=await owner.Api.GetBackendReadSnapshotAsync();Assert.False(retired.Status.Ready);
        Assert.Empty(retired.CurrentValues);Assert.Empty(retired.Manifests);
        Assert.All(identities,identity=>Assert.Equal(TomasAI.IFM.Application.HostLifecycle.StackOwnership.ProcessIdentityStatus.Missing,
            new TomasAI.IFM.Application.HostLifecycle.StackOwnership.StackProcessInspector().Inspect(identity)));
    }

    [UniverseFact]
    public async Task Misbound_vx_definition_retires_every_child_without_publishing_or_advancing_business_time()
    {
        await using var f=new Fixture();var before=f.Clock.GetUtcNow();var front=f.Dataset.CompanionFutures![0];
        f.Dataset=f.Dataset with { CompanionFutures=[front with {Publisher=999,Warmup=front.Warmup with {Publisher=999}},f.Dataset.CompanionFutures[1]] };
        var barrier=new ReplayCausalBarrier(f.Clock.Identity);var registry=new ReplayCausalWorkRegistry(f.Clock,barrier);
        var clock=new BacktestingEmulatorClock(f.Clock);var ledger=new EmulatorLedger(clock.CreateScenario("CONTROLLED-UNIVERSE",50000,1,TimeSpan.FromSeconds(2)),clock);
        var publisher=Substitute.For<IReplayTickAggregationEventPublisher>();publisher.BusinessClock.Returns(f.Clock);publisher.JoinsSourceFrame.Returns(true);publisher.IsRunning.Returns(true);
        using var pool=new TickQuoteBufferPool([(1,16)]);
        await Assert.ThrowsAsync<InvalidDataException>(()=>ReplayEsMarketDataOwner.PrepareAsync(f.Dataset,f.Clock,barrier,registry,publisher,pool,
            Substitute.For<ITickLiveEventSink>(),ledger,clock,()=>false,TimeSpan.FromSeconds(2),TimeSpan.FromSeconds(20),default,
            replayNativeServices:f.Child(MarketDataLane.FuturesGlbx),nativeLaneFactory:lane=>f.Child(lane)));
        Assert.Equal(before,f.Clock.GetUtcNow());Assert.DoesNotContain(publisher.ReceivedCalls(),call=>call.GetMethodInfo().Name=="PublishAsync");
        Assert.Equal(2,f.Children.Count);
        Assert.All(f.Children,child=>Assert.Equal(TomasAI.IFM.Application.HostLifecycle.StackOwnership.ProcessIdentityStatus.Missing,
            new TomasAI.IFM.Application.HostLifecycle.StackOwnership.StackProcessInspector().Inspect(child.ProcessIdentity)));
    }
}
