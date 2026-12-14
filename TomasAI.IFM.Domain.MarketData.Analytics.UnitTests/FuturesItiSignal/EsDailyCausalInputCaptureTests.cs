using MessagePack;
using TomasAI.IFM.Domain.MarketData.Analytics.FuturesItiSignal.Realtime;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Common;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Commands;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.FuturesEmaSignal;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.ViewModels;

namespace TomasAI.IFM.Domain.MarketData.Analytics.UnitTests.FuturesItiSignal;

public sealed class EsDailyCausalInputCaptureTests
{
    const string Contract = "ES20261218";
    static readonly DateOnly Date = new(2026, 12, 7);
    static readonly DateTime End = new(2026, 12, 7, 14, 30, 0, DateTimeKind.Utc);
    static EsMorningFrozenObservation Raw(DateTime at) => new() { SourceId = Guid.NewGuid(), Size = 5,
        EventTimestampNanoseconds = (at.Ticks - DateTime.UnixEpoch.Ticks) * 100, ContractVerified = true, TradeUsable = true,
        UnavailableReason = "MORNING.COMPLETED_EMA_NOT_CAUSAL" };
    static (FuturesEmaSignalReadModel Ema, FuturesAtrSignalReadModel Atr) Pair(DateTime end, long sequence)
    {
        var metadata = new MarketAnalyticsSignalMetadata { ContractId = Contract, ValueDate = Date, ObservationId = new(Guid.NewGuid()),
            SignalKey = new(MarketSeriesIdentity.ForContract(Contract), MarketAnalyticsSignalKind.Ema, TimeFrameType.FiveMinutes, "capture-test"),
            MarketDataAsOfUtc = end.AddTicks(-1), CalculatedAtUtc = end.AddMilliseconds(100), SourceSequence = sequence, IsValid = true };
        return (new() { Metadata = metadata, IsWarm = true, Ema20 = 6000, Ema50 = 5990, Ema200 = 5980 },
            new() { ContractId = Contract, ValueDate = Date, TimePeriod = TimeFrameType.FiveMinutes, PeriodLength = 14,
                AtrValue = 17, IsWarm = true, Metadata = metadata with { SignalKey = metadata.SignalKey with { SignalKind = MarketAnalyticsSignalKind.Atr } } });
    }

    [Fact]
    public void Continuous_EMA_and_contract_ATR_freeze_a_common_bar_candidate_without_equating_their_UUIDs()
    {
        var pair=Pair(End,7);
        var continuous=MarketSeriesIdentity.ForFuturesSeries(new("ES","calendar-front","unadjusted",1));
        var ema=pair.Ema with {Price=6000,Metadata=pair.Ema.Metadata with {SignalKey=pair.Ema.Metadata.SignalKey with {MarketSeriesIdentity=continuous}}};
        var atr=pair.Atr with {FuturesPrice=6000,Metadata=pair.Atr.Metadata! with {ObservationId=new(Guid.NewGuid())}};
        var capture=new EsDailyCausalInputCapture();
        var candidate=capture.Capture(Contract,Date,End.AddSeconds(2),Raw(End.AddSeconds(2)),ema,atr);
        Assert.NotNull(candidate);Assert.Equal(ema.Metadata.ObservationId.Value,candidate.Observation.EmaObservationId);
        Assert.Equal(atr.Metadata!.SourceSequence,candidate.Atr.SourceSequence);
        Assert.NotEqual(ema.Metadata.ObservationId,atr.Metadata.ObservationId);
        var original=new GenerateFuturesItiSignalCommand {EsDailyInputs=candidate};
        var wire=TomasAI.IFM.Domain.MarketData.Analytics.FuturesItiSignal.Command.State.FuturesItiJournalEnvelope.Encode(original);
        Assert.Equal(candidate,TomasAI.IFM.Domain.MarketData.Analytics.FuturesItiSignal.Command.State.FuturesItiJournalEnvelope.Decode(wire,0).EsDailyInputs);
        Assert.Null(new EsDailyCausalInputCapture().Capture(Contract,Date,End.AddSeconds(2),Raw(End.AddSeconds(2)),ema,
            atr with {Metadata=atr.Metadata with {SourceSequence=8}}));
        Assert.Null(new EsDailyCausalInputCapture().Capture(Contract,Date,End.AddSeconds(2),Raw(End.AddSeconds(2)),ema,
            atr with {FuturesPrice=6001}));
    }

