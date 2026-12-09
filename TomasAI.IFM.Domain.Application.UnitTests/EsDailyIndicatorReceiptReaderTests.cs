using System.Reflection;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.EventSourcing;
using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Application.Storage.EventSourceDb;
using TomasAI.IFM.Application.Storage.EventSourceDb.CommandAudit;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Commands;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Common;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Events;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.FuturesEmaSignal;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.FuturesTradeSessionBarSignal;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.ViewModels;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventSourcing;
using TomasAI.IFM.Shared.EventSourcing.ViewModels;

namespace TomasAI.IFM.Domain.Application.UnitTests;

public sealed class EsDailyIndicatorReceiptReaderTests
{
    public class ReceiptProxy : DispatchProxy
    {
        public readonly Dictionary<string, AggregateCheckpointWindow> Windows = new(StringComparer.Ordinal);
        public int Reads;
        public int AuditReads;
        public readonly Dictionary<Guid, CommandLogReadModel> Audits = [];
        protected override object Invoke(MethodInfo? method, object?[]? args)
        {
            if (method!.Name == nameof(IEventSourceActorDbContext.GetCommandLogAsync))
            { AuditReads++; return Task.FromResult(Audits.GetValueOrDefault((Guid)args![0]!)); }
            Assert.Equal(nameof(IEventSourceActorDbContext.ReadAggregateCheckpointWindowAsync), method!.Name);
            Reads++;
            return Task.FromResult(Windows.GetValueOrDefault((string)args![0]!, new(0, [])));
        }
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task Exact_original_cohort_resolves_contract_or_continuous_EMA_and_preserves_source_time(bool continuous, bool projectedPrecision)
    {
        const string contract = "ES20261218";
        var date = new DateOnly(2026, 12, 7);
        var end = new DateTime(2026, 12, 4, 22, 0, 0, DateTimeKind.Utc);
        var publication = end.AddSeconds(2).AddTicks(7);
        var observed = end.AddTicks(-3);
        DateTime Captured(DateTime value) => projectedPrecision
            ? new(value.Ticks - value.Ticks % TimeSpan.TicksPerMicrosecond, DateTimeKind.Utc) : value;
        var series = continuous ? MarketSeriesIdentity.ForFuturesSeries(new("ES", "calendar-front", "unadjusted", 1))
            : MarketSeriesIdentity.ForContract(contract);
        var observation = new FuturesTradeSessionBarId(Guid.NewGuid());
        var metadata = new MarketAnalyticsSignalMetadata
        {
            SignalKey = new(series, MarketAnalyticsSignalKind.Ema, TimeFrameType.FiveMinutes, "ema-10-20-50-200-v1"),
            ContractId = contract, ValueDate = new(2026, 12, 4), ObservationId = observation,
            CalculatedAtUtc = publication, MarketDataAsOfUtc = observed, SourceSequence = 123, IsValid = true
        };
        var bar = new FuturesTradeSessionBarReadModel
        {
            MarketSeriesIdentity = series, ContractId = contract, ObservationId = observation,
            TimeFrame = TimeFrameType.FiveMinutes, IntervalStartUtc = end.AddMinutes(-5), IntervalEndUtc = end,
            IsComplete = true, IsValid = true
        };
        var ema = new FuturesEmaSignalGeneratedEvent
        {
            Id = Guid.NewGuid(), EntityId = new(series, TimeFrameType.FiveMinutes), Observation = bar,
            FuturesEmaSignal = new FuturesEmaSignalReadModel { Metadata = metadata, IsWarm = true, Ema20 = 100, Ema50 = 99, Ema200 = 98 }
        };
        var atr = new FuturesAtrSignalGeneratedEvent
        {
            Id = Guid.NewGuid(), EntityId = new(contract, date, TimeFrameType.FiveMinutes, 14),
            FuturesAtrSignal = new FuturesAtrSignalReadModel
            {
                ContractId = contract, ValueDate = date, TimePeriod = TimeFrameType.FiveMinutes, PeriodLength = 14,
                AtrValue = 5, IsWarm = true, Metadata = metadata with { SignalKey = new(series, MarketAnalyticsSignalKind.Atr, TimeFrameType.FiveMinutes, "atr-14-wilder-v1") }
            }
        };
        var source = DispatchProxy.Create<IEventSourceActorDbContext, ReceiptProxy>();
        var proxy = (ReceiptProxy)(object)source;
        void Add(IEvent fact, long logId, string owner)
        {
            var row = new EventStreamReadModel { EventVersion = logId, StreamVersion = 1,
                EventTypeName = fact.GetType().AssemblyQualifiedName!, EventData = EventLogMessagePackCodec.Shared.Serialize(fact) };
            proxy.Windows[owner] = new(1, [new(1, AggregateCheckpointRowKind.SourceEvent, 1, row)]);
        }
        Add(ema, 101, new ActorSubject(ActorType.Command, GenerateFuturesEmaSignalCommand.Actor, "Generate", ema.EntityId.Format()).StreamId);
        Add(atr, 102, new ActorSubject(ActorType.Command, GenerateFuturesAtrSignalCommand.Actor, "Generate", atr.EntityId.Format()).StreamId);
        var original = new GenerateFuturesItiSignalCommand
        {
            InputsFrozen = true, ContractId = contract, ValueDate = date,
            EsDailyInputs = new(new() { EmaObservationId = observation.Value, EmaBarEndUtc = end,
                EmaPublishedAtUtc = Captured(publication), Ema20 = 100, Ema50 = 99, Ema200 = 98,
                EventTimestampNanoseconds = Ns(end.AddMinutes(1)) },
                new(contract, 5, Captured(observed), Captured(publication), 123), date)
        };
        using var reader = new EsDailyIndicatorReceiptReader(source);
        var evidence = await reader.ReadAsync(original, default);
        Assert.Equal(101, evidence.EmaEventLogId);
        Assert.Equal(102, evidence.AtrEventLogId);
        Assert.Equal(Ns(publication), evidence.PublishedNs);
        var reads = proxy.Reads;
        Assert.Equal(evidence, await reader.ReadAsync(original, default));
        Assert.Equal(reads, proxy.Reads);
        var altered = original with { EsDailyInputs = original.EsDailyInputs with { Observation = original.EsDailyInputs.Observation with { Ema20 = 101 } } };
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => reader.ReadAsync(altered, default));
        Assert.Equal("ES_DAILY.ORIGINAL_CAUSAL_INDICATORS_CHANGED", error.Message);
    }

