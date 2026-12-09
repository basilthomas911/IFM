using System.Text.Json;
using TomasAI.IFM.Application.MarketData.Contracts;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Events;
using TomasAI.IFM.Application.Backtesting.MarketData;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.MarketData.Rust.Api;
using TomasAI.IFM.Application.MarketData.Databento.Resiliency;
using TomasAI.IFM.Application.MarketData.Rust.Delivery;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.TickAggregation;
using TomasAI.IFM.Domain.MarketData.Shared.ViewModels;
using TomasAI.IFM.Application.MarketData.Databento.Historical;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Common;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Commands;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.FuturesTradeSessionBarSignal;
using TomasAI.IFM.Domain.MarketData.Analytics.FuturesBbSignal.Command;
using TomasAI.IFM.Domain.MarketData.Analytics.FuturesBbSignal.Command.State;
using TomasAI.IFM.Domain.MarketData.Analytics.FuturesEmaSignal.Command;
using TomasAI.IFM.Domain.MarketData.Analytics.FuturesEmaSignal.Command.State;
using TomasAI.IFM.Domain.MarketData.Analytics.FuturesAdxSignal.Command;
using TomasAI.IFM.Domain.MarketData.Analytics.FuturesAdxSignal.Command.State;
using TomasAI.IFM.Domain.MarketData.Analytics.FuturesAtrSignal.Command;
using TomasAI.IFM.Domain.MarketData.Analytics.FuturesAtrSignal.Command.State;
using TomasAI.IFM.Domain.MarketData.Analytics.FuturesMacdSignal.Command;
using TomasAI.IFM.Domain.MarketData.Analytics.FuturesMacdSignal.Command.State;
using TomasAI.IFM.Domain.MarketData.Analytics.FuturesRsiSignal.Command;
using TomasAI.IFM.Domain.MarketData.Analytics.FuturesRsiSignal.Command.State;
using TomasAI.IFM.Domain.MarketData.Analytics.FuturesTdiSignal.Command;
using TomasAI.IFM.Domain.MarketData.Analytics.FuturesTdiSignal.Command.State;
using TomasAI.IFM.Shared.EventModelActor;

namespace TomasAI.IFM.Domain.Application.UnitTests;

/// <summary>Controlled source qualification through the normal seed facade and owning indicator command kernels; no actor bus/database/trades.</summary>
public sealed class ControlledEsDailySeedWarmthTests
{
    sealed class FixtureFactAttribute : FactAttribute
    { public FixtureFactAttribute() { if (Environment.GetEnvironmentVariable("IFM_CONTROLLED_ES_FIXTURES") is not { Length: > 0 }) Skip = "Explicit synthetic source fixtures required."; } }

    sealed class FailIfPublished : IReplayPublicationSink
    { public ValueTask DispatchAsync(LivePublication value, ReplayGeneration identity, ReplayCausalBarrier.Work frame, CancellationToken token)
        => throw new InvalidOperationException("Seed-only production composition must not publish executable market input."); }

