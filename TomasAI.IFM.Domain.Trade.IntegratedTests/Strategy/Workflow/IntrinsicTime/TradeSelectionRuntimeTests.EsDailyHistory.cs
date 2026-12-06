using Microsoft.Extensions.DependencyInjection;
using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Commands;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Common;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Events;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.FuturesTradeSessionBarSignal;
using TomasAI.IFM.Domain.MarketData.Shared.ServiceApi;
using TomasAI.IFM.Domain.MarketData.Shared.ViewModels;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.EventSourcing;

namespace TomasAI.IFM.Domain.Trade.IntegratedTests.Strategy.Workflow.IntrinsicTime;

public sealed partial class TradeSelectionRuntimeTests
{
    [Fact]
    public async Task EsDaily_capture_uses_real_indicator_actors_and_committed_session_to_history_handoff()
    {
        await using var broker = new TomasAI.IFM.IntegrationTesting.IsolatedIntegrationInfrastructure("esdailyhistory", includeCql: false);
        await broker.StartBrokerOnlyAsync();
        await using var factory = Host(brokerUrl: broker.NatsUrl, actualMarketData: true); _ = factory.CreateClient();
        await IsolatedApplicationStartup.StartAsync(factory.Services);
        var actors = factory.Services.GetRequiredService<IActorService>();
        var db = factory.Services.GetRequiredService<IEventSourceActorDbContext>();
        var store = factory.Services.GetRequiredService<EsDailySourceReadStore>();
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(60)); var token = deadline.Token;
        var date = new DateOnly(2026, 12, 4); const string contract = "ES20270618";
        var definition = new FuturesContractV3ReadModel
        {
            ContractId = contract, Symbol = "ES", Description = "Isolated ES source fixture", LocalSymbol = "ESM7",
            SecurityType = "FUT", Currency = "USD", Exchange = "CME", Multiplier = "50", LastTradeDate = new(2027, 6, 18)
        };
        var added = await factory.Services.GetRequiredService<IMarketDataCommandApi>().AddFuturesContractAsync(definition, true).WaitAsync(token);
        Assert.True(added.Success, added.ErrorMessage);
        var (indicators, lastEnd) = await SeedEsDailyIndicatorsAsync(factory.Services, date, contract, token);
        static long Ns(DateTimeOffset at) => (at.UtcTicks - DateTime.UnixEpoch.Ticks) * 100;
        var id = new EsDailySessionEntityId(Guid.NewGuid(), date, contract, "RawWithInitialBarCalibration.v1");
        var epoch = Guid.NewGuid();
        var activate = new ActivateEsDailySessionCommand
        {
            CommandId = Guid.NewGuid(), EntityId = id,
            Subject = new(ActorType.Command, ActivateEsDailySessionCommand.Actor, ActivateEsDailySessionCommand.Verb, id.Format()),
            Activation = new() { CaptureOnly = true, SourceEpoch = epoch, History = new(id.HistoryId, 0, [], []),
                RthOpenUtc = new(2026, 12, 4, 14, 30, 0, DateTimeKind.Utc), FlattenUtc = new(2026, 12, 4, 20, 55, 0, DateTimeKind.Utc),
                CalendarVersion = "ES.Daily.ExchangeCalendar.v1" }
        };
        var active = await actors.RequestAsync<ActivateEsDailySessionCommand, EsDailySessionEntityId>(activate, token);
        Assert.True(active.Success, active.ErrorMessage);
        var originalEma = (FuturesEmaSignalGeneratedEvent)(await db.GetEventLogByEventIdAsync(indicators.EmaEventLogId, token))!.ToDomainEvent()!;
        var forged = originalEma with { Id = Guid.NewGuid(), CommandId = Guid.NewGuid() };
        var forgedLogId = await factory.Services.GetRequiredService<TomasAI.IFM.Application.Storage.EventSourceDb.IPostgresEventTransaction>()
            .ExecuteOnceAsync(async (transaction, cancellation) => await transaction.AppendAsync(new EnlistedEventAppend(
                "Command.SyntheticWrongIndicatorOwner." + Guid.NewGuid().ToString("N"), forged.CommandId, forged, 0), cancellation), token);
        var invalidSource = new ObserveEsDailyFramesCommand
        {
            CommandId = Guid.NewGuid(), EntityId = id, ExpectedRevision = 1, SourceEpoch = epoch,
            Subject = new(ActorType.Command, ObserveEsDailyFramesCommand.Actor, ObserveEsDailyFramesCommand.Verb, id.Format()),
            Frames = [new(1, Ns(lastEnd.AddMinutes(5)), 6000, 10,
                indicators with { EmaEventId = forged.Id, EmaEventLogId = forgedLogId })]
        };
        var rejected = await actors.RequestAsync<ObserveEsDailyFramesCommand, EsDailySessionEntityId>(invalidSource, token);
        Assert.False(rejected.Success);
        Assert.Contains("ES_DAILY.INDICATOR_SOURCE_OWNER_MISMATCH", rejected.ErrorMessage);
        Assert.Equal(1, (await store.SessionAsync(id, token))!.Revision);
        var observed = new ObserveEsDailyFramesCommand
        {
            CommandId = Guid.NewGuid(), EntityId = id, ExpectedRevision = 1, SourceEpoch = epoch,
            Subject = new(ActorType.Command, ObserveEsDailyFramesCommand.Actor, ObserveEsDailyFramesCommand.Verb, id.Format()),
            Frames = [new(1, Ns(lastEnd.AddMinutes(5)), 6000, 10, indicators), new(2, Ns(lastEnd.AddMinutes(6)), 5985, 10, indicators),
                new(3, Ns(lastEnd.AddMinutes(7)), 6000, 10, indicators), new(4, Ns(lastEnd.AddMinutes(250)), 6010.25m, 10, indicators),
                new(5, Ns(new(2026, 12, 4, 20, 55, 0, TimeSpan.Zero)), 6011, 10, indicators)]
        };
        var applied = await actors.RequestAsync<ObserveEsDailyFramesCommand, EsDailySessionEntityId>(observed, token);
        Assert.True(applied.Success, applied.ErrorMessage);
        EsDailyHistoryDefinition? history;
        while ((history = await store.HistoryAsync(id.HistoryId, token)) is null) await Task.Delay(20, token);
        var accepted = Assert.Single(history.Sessions);
        Assert.Equal(contract, accepted.Contract); Assert.True(accepted.CompletionEventLogId > 0); Assert.True(accepted.CompletionStreamVersion > 0);
        Assert.Contains(accepted.Waves, wave => wave.Clock == EsDailyHistoryClock.Bull && wave.Direction == 1 && wave.Resolved && wave.ReachedExtension);
        var session = await store.SessionAsync(id, token); Assert.True(session!.Completed); Assert.Empty(session.Decisions); Assert.Null(session.CapacityDecisionId);
        var sessionQuery = new GetEsDailySessionQuery { Session = id,
            Subject = new(ActorType.Query, GetEsDailySessionQuery.Actor, GetEsDailySessionQuery.Verb, id.Format()) };
        var sessionReply = await actors.RequestAsync<EsDailySessionDefinition, GetEsDailySessionQuery>(sessionQuery, token);
        Assert.True(sessionReply.Success, sessionReply.ErrorMessage); Assert.Equal(session.Revision, sessionReply.Value!.Revision);
        var historyQuery = new GetEsDailyHistoryQuery { History = id.HistoryId,
            Subject = new(ActorType.Query, GetEsDailyHistoryQuery.Actor, GetEsDailyHistoryQuery.Verb, id.HistoryId.Format()) };
        var historyReply = await actors.RequestAsync<EsDailyHistoryDefinition, GetEsDailyHistoryQuery>(historyQuery, token);
        Assert.True(historyReply.Success, historyReply.ErrorMessage); Assert.Equal(accepted.CompletionEventLogId, Assert.Single(historyReply.Value!.Sessions).CompletionEventLogId);
        var retried = await actors.RequestAsync<ObserveEsDailyFramesCommand, EsDailySessionEntityId>(observed, token);
        Assert.True(retried.Success, retried.ErrorMessage); Assert.Equal(1, (await store.HistoryAsync(id.HistoryId, token))!.Revision);
        await global::SupervisorTestLifecycle.ShutdownAsync(factory.Services);
    }

    static async Task<(EsDailyIndicatorEvidence Indicators, DateTimeOffset LastEnd)> SeedEsDailyIndicatorsAsync(
        IServiceProvider services, DateOnly date, string contract, CancellationToken token, bool bearish = false, TimeOnly? barEnd = null)
    {
        var actors = services.GetRequiredService<IActorService>();
        var db = services.GetRequiredService<IEventSourceActorDbContext>();
        var series = MarketSeriesIdentity.ForContract(contract); var emaId = new FuturesTradeSessionBarEntityId(series, TimeFrameType.FiveMinutes);
        var lastEnd = new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(date.ToDateTime(barEnd ?? new TimeOnly(9, 25)), TimeZoneInfo.FindSystemTimeZoneById("America/New_York")));
        var bars = Enumerable.Range(1, 221).Select(index => EsDailyBar(series, lastEnd.AddMinutes((index - 221) * 5), index,
            bearish ? 6055.25m - index * .25m : 5944.75m + index * .25m)).ToArray();
        var seed = new SeedFuturesEmaSignalsCommand
        {
            CommandId = Guid.NewGuid(), EntityId = emaId, InitializeEma200 = true, Observations = bars[..220],
            Subject = new(ActorType.Command, SeedFuturesEmaSignalsCommand.Actor, SeedFuturesEmaSignalsCommand.Verb, emaId.Format())
        };
        var emaCommand = new GenerateFuturesEmaSignalCommand
        {
            CommandId = Guid.NewGuid(), EntityId = emaId, Observation = bars[^1],
            Subject = new(ActorType.Command, GenerateFuturesEmaSignalCommand.Actor, GenerateFuturesEmaSignalCommand.Verb, emaId.Format())
        };
        var atrId = new FuturesAtrSignalEntityId(contract, date, TimeFrameType.FiveMinutes, 14);
        var startAtr = new StartFuturesAtrSignalCommand(atrId)
        {
            CommandId = Guid.NewGuid(), HistoricalSeed = bars[^49..^1],
            Subject = new(ActorType.Command, StartFuturesAtrSignalCommand.Actor, StartFuturesAtrSignalCommand.Verb, atrId.Format())
        };
        var atrCommand = new GenerateFuturesAtrSignalCommand(new(contract, date, TimeFrameType.FiveMinutes, 14, TimeOnly.FromDateTime(lastEnd.UtcDateTime)), bars[^1].Close, bars[^1], true)
        {
            CommandId = Guid.NewGuid(), Subject = new(ActorType.Command, GenerateFuturesAtrSignalCommand.Actor, GenerateFuturesAtrSignalCommand.Verb, atrId.Format())
        };
        // The EMA and ATR owners are independent. Preserve ordering within each owner.
        var initialized = await Task.WhenAll(
            actors.RequestAsync<SeedFuturesEmaSignalsCommand, FuturesTradeSessionBarEntityId>(seed, token).AsTask(),
            actors.RequestAsync<StartFuturesAtrSignalCommand, FuturesAtrSignalEntityId>(startAtr, token).AsTask());
        Assert.All(initialized, result => Assert.True(result.Success, result.ErrorMessage));
        var generated = await Task.WhenAll(
            actors.RequestAsync<GenerateFuturesEmaSignalCommand, FuturesTradeSessionBarEntityId>(emaCommand, token).AsTask(),
            actors.RequestAsync<GenerateFuturesAtrSignalCommand, FuturesAtrSignalEntityId>(atrCommand, token).AsTask());
        Assert.All(generated, result => Assert.True(result.Success, result.ErrorMessage));
        var emaFact = (await db.FindAggregateEventsAsync(emaCommand.StreamId, emaCommand.CommandId, token)).Select(row => row.ToDomainEvent()).OfType<FuturesEmaSignalGeneratedEvent>().Single();
        var atrFact = (await db.FindAggregateEventsAsync(atrCommand.StreamId, atrCommand.CommandId, token)).Select(row => row.ToDomainEvent()).OfType<FuturesAtrSignalGeneratedEvent>().Single();
        Assert.True(emaFact.FuturesEmaSignal.IsWarm); Assert.True(atrFact.FuturesAtrSignal.IsWarm);
        static long Ns(DateTimeOffset at) => (at.UtcTicks - DateTime.UnixEpoch.Ticks) * 100;
        var indicators = new EsDailyIndicatorEvidence
        {
            EmaEventId = emaFact.Id, AtrEventId = atrFact.Id, EmaEventLogId = emaFact.EventId, AtrEventLogId = atrFact.EventId,
            BarEndNs = Ns(lastEnd), PublishedNs = Math.Max(Ns(emaFact.FuturesEmaSignal.Metadata.CalculatedAtUtc), Ns(atrFact.FuturesAtrSignal.Metadata!.CalculatedAtUtc)),
            Ema20 = (double)emaFact.FuturesEmaSignal.Ema20!.Value, Ema50 = (double)emaFact.FuturesEmaSignal.Ema50!.Value,
            Ema200 = (double)emaFact.FuturesEmaSignal.Ema200!.Value, Atr14 = atrFact.FuturesAtrSignal.AtrValue
        };
        return (indicators, lastEnd);
    }

    static FuturesTradeSessionBarReadModel EsDailyBar(MarketSeriesIdentity series, DateTimeOffset end, int sequence, decimal close) => new()
    {
        MarketSeriesIdentity = series, ContractId = series.ContractId, ValueDate = DateOnly.FromDateTime(end.UtcDateTime), TimeFrame = TimeFrameType.FiveMinutes,
        ObservationId = FuturesTradeSessionBarId.Create(series, TimeFrameType.FiveMinutes, end, sequence), IntervalStartUtc = end.AddMinutes(-5), IntervalEndUtc = end,
        Open = close, High = close + 5, Low = close - 5, Close = close, Volume = 10, TradeCount = 1, PriceVolumeSum = close * 10,
        FirstSourceSequence = sequence, LastSourceSequence = sequence, FirstMarketEventUtc = end.AddMinutes(-5), LastMarketEventUtc = end.AddTicks(-1),
        CalculatedAtUtc = end, IsComplete = true, IsValid = true, SchemaVersion = 1, CalculationVersion = "IsolatedEsDailySeed.v1",
        CalculationMethod = MarketSignalCalculationMethod.NormalizedHistoricalAggregate
    };

    static async Task<EsDailyIndicatorEvidence> AdvanceEsDailyIndicatorCohortAsync(IServiceProvider services, DateOnly date,
        string contract, DateTimeOffset end, int sequence, decimal close, CancellationToken token)
    {
        var actors = services.GetRequiredService<IActorService>();
        var database = services.GetRequiredService<IEventSourceActorDbContext>();
        var series = MarketSeriesIdentity.ForContract(contract);
        var observation = EsDailyBar(series, end, sequence, close);
        var emaId = new FuturesTradeSessionBarEntityId(series, TimeFrameType.FiveMinutes);
        var emaCommand = new GenerateFuturesEmaSignalCommand { CommandId = Guid.NewGuid(), EntityId = emaId, Observation = observation,
            Subject = new(ActorType.Command, GenerateFuturesEmaSignalCommand.Actor, GenerateFuturesEmaSignalCommand.Verb, emaId.Format()) };
        var atrId = new FuturesAtrSignalEntityId(contract, date, TimeFrameType.FiveMinutes, 14);
        var atrCommand = new GenerateFuturesAtrSignalCommand(new(contract, date, TimeFrameType.FiveMinutes, 14,
            TimeOnly.FromDateTime(end.UtcDateTime)), observation.Close, observation, true)
        { CommandId = Guid.NewGuid(), Subject = new(ActorType.Command, GenerateFuturesAtrSignalCommand.Actor, GenerateFuturesAtrSignalCommand.Verb, atrId.Format()) };
        var replies = await Task.WhenAll(actors.RequestAsync<GenerateFuturesEmaSignalCommand, FuturesTradeSessionBarEntityId>(emaCommand, token).AsTask(),
            actors.RequestAsync<GenerateFuturesAtrSignalCommand, FuturesAtrSignalEntityId>(atrCommand, token).AsTask());
        Assert.All(replies, response => Assert.True(response.Success, response.ErrorMessage));
        var emaFact = (await database.FindAggregateEventsAsync(emaCommand.StreamId, emaCommand.CommandId, token)).Select(row => row.ToDomainEvent()).OfType<FuturesEmaSignalGeneratedEvent>().Single();
        var atrFact = (await database.FindAggregateEventsAsync(atrCommand.StreamId, atrCommand.CommandId, token)).Select(row => row.ToDomainEvent()).OfType<FuturesAtrSignalGeneratedEvent>().Single();
        static long Ns(DateTimeOffset at) => (at.UtcTicks - DateTime.UnixEpoch.Ticks) * 100;
        return new() { EmaEventId = emaFact.Id, AtrEventId = atrFact.Id, EmaEventLogId = emaFact.EventId, AtrEventLogId = atrFact.EventId,
            BarEndNs = Ns(end), PublishedNs = Math.Max(Ns(emaFact.FuturesEmaSignal.Metadata.CalculatedAtUtc), Ns(atrFact.FuturesAtrSignal.Metadata!.CalculatedAtUtc)),
            Ema20 = (double)emaFact.FuturesEmaSignal.Ema20!.Value, Ema50 = (double)emaFact.FuturesEmaSignal.Ema50!.Value,
            Ema200 = (double)emaFact.FuturesEmaSignal.Ema200!.Value, Atr14 = atrFact.FuturesAtrSignal.AtrValue };
    }
}
