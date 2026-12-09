using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using NSubstitute;
using TomasAI.IFM.Domain.Trade.Shared.Recovery;
using TomasAI.IFM.Application.Backtesting.MarketData;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.MarketData.Databento.Historical;
using TomasAI.IFM.Application.MarketData.Databento.Resiliency;
using TomasAI.IFM.Application.MarketData.Contracts;
using TomasAI.IFM.Application.MarketData.Rust.Api;
using TomasAI.IFM.Application.MarketData.Rust.Delivery;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.TickAggregation;
using TomasAI.IFM.Domain.MarketData.Shared.ViewModels;

namespace TomasAI.IFM.Application.Backtesting.UnitTests;

/// <summary>Dated facade/source replacement mechanics with synthetic metadata
/// and seed bars. No native session handoff or historical trade proof is claimed.</summary>
public sealed class ReplayDatedFacadeTests : IDisposable
{
    static readonly DateTimeOffset First=new(2026,11,4,14,30,0,TimeSpan.Zero);
    readonly string root=Path.Combine(Path.GetTempPath(),"ifm-dated-facade-"+Guid.NewGuid().ToString("N"));
    sealed class EndSink:IReplayPublicationSink
    {public ValueTask DispatchAsync(LivePublication value,ReplayGeneration identity,ReplayCausalBarrier.Work frame,CancellationToken token)=>ValueTask.CompletedTask;}
    static FuturesContractV3ReadModel Model(string contract="ES20261218")=>new(contract,"Synthetic ES", "ES","ESZ6","FUT","USD","CME","50",new(2026,12,18),true,false)
        {SchemaVersion=1,MultiplierValue=50,TickSize=.25m,Dataset="GLBX.MDP3",EvidenceId="synthetic-facade",DefinitionDigest=new('a',64)};
    static ReplayMarketState Market(ReplayTimeProvider clock,ReplayCausalBarrier barrier,DateOnly date,string contract="ES20261218")
        =>new(clock,barrier,date,[new(contract,42,1,MarketDataLane.FuturesGlbx)],new EndSink());
    static ReplayFuturesApplicationServices App(ReplayTimeProvider clock,ReplayMarketState market,DateOnly date)
        =>new(new Dictionary<string,FuturesContractV3ReadModel>{{"ES20261218",Model()}},new Dictionary<string,uint>{{"ES20261218",42}},market,clock,date,TimeSpan.FromSeconds(5));
    async Task<ReplayWarmupBarArchive> Seed(ReplayTimeProvider clock,DateTimeOffset at)
    {
        Directory.CreateDirectory(root);var path=Path.Combine(root,Guid.NewGuid().ToString("N")+".jsonl");var original=new string('a',64);
        var text=string.Concat(Enumerable.Range(0,300).Select(index=>
        {
            var instant=at.AddMinutes(index-300);var json=JsonSerializer.Serialize(new{hd=new{rtype=33,publisher_id=1,instrument_id=42,
                ts_event=((instant.UtcTicks-DateTimeOffset.UnixEpoch.UtcTicks)*100).ToString()},open="7400000000000",high="7401000000000",low="7399000000000",close="7400250000000",volume="17"});
            return JsonSerializer.Serialize(new{Version=1,Dataset="GLBX.MDP3",SourceSha256=original,Ordinal=index+1,Json=json})+"\n";
        }));var bytes=Encoding.UTF8.GetBytes(text);await File.WriteAllBytesAsync(path,bytes);
        return await ReplayWarmupBarArchive.OpenAsync(new("GLBX.MDP3",original,path,bytes.Length,Convert.ToHexStringLower(SHA256.HashData(bytes)),
            "ES20261218","ESZ6",42,1,at.AddMinutes(-300),at),clock,default);
    }
    [Fact]
    public async Task Dated_recovery_close_executes_actual_owner_write_and_retries_idempotently()
    {
        var clock = new ReplayTimeProvider(First, new(Guid.NewGuid(), 1)); var date = DateOnly.FromDateTime(First.UtcDateTime);
        var barrier = new ReplayCausalBarrier(clock.Identity); using var market = Market(clock, barrier, date);
        await using var app = App(clock, market, date); await app.StopAsync(date);
        var store = Substitute.For<ITradeFeedRecoveryStore>();
        store.ReadAsync(date, Arg.Any<CancellationToken>()).Returns(Array.Empty<TradeFeedRecoveryRegistration>());
        var host = new ReplaySeedHostServices(clock, [await Seed(clock, First)], new CmeFuturesMarketSessionCalendar(), market: app, tradeRecovery: store);
        await Assert.ThrowsAsync<InvalidOperationException>(() => host.CloseTradeFeedRecoveryAsync(date));
        var frame = barrier.BeginFrame(clock.Identity, 1);
        using (clock.EnterReplayFrame(clock.Identity.RunId, clock.WorkerGenerationId, frame.FrameId))
        {
            await Assert.ThrowsAsync<ReplayNoCoverageException>(() => host.CloseTradeFeedRecoveryAsync(date.AddDays(1)));
            Assert.True(await host.CloseTradeFeedRecoveryAsync(date));
            Assert.True(await host.CloseTradeFeedRecoveryAsync(date));
        }
        await store.Received(2).CloseAsync(date, Arg.Any<CancellationToken>());
        await store.Received(4).ReadAsync(date, Arg.Any<CancellationToken>());
    }
    [Fact]
    public async Task Recovery_close_never_erases_unsupported_option_intent_or_hides_storage_failure()
    {
        var clock = new ReplayTimeProvider(First, new(Guid.NewGuid(), 1)); var date = DateOnly.FromDateTime(First.UtcDateTime);
        var barrier = new ReplayCausalBarrier(clock.Identity); using var market = Market(clock, barrier, date);
        await using var app = App(clock, market, date); await app.StopAsync(date);
        var store = Substitute.For<ITradeFeedRecoveryStore>();
        var host = new ReplaySeedHostServices(clock, [await Seed(clock, First)], new CmeFuturesMarketSessionCalendar(), market: app, tradeRecovery: store);
        var frame = barrier.BeginFrame(clock.Identity, 1);
        using (clock.EnterReplayFrame(clock.Identity.RunId, clock.WorkerGenerationId, frame.FrameId))
        {
            store.ReadAsync(date, Arg.Any<CancellationToken>()).Returns([new("101.701.1901.1501", date, ["option-lease"], First)]);
            await Assert.ThrowsAsync<ReplayNoCoverageException>(() => host.CloseTradeFeedRecoveryAsync(date));
            await store.DidNotReceive().CloseAsync(Arg.Any<DateOnly>(), Arg.Any<CancellationToken>());
            store.ReadAsync(date, Arg.Any<CancellationToken>()).Returns(Array.Empty<TradeFeedRecoveryRegistration>());
            store.CloseAsync(date, Arg.Any<CancellationToken>()).Returns(Task.FromException(new IOException("Controlled owner write failure")));
            await Assert.ThrowsAsync<IOException>(() => host.CloseTradeFeedRecoveryAsync(date));
            using var cancelled = new CancellationTokenSource(); cancelled.Cancel();
            await Assert.ThrowsAsync<OperationCanceledException>(() => host.CloseTradeFeedRecoveryAsync(date, cancelled.Token));
        }
        await store.Received(1).CloseAsync(date, Arg.Any<CancellationToken>());
    }
    [Fact]
    public async Task Recovery_close_requires_current_session_and_verifies_post_write_empty_intent()
    {
        var clock = new ReplayTimeProvider(First, new(Guid.NewGuid(), 1)); var date = DateOnly.FromDateTime(First.UtcDateTime);
        var barrier = new ReplayCausalBarrier(clock.Identity); using var market = Market(clock, barrier, date);
        await using var app = App(clock, market, date);
        var store = Substitute.For<ITradeFeedRecoveryStore>();
        var host = new ReplaySeedHostServices(clock, [await Seed(clock, First)], new CmeFuturesMarketSessionCalendar(), market: app, tradeRecovery: store);
        var frame = barrier.BeginFrame(clock.Identity, 1);
        using (clock.EnterReplayFrame(clock.Identity.RunId, clock.WorkerGenerationId, frame.FrameId))
        {
            await Assert.ThrowsAsync<ReplayNoCoverageException>(() => host.CloseTradeFeedRecoveryAsync(date)); // prepared has not started or stopped
            await app.StopAsync(date);
            store.ReadAsync(date, Arg.Any<CancellationToken>()).Returns(Array.Empty<TradeFeedRecoveryRegistration>(),
                new TradeFeedRecoveryRegistration[] { new("101.701.1901.1501", date, ["retained-after-close"], First) });
            await Assert.ThrowsAsync<InvalidOperationException>(() => host.CloseTradeFeedRecoveryAsync(date));
            await store.Received(1).CloseAsync(date, Arg.Any<CancellationToken>());
        }
    }

