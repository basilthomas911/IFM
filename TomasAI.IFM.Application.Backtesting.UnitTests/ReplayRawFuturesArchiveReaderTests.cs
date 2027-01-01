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

using Microsoft.Extensions.Logging.Abstractions;
using TomasAI.IFM.Application.Api.Server.Core.Startup.Application;
using TomasAI.IFM.Application.Backtesting.RunHost;
using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Application.Storage.MarketDataDb;
using TomasAI.IFM.Application.Storage.SecuritiesDb;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Common;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.FuturesTradeSessionBarSignal;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.ViewModels;
using TomasAI.IFM.Domain.MarketData.Shared;
using TomasAI.IFM.Application.MarketData.Remote;

namespace TomasAI.IFM.Application.Backtesting.UnitTests;

public sealed class ReplayRawFuturesArchiveReaderTests
{
    sealed class NativeFactAttribute : TheoryAttribute
    { public NativeFactAttribute(){if(Environment.GetEnvironmentVariable("IFM_TEST_REPLAY_SESSION_PROCESS") is not{Length:>0}
        ||Environment.GetEnvironmentVariable("IFM_TEST_NATIVE_REPLAY_LIBRARY") is not{Length:>0})Skip="Requires isolated native replay artifacts, no financial lifecycle.";} }
    [NativeFact]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Native_minute_advance_restores_normal_seed_reader_from_exact_original_trades_without_Cql_or_orders(bool midnight)
    {
        var start=midnight?new DateTimeOffset(2026,11,4,0,0,0,TimeSpan.Zero):new DateTimeOffset(2026,11,4,14,30,0,TimeSpan.Zero);
        await using var f=new ReplayUniverseOwnerTests.Fixture(62,start);var clock=f.Clock;
        var barrier=new ReplayCausalBarrier(clock.Identity);var registry=new ReplayCausalWorkRegistry(clock,barrier);
        var brokerClock=new BacktestingEmulatorClock(clock);var store=new InMemoryEmulatorLedgerStore();var ledger=new EmulatorLedger(brokerClock.CreateScenario("CONTROLLED-RAW-READ",50000,1,TimeSpan.FromSeconds(2)),brokerClock,store);
        var direct=Substitute.For<IReplayTickAggregationEventPublisher>();direct.BusinessClock.Returns(clock);direct.JoinsSourceFrame.Returns(true);direct.IsRunning.Returns(true);
        direct.PublishAsync(Arg.Any<FuturesTickQuoteDataChangedEvent>(),Arg.Any<ITickQuoteBufferLease>(),Arg.Any<CancellationToken>()).Returns(call=>{call.Arg<ITickQuoteBufferLease>().Dispose();return ValueTask.CompletedTask;});
        using var pool=new TickQuoteBufferPool([(1,16)]);var ready=false;
        var states=new InMemoryMarketDataServiceStore();var registrations=new DatabentoContractRegistrationRegistry([],new(){FeedOptions=DatabentoFeedOptions.ForProfile(FeedDeploymentProfile.Development,"GLBX.MDP3"),Contracts=[]});
        await using var owner=await ReplayEsMarketDataOwner.PrepareAsync(f.Dataset,clock,barrier,registry,direct,pool,Substitute.For<ITickLiveEventSink>(),ledger,brokerClock,
            ()=>ready,TimeSpan.FromSeconds(2),TimeSpan.FromSeconds(30),default,new(states,registrations),initializationReady:()=>true,
            replayNativeServices:f.Child(MarketDataLane.FuturesGlbx),nativeLaneFactory:lane=>f.Child(lane));
        await owner.Api.PrepareSessionAsync(f.Dataset.ValueDate);
        var admissions=new DatasetWorkerAdmissionRegistry();foreach(var dataset in new[]{"GLBX.MDP3","XCBF.PITCH"})
        {var admission=new DatasetWorkerAdmission(dataset,f.Dataset.ValueDate,clock.Identity.RunId,clock.WorkerGenerationId,7);admissions.Admit(admission);owner.BindDatasetAdmission(admissions,admission);}
        await owner.Api.StartAsync(f.Dataset.ValueDate);
        var initial=barrier.BeginFrame(clock.Identity,1);using(registry.EnterRoot(initial))await owner.PublishInitializationAsync(initial,default);
        initial.CompleteAfterDurableEffectsRegistered();await barrier.WaitForQuiescenceAsync(default);
        var contract=(await owner.Api.GetFuturesContractAsync(f.Dataset.Contract))!;
        var series=MarketSeriesIdentity.ForFuturesSeries(new("ES","calendar-front","unadjusted",1));
        var original=owner.HostAdapter.ReadPreparedIndicatorSeedsAt(f.Dataset.Contract,TimeFrameType.OneMinute,clock.GetUtcNow())
            .Select(bar=>bar with{MarketSeriesIdentity=series,ObservationId=FuturesTradeSessionBarId.Create(series,bar.TimeFrame,bar.IntervalEndUtc,bar.LastSourceSequence)}).ToArray();
        var database=Substitute.For<IMarketDataDbContext>();
        database.GetQualifiedIndicatorSeedBarsAsync(Arg.Any<string>(),Arg.Any<TimeFrameType>(),Arg.Any<DateOnly>(),Arg.Any<DateTimeOffset[]>(),Arg.Any<string>(),Arg.Any<CancellationToken>(),Arg.Any<MarketSeriesIdentity?>())
            .Returns(call=>Task.FromResult<IReadOnlyList<FuturesTradeSessionBarReadModel>>(original.Where(bar=>call.Arg<DateTimeOffset[]>().Contains(bar.IntervalEndUtc)).ToArray()));
        var inner=Substitute.For<IDbContextFactory>();inner.MarketDataDb.Returns(database);
        var securities=Substitute.For<ISecuritiesDbContext>();inner.SecuritiesDb.Returns(securities);securities.GetFuturesContractAsync(f.Dataset.Contract,Arg.Any<CancellationToken>()).Returns(contract);
        inner.TradeTickQuoteDb.Returns(_=>throw new InvalidOperationException("CQL context must stay unselected"));
        var decorated=new ReplayArchiveRawDbContextFactory(inner,()=>owner.RawArchiveReads!);
        Assert.Same(database,decorated.MarketDataDb);Assert.Same(securities,decorated.SecuritiesDb);
        Assert.True(decorated.TradeTickQuoteDb.SupportsRawFuturesTradeStreaming);
        var mirror=new MarketDataReadMirror(Substitute.For<IOptionChainCache>(),clock);
        var reader=new StoredSessionIndicatorSeedReader(decorated,new CmeFuturesMarketSessionCalendar(),clock,NullLogger<StoredSessionIndicatorSeedReader>.Instance,owner.Api,remote:mirror);
        var checkedMinute=false;
        using var tick=owner.BusinessSchedule.Schedule("RawArchive/NormalReader",TimeSpan.FromSeconds(60.1),Timeout.InfiniteTimeSpan,async token=>
        {
            // The original playback cursor remains open. Normal warmup can request multiple frames concurrently.
            var concurrent=await Task.WhenAll(Enumerable.Range(0,8).Select(_=>reader.ReadAsync(f.Dataset.Contract,TimeFrameType.OneMinute,48,token)));
            Assert.All(concurrent,values=>Assert.Equal(48,values.Length));var bars=concurrent[0];
            Assert.Equal(48,bars.Length);var latest=bars[^1];Assert.Equal(start.AddMinutes(1),latest.IntervalEndUtc);
            Assert.Equal(60,latest.TradeCount);Assert.Equal(120m,latest.Volume);Assert.Equal(7400m,latest.Close);
            Assert.True(latest.LastMarketEventUtc<latest.IntervalEndUtc);
            // One source event arrived thirty seconds late. Reading by availability only up to the event-window end loses it.
            var late=await decorated.TradeTickQuoteDb.GetRawFuturesTradeWindowAsync(f.Dataset.Contract,f.Dataset.ValueDate,
                TimeOnly.FromDateTime(start.AddSeconds(29).UtcDateTime),TimeOnly.FromDateTime(start.AddSeconds(30).UtcDateTime),token);
            Assert.Equal(2,late.Count);Assert.Contains(late,row=>row.ReceiveNanoseconds-row.EventNanoseconds>29_000_000_000);
            checkedMinute=true;
        });
        ready=true;await owner.RunAsync(TimeSpan.FromSeconds(30),TimeSpan.FromSeconds(30),default,default);
        Assert.True(checkedMinute);Assert.Null(store.Load());Assert.Empty(ledger.Journal);Assert.Empty(ledger.Snapshot().Positions);
        Assert.Equal(0,barrier.OutstandingCount);
        await Assert.ThrowsAsync<InvalidOperationException>(()=>owner.RawArchiveReads!.ReadAsync(f.Dataset.Contract,f.Dataset.ValueDate,new(0,0),new(0,1),default));
    }
    [NativeFact]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Authenticated_quote_ingress_uses_original_archives_without_losing_live_analytics_or_broker_quotes(bool midnight)
    {
        var previous=AppContext.TryGetSwitch("IFM.RawFuturesDurableStorage",out var selected)&&selected;
        AppContext.SetSwitch("IFM.RawFuturesDurableStorage",true);
        try
        {
        var start=midnight?new DateTimeOffset(2026,11,4,0,0,0,TimeSpan.Zero):new DateTimeOffset(2026,11,4,14,30,0,TimeSpan.Zero);
        await using var f=new ReplayUniverseOwnerTests.Fixture(3,start);var clock=f.Clock;
        var barrier=new ReplayCausalBarrier(clock.Identity);var registry=new ReplayCausalWorkRegistry(clock,barrier);
        var brokerClock=new BacktestingEmulatorClock(clock);var store=new InMemoryEmulatorLedgerStore();
        var ledger=new EmulatorLedger(brokerClock.CreateScenario("CONTROLLED-QUOTE-INGRESS",50000,1,TimeSpan.FromSeconds(2)),brokerClock,store);
        var direct=(IReplayTickAggregationEventPublisher)Substitute.For(new[]{typeof(IReplayTickAggregationEventPublisher),typeof(IDurableTickPublicationBatch),
            typeof(IRecoveredFuturesItiPublisher),typeof(ITickAggregationPublisherDiagnostics)},[]);
        direct.BusinessClock.Returns(clock);direct.JoinsSourceFrame.Returns(true);direct.IsRunning.Returns(true);
        direct.PublishAsync(Arg.Any<FuturesTickQuoteDataChangedEvent>(),Arg.Any<ITickQuoteBufferLease>(),Arg.Any<CancellationToken>())
            .Returns(_=>throw new InvalidOperationException("Legacy quote writer must remain unselected"));
        ReplayEsMarketDataOwner? current=null;
        await using var health=new ReplayFileRawSourceHealth(()=>current!,f.Dataset);
        var ingress=new ReplayAuthenticatedArchiveTickPublisher(direct,clock,barrier,TomasAI.IFM.Shared.Workloads.TradingWorkloadPolicy.DailyFutures,f.Dataset,()=>health);
        Assert.Throws<InvalidOperationException>(()=>new ReplayAuthenticatedArchiveTickPublisher(direct,clock,barrier,
            TomasAI.IFM.Shared.Workloads.TradingWorkloadPolicy.Full,f.Dataset,()=>health));
        using var pool=new TickQuoteBufferPool([(1,16)]);var ready=false;var live=Substitute.For<ITickLiveEventSink>();
        var states=new InMemoryMarketDataServiceStore();var registrations=new DatabentoContractRegistrationRegistry([],new(){FeedOptions=DatabentoFeedOptions.ForProfile(FeedDeploymentProfile.Development,"GLBX.MDP3"),Contracts=[]});
        await using var owner=await ReplayEsMarketDataOwner.PrepareAsync(f.Dataset,clock,barrier,registry,ingress,pool,live,ledger,brokerClock,
            ()=>ready,TimeSpan.FromSeconds(2),TimeSpan.FromSeconds(30),default,new(states,registrations),initializationReady:()=>true,
            replayNativeServices:f.Child(MarketDataLane.FuturesGlbx),nativeLaneFactory:lane=>f.Child(lane));
        current=owner;await owner.Api.PrepareSessionAsync(f.Dataset.ValueDate);
        var admissions=new DatasetWorkerAdmissionRegistry();foreach(var dataset in new[]{"GLBX.MDP3","XCBF.PITCH"})
        {var admission=new DatasetWorkerAdmission(dataset,f.Dataset.ValueDate,clock.Identity.RunId,clock.WorkerGenerationId,7);admissions.Admit(admission);owner.BindDatasetAdmission(admissions,admission);}
        await owner.Api.StartAsync(f.Dataset.ValueDate);
        var initial=barrier.BeginFrame(clock.Identity,1);using(registry.EnterRoot(initial))await owner.PublishInitializationAsync(initial,default);
        initial.CompleteAfterDurableEffectsRegistered();await barrier.WaitForQuiescenceAsync(default);
        ready=true;await owner.RunAsync(TimeSpan.FromSeconds(30),TimeSpan.FromSeconds(30),default,default);
        Assert.DoesNotContain(direct.ReceivedCalls(),call=>call.GetArguments().Any(value=>value is FuturesTickQuoteDataChangedEvent));
        Assert.Contains(direct.ReceivedCalls(),call=>call.GetArguments().Any(value=>value is TomasAI.IFM.Domain.MarketData.Feed.Shared.FuturesMarketPrice.Events.FuturesMarketPriceUpdatedRealtimeEvent));
        Assert.Contains(live.ReceivedCalls(),call=>call.GetArguments().Any(value=>value is TomasAI.IFM.Domain.MarketData.Feed.Shared.TickAggregation.LiveTickQuoteServiceEvent));
        Assert.Contains(live.ReceivedCalls(),call=>call.GetArguments().Any(value=>value is TomasAI.IFM.Domain.MarketData.Feed.Shared.TickAggregation.LiveTickTradeServiceEvent));
        var brokerQuotes=(Dictionary<string,EmulatorQuote>)typeof(EmulatorLedger).GetField("_latestQuotes",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic)!.GetValue(ledger)!;
        Assert.True(brokerQuotes.ContainsKey(f.Dataset.Contract));Assert.Contains("/Databento/GLBX.MDP3/",brokerQuotes[f.Dataset.Contract].MarketDataSource);
        var evidence=JsonSerializer.SerializeToElement(ingress.Evidence);Assert.True(evidence.GetProperty("ArchiveOwnedRawQuotePackets").GetInt64()>0);
        Assert.True(evidence.GetProperty("DelegatedBusinessPublications").GetInt64()>0);Assert.False(evidence.GetProperty("NewCqlWriteClaimed").GetBoolean());
        var leases=Enumerable.Range(0,16).Select(_=>pool.Rent(1)).ToArray();try{Assert.Throws<InvalidOperationException>(()=>pool.Rent(1));}finally{foreach(var lease in leases)lease.Dispose();}
        Assert.Null(store.Load());Assert.Empty(ledger.Journal);Assert.Empty(ledger.Snapshot().Positions);
        }
        finally{AppContext.SetSwitch("IFM.RawFuturesDurableStorage",previous);}
    }

}
