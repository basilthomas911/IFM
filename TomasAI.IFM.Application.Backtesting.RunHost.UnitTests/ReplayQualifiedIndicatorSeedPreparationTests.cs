using System.Text.Json;
using TomasAI.IFM.Domain.MarketData.Analytics.FuturesAdxSignal.Command;
using TomasAI.IFM.Domain.MarketData.Analytics.FuturesAdxSignal.Command.State;
using TomasAI.IFM.Application.MarketData.Rust.Delivery;
using TomasAI.IFM.Application.MarketData.Rust.Replay;
using TomasAI.IFM.Domain.MarketData.Analytics.FuturesAtrSignal.Command;
using TomasAI.IFM.Domain.MarketData.Analytics.FuturesAtrSignal.Command.State;
using TomasAI.IFM.Domain.MarketData.Analytics.FuturesItiSignal.Command.Model;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Commands;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Events;
using Microsoft.Extensions.Logging;
using NSubstitute;
using TomasAI.IFM.Application.Api.Server.Core.Startup.Application;
using TomasAI.IFM.Application.Backtesting.CaseData;
using TomasAI.IFM.Application.Backtesting.MarketData;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.Backtesting.Worker.Preparation;
using TomasAI.IFM.Application.MarketData.Contracts;
using TomasAI.IFM.Application.MarketData.Contracts.Historical;
using TomasAI.IFM.Application.MarketData.Historical;
using TomasAI.IFM.Application.MarketData.Databento.Historical;
using TomasAI.IFM.Application.MarketData.Remote;
using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Application.Storage.MarketDataDb;
using TomasAI.IFM.Application.Storage.SecuritiesDb;
using TomasAI.IFM.Domain.Application.Shared;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Common;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.FuturesTradeSessionBarSignal;
using TomasAI.IFM.Domain.MarketData.Shared;
using TomasAI.IFM.Domain.MarketData.Shared.ViewModels;