    [Fact]
    public async Task SamePublicApiAndClockObserveTheNewDateAndSeedSourceWhilePriorReadersStayRetired()
    {
        var clock=new ReplayTimeProvider(First,new(Guid.NewGuid(),1));var barrier=new ReplayCausalBarrier(clock.Identity);var date=DateOnly.FromDateTime(First.UtcDateTime);
        using var first=Market(clock,barrier,date);await using var app=App(clock,first,date);
        var admissions=new DatasetWorkerAdmissionRegistry();
        var oldAdmission=new DatasetWorkerAdmission("GLBX.MDP3",date,clock.Identity.RunId,clock.WorkerGenerationId,3);
        admissions.Admit(oldAdmission);app.BindDatasetAdmission(admissions,oldAdmission);
        Assert.Equal($"GLBX.MDP3|{clock.Identity.RunId:N}|{clock.WorkerGenerationId:N}|3",app.GetFuturesMarketHealth("ES20261218").Generation);
        var oldReader=app.GetFuturesLastPriceReader("ES20261218");var seed=await Seed(clock,First);
        var host=new ReplaySeedHostServices(clock,[seed],new CmeFuturesMarketSessionCalendar(),market:app);
        await using var api=new RustMarketDataApi(app,host,MarketDataRecoveryOwnership.FileReplay);
        Assert.All(await api.ReadFiveMinuteSeedBarsAsync("ES20261218"),bar=>Assert.Equal(date,bar.ValueDate));
        await api.StopAsync(date);clock.AdvanceClockTo(First.AddDays(1));var nextDate=date.AddDays(1);
        using var next=Market(clock,barrier,nextDate);var nextSeed=await Seed(clock,First.AddDays(1));var frame=barrier.BeginFrame(clock.Identity,1);
        using(clock.EnterReplayFrame(clock.Identity.RunId,clock.WorkerGenerationId,frame.FrameId))
        {
            app.ReplaceStoppedSession(new Dictionary<string,FuturesContractV3ReadModel>{{"ES20261218",Model()}},new Dictionary<string,uint>{{"ES20261218",42}},next,nextDate,barrier,frame);
            Assert.Equal("",app.GetFuturesMarketHealth("ES20261218").Generation);
            Assert.Throws<InvalidOperationException>(()=>app.BindDatasetAdmission(admissions,oldAdmission));
            var nextAdmission=oldAdmission with{ValueDate=nextDate,ManifestRevision=9};
            admissions.Admit(nextAdmission);app.BindDatasetAdmission(admissions,nextAdmission);
            Assert.Equal($"GLBX.MDP3|{clock.Identity.RunId:N}|{clock.WorkerGenerationId:N}|9",app.GetFuturesMarketHealth("ES20261218").Generation);
            Assert.False(app.GetFuturesMarketHealth("ES20261218").Healthy); // The new dated book still has no quote.
            host.ReplaceSession([nextSeed],null,null,null,()=>null,barrier,frame);
            Assert.Equal(nextDate,api.GetFuturesLastPriceReader("ES20261218").ValueDate);
            Assert.Equal(date,oldReader.ValueDate);Assert.False(oldReader.TryGetLastTrade(out _));Assert.False(oldReader.TryGetLastQuote(out _));
            var bars=await api.ReadFiveMinuteSeedBarsAsync("ES20261218");Assert.NotEmpty(bars);Assert.All(bars,bar=>Assert.Equal(nextDate,bar.ValueDate));
            Assert.False(api.IsDatabentoFeedUp());
            await Assert.ThrowsAsync<ReplayNoCoverageException>(()=>api.StartAsync(nextDate));
        }
        frame.CompleteAfterDurableEffectsRegistered();
    }
    [Fact]
    public void CannotReplaceAnUnstoppedDateOrUseAFrameFromAnotherRun()
    {
        var clock=new ReplayTimeProvider(First,new(Guid.NewGuid(),1));var barrier=new ReplayCausalBarrier(clock.Identity);var date=new DateOnly(2026,11,4);
        using var old=Market(clock,barrier,date);var app=App(clock,old,date);using var next=Market(clock,barrier,date.AddDays(1));
        var frame=barrier.BeginFrame(clock.Identity,1);
        using(clock.EnterReplayFrame(clock.Identity.RunId,clock.WorkerGenerationId,frame.FrameId))
            Assert.Throws<InvalidOperationException>(()=>app.ReplaceStoppedSession(new Dictionary<string,FuturesContractV3ReadModel>{{"ES20261218",Model()}},
                new Dictionary<string,uint>{{"ES20261218",42}},next,date.AddDays(1),barrier,frame));
        frame.CompleteAfterDurableEffectsRegistered();
        Assert.Throws<InvalidOperationException>(()=>app.ReplaceStoppedSession(new Dictionary<string,FuturesContractV3ReadModel>{{"ES20261218",Model()}},
            new Dictionary<string,uint>{{"ES20261218",42}},next,date.AddDays(1),barrier,frame));
    }
    [Fact]
    public async Task InvalidSuccessorEconomicsCannotReplaceTheStoppedAuthoritativeMetadata()
    {
        var clock=new ReplayTimeProvider(First,new(Guid.NewGuid(),1));var barrier=new ReplayCausalBarrier(clock.Identity);var date=new DateOnly(2026,11,4);
        using var old=Market(clock,barrier,date);await using var app=App(clock,old,date);await app.StopAsync(date);
        using var next=Market(clock,barrier,date.AddDays(1));var frame=barrier.BeginFrame(clock.Identity,1);
        using(clock.EnterReplayFrame(clock.Identity.RunId,clock.WorkerGenerationId,frame.FrameId))
            Assert.Throws<ReplayNoCoverageException>(()=>app.ReplaceStoppedSession(new Dictionary<string,FuturesContractV3ReadModel>{{"ES20261218",Model() with{MultiplierValue=1}}},
                new Dictionary<string,uint>{{"ES20261218",42}},next,date.AddDays(1),barrier,frame));
        frame.CompleteAfterDurableEffectsRegistered();Assert.True(app.IsStoppedForSession(date));Assert.Equal(50,(await app.GetFuturesContractAsync("ES20261218"))!.MultiplierValue);
    }
    public void Dispose(){if(Directory.Exists(root))Directory.Delete(root,true);}
}
