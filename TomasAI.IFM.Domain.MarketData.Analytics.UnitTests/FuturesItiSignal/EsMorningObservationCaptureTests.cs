using MessagePack;
using TomasAI.IFM.Domain.MarketData.Analytics.FuturesItiSignal.Realtime;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Commands;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Common;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.FuturesEmaSignal;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.FuturesMarketPrice.Events;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.TickAggregation;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.TickAggregation.Events;
using Xunit;

namespace TomasAI.IFM.Domain.MarketData.Analytics.UnitTests.FuturesItiSignal;

public sealed class EsMorningObservationCaptureTests
{
    const string Contract = "ES20261218";
    static readonly DateTime End = new(2026, 10, 1, 13, 35, 0, DateTimeKind.Utc);
    static readonly DateOnly Day = new(2026, 10, 1);
    static FuturesMarketPriceUpdatedRealtimeEvent Source(DateTime time)
    {
        var ns = checked((time.Ticks - DateTime.UnixEpoch.Ticks) * 100 + 77);
        return new()
        {
            Id = Guid.NewGuid(),
            Price = new(Contract, 1, 1, default, Day, null, new(5000, 3, 91, time, time, StreamEpochId: Guid.NewGuid(), TradeOrdinal: 1)),
            SourceTrade = new FuturesTickTradeDataChangedEvent { TradeData = new FuturesTickTradeData(91, ns, ns, 0, 5000000000000, 5000, 3, 0, 0, 0) }
        };
    }
    static FuturesEmaSignalReadModel Ema(DateTime publication) => new()
    {
        Ema20 = 5001, Ema50 = 5000, Ema200 = 4999, IsWarm = true,
        Metadata = new() { ContractId = Contract, ValueDate = Day, ObservationId = new(Guid.NewGuid()), IsValid = true,
            MarketDataAsOfUtc = End.AddTicks(-1), CalculatedAtUtc = publication,
            SignalKey = new(MarketSeriesIdentity.ForContract(Contract), default, TimeFrameType.FiveMinutes, "ema-v1") }
    };

    [Fact]
    public void Scheduled_one_second_and_actual_publication_are_both_required()
    {
        var ema = Ema(End.AddMilliseconds(200));
        Assert.Equal("MORNING.COMPLETED_EMA_NOT_CAUSAL", EsMorningObservationCapture.Capture(Source(End.AddMilliseconds(999)), ema).UnavailableReason);
        var atBoundary = EsMorningObservationCapture.Capture(Source(End.AddSeconds(1)), ema);
        Assert.Null(atBoundary.UnavailableReason);Assert.Equal(End, atBoundary.EmaBarEndUtc);
        Assert.Equal(End.AddMilliseconds(200), atBoundary.EmaPublishedAtUtc);
        Assert.Equal("MORNING.COMPLETED_EMA_NOT_CAUSAL", EsMorningObservationCapture.Capture(Source(End.AddSeconds(1)), Ema(End.AddSeconds(2))).UnavailableReason);
        Assert.Null(EsMorningObservationCapture.Capture(Source(End.AddSeconds(2)), Ema(End.AddSeconds(2))).UnavailableReason);
    }

    [Fact]
    public void Frozen_command_copy_and_MessagePack_preserve_actual_size_and_subtick_nanoseconds()
    {
        var source = Source(End.AddSeconds(1));
        var frozen = EsMorningObservationCapture.Capture(source, Ema(End));
        Assert.Equal(77, frozen.EventTimestampNanoseconds % 100);
        var command = new GenerateFuturesItiSignalCommand(Contract, Day, TimeFrameType.Daily, End.AddSeconds(1), 5000, 0)
            { MorningObservation = frozen, InputsFrozen = true };
        var restored = MessagePackSerializer.Deserialize<GenerateFuturesItiSignalCommand>(MessagePackSerializer.Serialize(command with { VixFuturesPrice = 0 }));
        Assert.Equal(frozen, restored.MorningObservation);Assert.Equal(3, restored.MorningObservation!.Size);
        // Legacy payload with no appended evidence remains readable and cannot become qualified evidence.
        var legacy = MessagePackSerializer.Deserialize<GenerateFuturesItiSignalCommand>(MessagePackSerializer.Serialize(command with { MorningObservation = null }));
        Assert.Null(legacy.MorningObservation);
    }

    [Fact]
    public void Missing_original_data_or_provisional_EMA_cannot_be_used_for_new_candidates()
    {
        var source = Source(End.AddSeconds(1));
        Assert.Equal("MORNING.NANOSECOND_SOURCE_UNAVAILABLE", EsMorningObservationCapture.Capture(source with { SourceTrade = null }, Ema(End)).UnavailableReason);
        Assert.Equal("MORNING.COMPLETED_EMA_UNAVAILABLE", EsMorningObservationCapture.Capture(source, Ema(End) with { IsProvisional = true }).UnavailableReason);
        Assert.Throws<InvalidDataException>(() => EsMorningObservationCapture.Capture(source with
        { SourceTrade = source.SourceTrade! with { TradeData = source.SourceTrade.TradeData with { Size = 4 } } }, Ema(End)));
    }
}