    [Fact]
    public void Newly_published_common_cohort_is_retained_during_legacy_morning_one_second_delay_without_changing_legacy_admission()
    {
        var capture = new EsDailyCausalInputCapture(); var pair = Pair(End, 1); var at = End.AddMilliseconds(500); var legacy = Raw(at);
        var original = capture.Capture(Contract, Date, at, legacy, pair.Ema, pair.Atr);
        Assert.NotNull(original); Assert.Equal(6000, original.Observation.Ema20);
        Assert.Equal(End, original.Observation.EmaBarEndUtc); Assert.Null(original.Observation.UnavailableReason);
        Assert.Null(legacy.Ema20); Assert.Equal("MORNING.COMPLETED_EMA_NOT_CAUSAL", legacy.UnavailableReason);
        var command = new GenerateFuturesItiSignalCommand { EsDailyInputs = original, MorningObservation = legacy };
        var transport = MessagePackSerializer.Deserialize<GenerateFuturesItiSignalCommand>(MessagePackSerializer.Serialize(command with { FuturesPrice = 6001 }));
        Assert.Equal(original, transport.EsDailyInputs); Assert.Equal(legacy, transport.MorningObservation);
    }

    [Fact]
    public void Independent_publications_use_the_prior_common_cohort_until_both_new_facts_are_causal()
    {
        var capture = new EsDailyCausalInputCapture(); var first = Pair(End, 1); var second = Pair(End.AddMinutes(5), 2);
        var prior = capture.Capture(Contract, Date, End.AddSeconds(1), Raw(End.AddSeconds(1)), first.Ema, first.Atr)!;
        var at = End.AddMinutes(5).AddMilliseconds(500); var raw = Raw(at);
        var mixed = capture.Capture(Contract, Date, at, raw, second.Ema, first.Atr)!;
        Assert.Equal(prior.Atr, mixed.Atr); Assert.Equal(prior.Observation.EmaObservationId, mixed.Observation.EmaObservationId);
        Assert.Equal(raw.SourceId, mixed.Observation.SourceId); Assert.Equal(raw.EventTimestampNanoseconds, mixed.Observation.EventTimestampNanoseconds);
        var future = second.Atr with { Metadata = second.Atr.Metadata! with { CalculatedAtUtc = at.AddSeconds(1) } };
        Assert.Equal(prior.Atr, capture.Capture(Contract, Date, at, raw, second.Ema, future)!.Atr);
        var complete = capture.Capture(Contract, Date, at, raw, second.Ema, second.Atr)!;
        Assert.Equal(2, complete.Atr.SourceSequence); Assert.Equal(second.Ema.Metadata.ObservationId.Value, complete.Observation.EmaObservationId);
        Assert.Equal(1, prior.Atr.SourceSequence);
    }

    [Fact]
    public void Session_and_contract_caches_do_not_leak_and_prior_session_ATR_ownership_is_explicit()
    {
        var capture = new EsDailyCausalInputCapture(); var pair = Pair(End, 1); var at = End.AddSeconds(1);
        Assert.NotNull(capture.Capture(Contract, Date, at, Raw(at), pair.Ema, pair.Atr));
        Assert.Null(capture.Capture("ES20270319", Date, at, Raw(at), null, null));
        Assert.Null(capture.Capture(Contract, Date.AddDays(1), at.AddDays(1), Raw(at.AddDays(1)), null, null));
        var next = capture.Capture(Contract, Date.AddDays(1), at.AddDays(1), Raw(at.AddDays(1)), pair.Ema, pair.Atr)!;
        Assert.Equal(Date, next.AtrValueDate);
    }
}
