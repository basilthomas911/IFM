using NSubstitute;
using Microsoft.Extensions.DependencyInjection;
using SimpleInjector;
using TomasAI.IFM.Application.Backtesting.RunHost;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.Backtesting.MarketData;
using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Application.Storage.TradeTickQuoteDb;
using TomasAI.IFM.Application.Storage.TradeTickQuoteDb.FileArchive;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.ViewModels;
using TomasAI.IFM.Application.MarketData.Contracts.Historical;
using TomasAI.IFM.Application.MarketData.Databento.Historical;
using TomasAI.IFM.Application.MarketData.Rust.Delivery;
using TomasAI.IFM.Application.MarketData.Rust.Replay;

namespace TomasAI.IFM.Application.Backtesting.UnitTests;

public sealed class ReplayArchiveFileContextTests
{
    static readonly DateOnly Date=new(2026,11,9);
    static readonly long Start=new DateTimeOffset(2026,11,9,14,30,0,TimeSpan.Zero).ToUnixTimeSeconds()*1_000_000_000;
    static ReplayRawFuturesArchiveReader ReadOwner(ReplayTimeProvider clock,ReplayCausalBarrier barrier)
    {
        var sources=new Dictionary<string,uint>{{"file",1}};
        var source=Substitute.For<IReplayMarketInputSource>();source.SourceBindings.Returns(sources);
        var state=new ReplayMarketState(clock,barrier,Date,[new("ES20261218",123,1,MarketDataLane.FuturesGlbx)],Substitute.For<IReplayPublicationSink>());
        var initial=new ReplayInitialHistoryReceipt(Substitute.For<IReplayMarketEpoch>(),clock,state,sources,1,
            clock.GetUtcNow(),[],clock.GetUtcNow().AddTicks(-1),nativeHistoryFromUtc:clock.GetUtcNow().AddMinutes(-1));
        return new(source,clock,barrier,new CmeFuturesMarketSessionCalendar(),"ES20261218",Date,123,1,[1],
            clock.GetUtcNow().AddMinutes(-1),clock.GetUtcNow().AddMinutes(2),initial);
    }
    sealed class Loader:IRawArchiveLoader
    {
        public int Loads;
        public Task<RawArchivePreparedData> LoadAsync(RawArchiveScope scope,CancellationToken token=default)
        {
            Loads++;
            BootstrapTradeRow trade=new(Date,7400,2,42,Start+1_000_000_000,Start+1_000_000_001,(short)'T',0,123,1);
            return Task.FromResult(new RawArchivePreparedData([new("file",1,Start+1_000_000_001,trade,null,101)],Start,Start+60_000_000_000,true,false));
        }
    }
    [Fact]
    public async Task No_prepared_binding_fails_explicitly_without_touching_original_database()
    {
        var reads=0;
        var context=ReplayArchiveRawTradeContext.Create((Func<ITradeTickQuoteDbContext>)(()=>{reads++;throw new InvalidOperationException("Scylla unavailable");}),
            ()=>throw new InvalidOperationException("Native owner not prepared"));
        Assert.Same(context,context.DbReader);
        Assert.True(context.SupportsRawFuturesTradeStreaming);
        await Assert.ThrowsAsync<NotSupportedException>(()=>context.GetLatestRawFuturesTradesAsync("ES20261218",Date));
        await Assert.ThrowsAsync<NotSupportedException>(()=>context.GetLastFuturesOptionTickDataAsync("ES20261218",Date));
        await Assert.ThrowsAsync<NotSupportedException>(()=>context.DeleteFuturesTickDataAsync("ES20261218",Date));
        Assert.Throws<NotSupportedException>(()=>context.DbWriter);
        Assert.Equal(0,reads);
    }
    [Fact]
    public async Task Prepared_file_reads_are_causal_and_resident_with_unavailable_database()
    {
        var loader=new Loader();
        var prepared=await PreparedRawArchiveReader.CreateAsync(loader,new("ES20261218",Date,Start,Start+60_000_000_000),Start);
        var cutoff=Start;
        var inner=Substitute.For<IDbContextFactory>();
        inner.TradeTickQuoteDb.Returns(_=>throw new InvalidOperationException("Scylla unavailable"));
        var factory=new ReplayArchiveRawDbContextFactory(inner,()=>throw new InvalidOperationException("Native owner not prepared"),
            ()=>prepared.WithEvaluationCutoff(cutoff));
        Assert.Empty(await factory.TradeTickQuoteDb.GetLatestRawFuturesTradesAsync("ES20261218",Date));
        cutoff=Start+2_000_000_000;
        Assert.Equal(7400,Assert.Single(await factory.TradeTickQuoteDb.GetLatestRawFuturesTradesAsync("ES20261218",Date)).Price);
        Assert.Equal(101,(await factory.TradeTickQuoteDb.GetLastFuturesTickDataIdAsync("ES20261218",Date))!.TickId);
        Assert.Equal(1,loader.Loads);
        Assert.Throws<NotSupportedException>(()=>factory.TradeTickQuoteSchema);
        await Assert.ThrowsAsync<NotSupportedException>(()=>factory.TradeTickQuoteDb.GetLastFuturesOptionTickDataAsync("ES20261218",Date));
        await Assert.ThrowsAsync<NotSupportedException>(()=>factory.TradeTickQuoteDb.DeleteFuturesTickDataAsync("ES20261218",Date));
    }
    [Fact]
    public async Task Original_trade_window_keeps_native_applied_prefix_instead_of_prepared_future_rows()
    {
        var context=ReplayArchiveRawTradeContext.Create((Func<ReplayRawFuturesArchiveReader>)(()=>throw new InvalidOperationException("Native applied prefix required")),
            ()=>throw new Exception("Prepared file must not bypass the applied prefix"));
        var failure=await Assert.ThrowsAsync<InvalidOperationException>(()=>context.GetRawFuturesTradeWindowAsync("ES20261218",Date,new(14,30),new(14,31)));
        Assert.Equal("Native applied prefix required",failure.Message);
    }
    [Fact]
    public async Task Normal_host_composition_binds_prepared_store_and_replay_cutoff_without_resolving_Cql()
    {
        var loader=new Loader();
        var store=new FileArchiveRawStore(new()
        {
            RootDirectory=Path.GetTempPath(),
            Scopes=[new(){ContractId="ES20261218",ValueDate=Date,SessionStartNs=Start,SessionEndNs=Start+60_000_000_000}]
        },loader);
        await store.PrepareAsync();
        var resolver=Substitute.For<IDbContextResolver>();
        resolver.Resolve<TomasAI.IFM.Application.Storage.TradeTickQuoteDb.TradeTickQuoteDbContext>()
            .Returns(_=>throw new InvalidOperationException("Scylla unavailable"));
        var services=new ServiceCollection();
        services.AddSingleton(resolver);services.AddSingleton(store);
        services.AddSingleton<IDbContextFactory,DbContextFactory>();
        var clock=new ReplayTimeProvider(DateTimeOffset.UnixEpoch.AddTicks(Start/100),new(Guid.NewGuid(),1));
        var barrier=new ReplayCausalBarrier(clock.Identity);var owner=ReadOwner(clock,barrier);
        var frame=barrier.BeginFrame(clock.Identity,1);
        using var frameScope=clock.EnterReplayFrame(clock.Identity.RunId,clock.WorkerGenerationId,frame.FrameId);
        using var container=new Container();IServiceProvider? provider=null;var cutoff=Start;
        ReplayRawFactoryComposition.Apply(services,container,()=>provider,
            ()=>owner,evaluationCutoffNs:()=>cutoff);
        using var built=services.BuildServiceProvider();provider=built;
        var factory=provider.GetRequiredService<IDbContextFactory>();
        Assert.Same(factory,container.GetInstance<IDbContextFactory>());
        Assert.Empty(await factory.TradeTickQuoteDb.GetLatestRawFuturesTradesAsync("ES20261218",Date));
        cutoff=Start+2_000_000_000;
        clock.AdvanceClockTo(DateTimeOffset.UnixEpoch.AddTicks(cutoff/100));
        owner.ObserveApplied(new(){Source=1,Ordinal=1,Instrument=123,Publisher=1,AvailableNs=Start+1_000_000_001});
        Assert.Single(await factory.TradeTickQuoteDb.GetLatestRawFuturesTradesAsync("ES20261218",Date));
        Assert.Equal(1,loader.Loads);
        frame.CompleteAfterDurableEffectsRegistered();
    }
    [Fact]
    public void Equal_availability_does_not_admit_later_native_ordinal_or_advance_captured_view()
    {
        var clock=new ReplayTimeProvider(DateTimeOffset.UnixEpoch.AddTicks(Start/100),new(Guid.NewGuid(),1));
        var barrier=new ReplayCausalBarrier(clock.Identity);var owner=ReadOwner(clock,barrier);
        var frame=barrier.BeginFrame(clock.Identity,1);
        using var scope=clock.EnterReplayFrame(clock.Identity.RunId,clock.WorkerGenerationId,frame.FrameId);
        owner.ObserveApplied(new(){Source=1,Ordinal=1,Instrument=123,Publisher=1,AvailableNs=Start});
        var first=owner.CaptureRecordAdmission();
        Assert.True(first("file",1,Start));Assert.False(first("file",2,Start));
        Assert.True(first("file",100,Start-1_000_000_000));
        Assert.Throws<ReplayNoCoverageException>(()=>first("other",1,Start));
        owner.ObserveApplied(new(){Source=1,Ordinal=2,Instrument=123,Publisher=1,AvailableNs=Start});
        Assert.False(first("file",2,Start));Assert.True(owner.CaptureRecordAdmission()("file",2,Start));
        frame.CompleteAfterDurableEffectsRegistered();
    }
}