    [FixtureFact]
    public async Task Every_selected_frame_is_valid_and_warm_through_production_seed_facade_and_actual_indicator_commands()
    {
        using var entries = JsonDocument.Parse(await File.ReadAllBytesAsync(Path.Combine(Environment.GetEnvironmentVariable("IFM_CONTROLLED_ES_FIXTURES")!, "CONTROLLED-NOT-HISTORICAL.json")));
        List<object> evidence = [];
        foreach (var fixture in entries.RootElement.EnumerateArray())
        {
            var dataset = JsonSerializer.Deserialize<ReplayEsDataset>(await File.ReadAllBytesAsync(fixture.GetProperty("Dataset").GetProperty("Path").GetString()!))!;
            var clock = new ReplayTimeProvider(dataset.BusinessStartUtc, new(Guid.NewGuid(), 1));
            List<ReplayWarmupBarArchive> sources = [await ReplayWarmupBarArchive.OpenAsync(dataset.Warmup, clock, default)];
            foreach (var additional in dataset.AdditionalWarmup ?? []) sources.Add(await ReplayWarmupBarArchive.OpenAsync(additional.Prepared, clock, default));
            var warmup = ReplayWarmupBarArchive.Merge(sources, clock); var calendar = new CmeFuturesMarketSessionCalendar();
            var barrier = new ReplayCausalBarrier(clock.Identity);
            using var market = new ReplayMarketState(clock, barrier, dataset.ValueDate,
                [new(dataset.Contract, dataset.Instrument, dataset.Publisher, MarketDataLane.FuturesGlbx)], new FailIfPublished());
            var model = new FuturesContractV3ReadModel(dataset.Contract, "Synthetic controlled seed composition", "ES", dataset.ProviderSymbol,
                "FUT", "USD", "CME", "50", new(2026, 12, 18), true, false)
                { SchemaVersion = 1, MultiplierValue = 50, TickSize = .25m, Dataset = "GLBX.MDP3", EvidenceId = "explicit-controlled-seed-fixture", DefinitionDigest = new('a', 64) };
            var application = new ReplayFuturesApplicationServices(new Dictionary<string, FuturesContractV3ReadModel> { [dataset.Contract] = model },
                new Dictionary<string, uint> { [dataset.Contract] = dataset.Instrument }, market, clock, dataset.ValueDate, TimeSpan.FromSeconds(2));
            var facade = new ReplaySeedHostServices(clock, [warmup], calendar, market: application, seedCutoff: () => dataset.InitializationPublicationStartUtc);
            await using var api = new RustMarketDataApi(application, facade, MarketDataRecoveryOwnership.FileReplay);
            var series = MarketSeriesIdentity.ForFuturesSeries(new("ES", "calendar-front", "unadjusted", 1));
            var initial = await api.ReadEmaSeedBarsAsync(dataset.Contract, TimeFrameType.FiveMinutes, 300);
            var emaState = new FuturesEmaSignalCommandState();
            var emaId = new FuturesTradeSessionBarEntityId(series, TimeFrameType.FiveMinutes);
            var emaCommand = new SeedFuturesEmaSignalsCommand { EntityId = emaId, CommandId = Guid.NewGuid(),
                Subject = new(ActorType.Command, SeedFuturesEmaSignalsCommand.Actor, SeedFuturesEmaSignalsCommand.Verb, emaId.Format()),
                Observations = Map(initial), InitializeEma200 = true };
            Assert.True(emaCommand.Execute(emaState).Success);
            Assert.True(emaState.FuturesEmaSignal!.IsWarm && emaState.FuturesEmaSignal.Metadata.IsValid);
            foreach (var frame in new[] { TimeFrameType.FifteenSeconds, TimeFrameType.OneMinute, TimeFrameType.FiveMinutes,
                TimeFrameType.FifteenMinutes, TimeFrameType.OneHour, TimeFrameType.FourHours })
            {
                var bars = Map(await api.ReadIndicatorSeedBarsAsync(dataset.Contract, frame));
                var id = new FuturesTradeSessionBarEntityId(series, frame);
                var bb = new FuturesBbSignalCommandState();
                var bbResult = new SeedFuturesBbSignalsCommand { EntityId = id, CommandId = Guid.NewGuid(), Observations = bars,
                    Subject = new(ActorType.Command, SeedFuturesBbSignalsCommand.Actor, SeedFuturesBbSignalsCommand.Verb, id.Format()) }.Execute(bb);
                Assert.True(bbResult.Success, $"{fixture.GetProperty("Scenario").GetString()}/{frame}: {bbResult.ErrorMessage}");
                Assert.True(bb.FuturesBbSignal!.IsWarm && bb.FuturesBbSignal.Metadata.IsValid && bb.FuturesBbSignal.Width20 > 0 && bb.FuturesBbSignal.Width20Ratio > 0);
                var adx = new FuturesAdxSignalCommandState(); var atr = new FuturesAtrSignalCommandState(); var macd = new FuturesMacdSignalCommandState();
                Assert.True(new StartFuturesAdxSignalCommand(new(dataset.Contract, dataset.ValueDate, frame, 14)) { CommandId = Guid.NewGuid(), HistoricalSeed = bars }.Execute(adx).Success);
                Assert.True(new StartFuturesAtrSignalCommand(new(dataset.Contract, dataset.ValueDate, frame, 14)) { CommandId = Guid.NewGuid(), HistoricalSeed = bars }.Execute(atr).Success);
                Assert.True(new StartFuturesMacdSignalCommand(new(dataset.Contract, dataset.ValueDate, frame)) { CommandId = Guid.NewGuid(), HistoricalSeed = bars }.Execute(macd).Success);
                Assert.True(adx.AdxSignals.Last().IsWarm && adx.AdxSignals.Last().Metadata.IsValid);
                var atrSignal = atr.Events.OfType<FuturesAtrSignalGeneratedEvent>().Last().FuturesAtrSignal;
                Assert.True(atrSignal.IsWarm && atrSignal.Metadata.IsValid && atrSignal.AtrRatio is not null);
                Assert.True(macd.MacdSignals.Last().IsWarm && macd.MacdSignals.Last().Metadata.IsValid);
                foreach (var period in new[] { 13, 14 })
                {
                    var rsi = new FuturesRsiSignalCommandState();
                    var result = new StartFuturesRsiSignalCommand(new(dataset.Contract, dataset.ValueDate, frame, period)) { CommandId = Guid.NewGuid(),
                        ForceHistoricalInitialization = true, HistoricalSeed = new(48, bars[^1].IntervalEndUtc, bars, "RSI.STORED_TRADES_SEED") }.Execute(rsi, calendar, clock);
                    Assert.True(result.Success, result.ErrorMessage);
                    var rsiSignal = rsi.Events.OfType<FuturesRsiSignalGeneratedEvent>().Last().FuturesRsiSignal;
                    Assert.True(rsiSignal.IsWarm && rsiSignal.Metadata.IsValid);
                    if (period == 13)
                    {
                        var rsiWindow = Assert.Single(rsi.Events.OfType<FuturesRsiSignalsGeneratedEvent>()).FuturesRsiSignals;
                        var tdi = new FuturesTdiSignalCommandState();
                        var tdiResult = new GenerateFuturesTdiSignalCommand(new(dataset.Contract, dataset.ValueDate, frame, rsiSignal.Timestamp), rsiWindow)
                            { CommandId = Guid.NewGuid() }.Execute(tdi);
                        Assert.True(tdiResult.Success, tdiResult.ErrorMessage);
                        var signal = Assert.Single(tdi.Events.OfType<FuturesTdiSignalGeneratedEvent>()).FuturesTdiSignal;
                        Assert.Empty(new TomasAI.IFM.Domain.MarketData.Analytics.Shared.ViewModels.FuturesTdiSignalReadModelValidationRules().Execute(signal));
                    }
                }
                evidence.Add(new { Scenario = fixture.GetProperty("Scenario").GetString(), Frame = frame.ToString(), Bars = bars.Length,
                    LastClosedUtc = bars[^1].IntervalEndUtc, BbWarm = bb.FuturesBbSignal.IsWarm, BbWidth = bb.FuturesBbSignal.Width20,
                    AtrWarm = atrSignal.IsWarm, Atr = atrSignal.AtrValue, AdxWarm = adx.AdxSignals.Last().IsWarm, MacdWarm = macd.MacdSignals.Last().IsWarm, Rsi13And14Warm = true, Tdi13Valid = true });
            }
            FuturesTradeSessionBarReadModel[] Map(FuturesTradeSessionBarReadModel[] bars) => bars.Select(bar => bar with { MarketSeriesIdentity = series,
                ObservationId = FuturesTradeSessionBarId.Create(series, bar.TimeFrame, bar.IntervalEndUtc, bar.LastSourceSequence) }).ToArray();
        }
        if (Environment.GetEnvironmentVariable("IFM_CONTROLLED_SEED_KERNEL_REPORT") is { Length: > 0 } report)
            await File.WriteAllTextAsync(report, JsonSerializer.Serialize(new { Scope = "SyntheticControlled_ActualSeedFacadeAndIndicatorCommandKernels_NotFullActorTradeProof", Frames = evidence }, new JsonSerializerOptions { WriteIndented = true }));
    }
}