namespace TomasAI.IFM.Application.Backtesting.RunHost.UnitTests;
public sealed class ReplayQualifiedIndicatorSeedPreparationTests
{
    sealed class AuthoredCaseTheoryAttribute : TheoryAttribute
    { public AuthoredCaseTheoryAttribute() { if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("IFM_TEST_DAILY_CASE_DIRECTORY"))) Skip = "Requires authored case, no application startup or lifecycle."; } }
    [AuthoredCaseTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Original_prepared_data_qualifies_normal_seed_reader_at_exact_startup_cut_without_raw_cql(bool earlierAuthoredSnapshot)
    {
        var root = Environment.GetEnvironmentVariable("IFM_TEST_DAILY_CASE_DIRECTORY")!;
        var input = JsonSerializer.Deserialize<ReplayEsDataset>(File.ReadAllBytes(Path.Combine(root,"source.json")), new JsonSerializerOptions { Converters = { new HarnessCaseConverter() } })!;
        var clock = new ReplayTimeProvider(input.BusinessStartUtc, new(Guid.NewGuid(),1));
        var barrier = new ReplayCausalBarrier(clock.Identity); var registry = new ReplayCausalWorkRegistry(clock,barrier);
        var archives = new List<ReplayWarmupBarArchive>();
        foreach (var item in new[] { input.Warmup }.Concat((input.AdditionalWarmup??[]).Select(value=>value.Prepared)))
            archives.Add(await ReplayWarmupBarArchive.OpenAsync(item,clock,default));
        var archive = ReplayWarmupBarArchive.Merge(archives,clock); var calendar = new CmeFuturesMarketSessionCalendar();
        var host = new ReplaySeedHostServices(clock,[archive],calendar,seedCutoff:()=>clock.GetUtcNow().AddSeconds(-30));
        var market = Substitute.For<IMarketDataApi>();
        var contract = new FuturesContractV3ReadModel(input.Contract,"ES","ES",input.Warmup.ProviderSymbol,"FUT","USD","CME","50",new(2026,12,18),false,false)
        { SchemaVersion=1,Dataset="GLBX.MDP3",DefinitionDigest=new('a',64),DefinitionTimestampUtc=clock.GetUtcNow().AddDays(-1) };
        market.GetFuturesContractAsync(input.Contract).Returns(contract);
        var database = Substitute.For<IMarketDataDbContext>();
        var stored = new List<FuturesTradeSessionBarReadModel>();
        database.StoreQualifiedIndicatorSeedBarsAsync(Arg.Any<string>(),Arg.Any<FuturesTradeSessionBarReadModel[]>(),Arg.Any<CancellationToken>())
            .Returns(call=>{stored.AddRange(call.Arg<FuturesTradeSessionBarReadModel[]>());return Task.CompletedTask;});
        database.GetQualifiedIndicatorSeedBarsAsync(Arg.Any<string>(),Arg.Any<TimeFrameType>(),Arg.Any<DateOnly>(),Arg.Any<DateTimeOffset[]>(),Arg.Any<string>(),Arg.Any<CancellationToken>(),Arg.Any<MarketSeriesIdentity?>())
            .Returns(call=>Task.FromResult<IReadOnlyList<FuturesTradeSessionBarReadModel>>(stored.Where(bar=>bar.ContractId==call.ArgAt<string>(0)
                &&bar.TimeFrame==call.ArgAt<TimeFrameType>(1)&&bar.ValueDate==call.ArgAt<DateOnly>(2)&&call.ArgAt<DateTimeOffset[]>(3).Contains(bar.IntervalEndUtc)).ToArray()));
        var snapshot = earlierAuthoredSnapshot ? new DateTimeOffset(2026,11,4,14,25,0,TimeSpan.Zero) : clock.GetUtcNow();
        var owner = new ReplayQualifiedIndicatorSeedPreparation(()=>host,market,database,clock,barrier,input.Contract,
            earlierAuthoredSnapshot?snapshot:null, earlierAuthoredSnapshot?"ControlledBarIntervalEnd.v1":null);
        var frame = barrier.BeginFrame(clock.Identity,1);
        using (registry.EnterRoot(frame))
        {
            await owner.PrepareAsync(new(input.ValueDate,Guid.NewGuid(),Guid.NewGuid(),Guid.NewGuid()),default);
            Assert.NotNull(owner.Receipt); Assert.Equal(7*48,stored.Count);
            var databases = Substitute.For<IDbContextFactory>(); databases.MarketDataDb.Returns(database);
            var securities = Substitute.For<ISecuritiesDbContext>(); databases.SecuritiesDb.Returns(securities);
            securities.GetFuturesContractAsync(input.Contract,Arg.Any<CancellationToken>()).Returns(contract);
            var mirror = new MarketDataReadMirror(Substitute.For<IOptionChainCache>(),clock);
            var reader = new StoredSessionIndicatorSeedReader(databases,calendar,clock,Substitute.For<ILogger<StoredSessionIndicatorSeedReader>>(),market,remote:mirror);
            foreach (var timeFrame in ReplayQualifiedIndicatorSeedPreparation.Frames)
            {
                var actual = await reader.ReadAsync(input.Contract,timeFrame,48,default);
                Assert.Equal(48,actual.Length);Assert.All(actual,bar=>Assert.True(bar.IntervalEndUtc<=clock.GetUtcNow()));
                if(earlierAuthoredSnapshot)
                {
                    RequireNormalAdx(actual,clock);
                    // Ordinary long-frame maintenance uses its independent 30-second safety cut.
                    var safety = host.ReadPreparedIndicatorSeedsAt(input.Contract,timeFrame,clock.GetUtcNow().AddSeconds(-30));
                    Assert.Equal(48,safety.Length); RequireNormalAdx(safety,clock);
                }
                if(timeFrame==TimeFrameType.FiveMinutes) Assert.Equal(new DateTimeOffset(2026,11,4,14,25,0,TimeSpan.Zero),actual[^1].IntervalEndUtc);
            }
            var warmup = new StoredSessionIndicatorWarmup(reader,Substitute.For<TomasAI.IFM.Shared.EventModelActor.Contracts.IActorService>(),
                market,databases,calendar,clock,Substitute.For<ILogger<StoredSessionIndicatorWarmup>>());
            var exactStartupRead = (Task<FuturesTradeSessionBarReadModel[]>)typeof(StoredSessionIndicatorWarmup)
                .GetMethod("ReadFiveMinuteSeedAsync",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic)!
                .Invoke(warmup,[input.Contract,CancellationToken.None])!;
            var normalSeed = await exactStartupRead;
            Assert.Equal(48,normalSeed.Length);
            Assert.All(normalSeed,bar=>Assert.Equal(snapshot,bar.CalculatedAtUtc));
            if(earlierAuthoredSnapshot)
            {
                var state = new FuturesAtrSignalCommandState();
                Assert.True(new StartFuturesAtrSignalCommand(new(input.Contract,input.ValueDate,TimeFrameType.FiveMinutes,14))
                    { CommandId=Guid.NewGuid(),HistoricalSeed=normalSeed }.Execute(state).Success);
                var atr = state.Events.OfType<FuturesAtrSignalGeneratedEvent>().Last().FuturesAtrSignal;
                Assert.True(atr.IsWarm); Assert.True(atr.AtrValue>0);
                Assert.Equal(snapshot,atr.Metadata!.CalculatedAtUtc);
                await using var decoder = new NativeMarketDataRuntime(input.NativeLibrary.Path);
                var original = new ReplayMbp10ArchiveSource(decoder,"GLBX.MDP3",input.Instrument,input.Publisher,input.MarketArchives);
                ReplayMarketFrame? trade = null;
                await foreach(var record in original.ReadRange(input.InitialHistoryStartUtc,input.BusinessStartUtc,TimeSpan.FromSeconds(30)))
                    if((record.Payload.Presence&2)!=0&&record.Payload.Action==(byte)'T'&&record.Payload.TradeSize>0&&record.Payload.Price>0) trade=record.Payload;
                Assert.True(trade.HasValue);
                var tickAt=DateTimeOffset.UnixEpoch.AddTicks(trade.Value.EventNs/100).UtcDateTime;
                Assert.True(tickAt>=snapshot.UtcDateTime&&tickAt<clock.GetUtcNow().UtcDateTime);
                var command = new GenerateFuturesItiSignalCommand(input.Contract,input.ValueDate,TimeFrameType.Daily,tickAt,trade.Value.Price/1_000_000_000d,0)
                    { RequireDailyAtr=true,DailyAtr=new(input.Contract,atr.AtrValue,atr.Metadata.MarketDataAsOfUtc.UtcDateTime,
                        atr.Metadata.CalculatedAtUtc.UtcDateTime,atr.Metadata.SourceSequence) };
                var compute=typeof(FuturesItiSignalCompute).GetMethod("TryCompute",System.Reflection.BindingFlags.Static|System.Reflection.BindingFlags.NonPublic)!;
                object?[] args=[command,null,null];
                Assert.True((bool)compute.Invoke(null,args)!); Assert.NotNull(args[2]);
                args=[command with { DailyAtr=command.DailyAtr! with { CalculatedAtUtc=clock.GetUtcNow().UtcDateTime } },null,null];
                Assert.False((bool)compute.Invoke(null,args)!); // .100 is future relative to genuine .020 source boundary.
            }
            _ = databases.DidNotReceive().TradeTickQuoteDb;
        }
        frame.CompleteAfterDurableEffectsRegistered();
    }
    static void RequireNormalAdx(FuturesTradeSessionBarReadModel[] bars,TimeProvider clock)
    {
        var last=bars[^1]; var state=new FuturesAdxSignalCommandState();
        Assert.True(new StartFuturesAdxSignalCommand(new(last.ContractId,last.ValueDate,last.TimeFrame,14))
            {CommandId=Guid.NewGuid(),HistoricalSeed=bars}.Execute(state,clock).Success);
        var generated=state.Events.OfType<FuturesAdxSignalGeneratedEvent>().ToArray();
        Assert.Equal(48,generated.Length);
        var adx=generated[^1].FuturesAdxSignal;
        Assert.True(adx.IsWarm); Assert.True(adx.Metadata!.IsValid);
        Assert.True(double.IsFinite(adx.AdxValue)); Assert.True(double.IsFinite(adx.PlusDI)); Assert.True(double.IsFinite(adx.MinusDI));
        Assert.Equal(clock.GetUtcNow(),adx.Metadata.CalculatedAtUtc);
        Assert.Equal(last.LastMarketEventUtc,adx.Metadata.MarketDataAsOfUtc);
    }
}