    [Fact]
    public void Projection_time_matching_accepts_exact_truncation_only()
    {
        var actual = new DateTime(2026, 12, 4, 22, 0, 0, DateTimeKind.Utc).AddTicks(17);
        Assert.True(EsDailyIndicatorReceiptReader.SameCapturedTime(actual, actual));
        Assert.True(EsDailyIndicatorReceiptReader.SameCapturedTime(actual, actual.AddTicks(-7)));
        Assert.False(EsDailyIndicatorReceiptReader.SameCapturedTime(actual, actual.AddTicks(3)));
        Assert.False(EsDailyIndicatorReceiptReader.SameCapturedTime(actual, actual.AddTicks(-17)));
    }

    [Theory]
    [InlineData("valid")]
    [InlineData("close")]
    [InlineData("foreignContract")]
    [InlineData("foreignDate")]
    [InlineData("differentEnd")]
    [InlineData("adjustedSeries")]
    [InlineData("checkpoint")]
    [InlineData("missingAudit")]
    [InlineData("alteredAuditHash")]
    [InlineData("futurePublication")]
    public async Task ContinuousEmaAndContractAtrRequireExactAuditedUnderlyingBarProof(string mutation)
    {
        const string contract = "ES20261218"; var date = new DateOnly(2026, 11, 4);
        var end = new DateTimeOffset(2026, 11, 3, 23, 5, 0, TimeSpan.Zero); var publication = end.AddSeconds(1);
        var canonical = MarketSeriesIdentity.ForContract(contract);
        var continuous = MarketSeriesIdentity.ForFuturesSeries(new("ES", "calendar-front", "unadjusted", 1));
        var originalBar = new FuturesTradeSessionBarReadModel { MarketSeriesIdentity = canonical,
            ObservationId = FuturesTradeSessionBarId.Create(canonical, TimeFrameType.FiveMinutes, end, 0), ContractId = contract,
            ValueDate = date, TimeFrame = TimeFrameType.FiveMinutes, IntervalStartUtc = end.AddMinutes(-5), IntervalEndUtc = end,
            Open = 100, High = 102, Low = 99, Close = 101, Volume = 50, TradeCount = 8, PriceVolumeSum = 5050,
            FirstMarketEventUtc = end.AddMinutes(-5), LastMarketEventUtc = end.AddMinutes(-1), IsComplete = true, IsValid = true,
            CalculationVersion = "original-minute-aggregation" };
        var emaBar = originalBar with { MarketSeriesIdentity = continuous,
            ObservationId = FuturesTradeSessionBarId.Create(continuous, TimeFrameType.FiveMinutes, end, 0) };
        var em = new MarketAnalyticsSignalMetadata { SignalKey = new(continuous, MarketAnalyticsSignalKind.Ema, TimeFrameType.FiveMinutes, "ema-v1"),
            ContractId = contract, ValueDate = date, ObservationId = emaBar.ObservationId, MarketDataAsOfUtc = originalBar.LastMarketEventUtc,
            CalculatedAtUtc = publication, IsValid = true };
        var ema = new FuturesEmaSignalGeneratedEvent { Id = Guid.NewGuid(), EntityId = new(continuous, TimeFrameType.FiveMinutes), Observation = emaBar,
            FuturesEmaSignal = new() { Metadata = em, Price = 101, IsWarm = true, Ema20 = 100, Ema50 = 99, Ema200 = 98 } };
        var entity = new FuturesAtrSignalEntityId(contract, date, TimeFrameType.FiveMinutes, 14);
        var command = new StartFuturesAtrSignalCommand(entity) { CommandId = Guid.NewGuid(), HistoricalSeed = [originalBar],
            Subject = new(ActorType.Command, StartFuturesAtrSignalCommand.Actor, StartFuturesAtrSignalCommand.Verb, entity.Format()) };
        var atr = new FuturesAtrSignalGeneratedEvent { Id = Guid.NewGuid(), CommandId = command.CommandId, EntityId = entity,
            FuturesAtrSignal = new() { ContractId = contract, ValueDate = date, TimePeriod = TimeFrameType.FiveMinutes, PeriodLength = 14,
                FuturesPrice = 101, AtrValue = 5, IsWarm = true, Metadata = em with { ObservationId = originalBar.ObservationId,
                    SignalKey = new(canonical, MarketAnalyticsSignalKind.Atr, TimeFrameType.FiveMinutes, "atr-v1") } },
            FuturesAtrCheckpoint = new() { LastObservationId = originalBar.ObservationId, LastIntervalEndUtc = end,
                LastMarketEventUtc = originalBar.LastMarketEventUtc, PreviousClose = 101 } };
        if (mutation == "close") command = command with { HistoricalSeed = [originalBar with { Close = 102 }] };
        if (mutation == "foreignContract") command = command with { HistoricalSeed = [originalBar with { ContractId = "NQ20261218" }] };
        if (mutation == "foreignDate") command = command with { HistoricalSeed = [originalBar with { ValueDate = date.AddDays(-1) }] };
        if (mutation == "differentEnd") command = command with { HistoricalSeed = [originalBar with { IntervalEndUtc = end.AddMinutes(-5) }] };
        if (mutation == "checkpoint") atr = atr with { FuturesAtrCheckpoint = atr.FuturesAtrCheckpoint with { LastObservationId = new(Guid.NewGuid()) } };
        if (mutation == "futurePublication") atr = atr with { FuturesAtrSignal = atr.FuturesAtrSignal with {
            Metadata = atr.FuturesAtrSignal.Metadata! with { CalculatedAtUtc = end.AddMinutes(1) } } };
        if (mutation == "adjustedSeries") ema = ema with { Observation = emaBar with { MarketSeriesIdentity = MarketSeriesIdentity.ForFuturesSeries(new("ES", "calendar-front", "back-adjusted", 1)) } };
        var source = DispatchProxy.Create<IEventSourceActorDbContext, ReceiptProxy>(); var proxy = (ReceiptProxy)(object)source;
        var audit = new CommandAuditMessagePackCodec().Serialize(command);
        if (mutation != "missingAudit") proxy.Audits[command.CommandId] = new(command.CommandId, command.StreamId,
            BoundedContextName.FuturesAtrSignalBoundedContext, nameof(StartFuturesAtrSignalCommand), publication.UtcDateTime, "",
            audit.Bytes, (short)audit.Format, audit.Version, mutation == "alteredAuditHash" ? new byte[32] : audit.Sha256);
        void Receipt(IEvent fact, long logId, string stream)
        {
            var row = new EventStreamReadModel { EventVersion = logId, StreamVersion = 1,
                EventTypeName = fact.GetType().AssemblyQualifiedName!, EventData = EventLogMessagePackCodec.Shared.Serialize(fact) };
            proxy.Windows[stream] = new(1, [new(1, AggregateCheckpointRowKind.SourceEvent, 1, row)]);
        }
        Receipt(ema, 101, new ActorSubject(ActorType.Command, GenerateFuturesEmaSignalCommand.Actor, GenerateFuturesEmaSignalCommand.Verb, ema.EntityId.Format()).StreamId);
        Receipt(atr, 102, new ActorSubject(ActorType.Command, GenerateFuturesAtrSignalCommand.Actor, GenerateFuturesAtrSignalCommand.Verb, entity.Format()).StreamId);
        var frozen = new GenerateFuturesItiSignalCommand { InputsFrozen = true, ContractId = contract, ValueDate = date,
            EsDailyInputs = new(new() { EmaObservationId = emaBar.ObservationId.Value, EmaBarEndUtc = end.UtcDateTime,
                EmaPublishedAtUtc = publication.UtcDateTime, Ema20 = 100, Ema50 = 99, Ema200 = 98,
                EventTimestampNanoseconds = Ns(end.AddSeconds(2).UtcDateTime) }, new(contract, 5, originalBar.LastMarketEventUtc.UtcDateTime, publication.UtcDateTime, 0), date) };
        using var reader = new EsDailyIndicatorReceiptReader(source);
        if (mutation != "valid")
        {
            var error = await Assert.ThrowsAsync<InvalidOperationException>(() => reader.ReadAsync(frozen, default));
            Assert.Equal("ES_DAILY.CAUSAL_INDICATOR_RECEIPTS_UNAVAILABLE", error.Message);
        }
        else
        {
            var evidence = await reader.ReadAsync(frozen, default);
            Assert.Equal(101, evidence.EmaEventLogId); Assert.Equal(102, evidence.AtrEventLogId);
            Assert.NotNull(reader.LastQualifiedLineage); Assert.NotEqual(reader.LastQualifiedLineage.EmaObservationId, reader.LastQualifiedLineage.AtrObservationId);
            Assert.Equal(64, reader.LastQualifiedLineage.SourceBarSha256.Length);
            // The actor admission path independently derives this proof from the same immutable source receipts.
            var verified = await EsDailyIndicatorLineage.ReadAsync(source, ema, atr, default);
            Assert.Equal(reader.LastQualifiedLineage, verified); Assert.Equal(2, proxy.AuditReads);
        }
    }
    static long Ns(DateTime value) => (value.Ticks - DateTime.UnixEpoch.Ticks) * 100;
}
