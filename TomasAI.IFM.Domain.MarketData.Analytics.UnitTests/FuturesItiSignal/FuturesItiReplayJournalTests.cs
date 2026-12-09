using System.Buffers;
using MessagePack;
using TomasAI.IFM.Domain.MarketData.Analytics.FuturesItiSignal.Command.State;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Commands;
using TomasAI.IFM.Shared.EventModelActor;

namespace TomasAI.IFM.Domain.MarketData.Analytics.UnitTests.FuturesItiSignal;

public sealed class FuturesItiReplayJournalTests
{
    static readonly DateTimeOffset At = new(2026, 12, 7, 14, 30, 0, TimeSpan.Zero);
    static GenerateFuturesItiSignalCommand Source() => new("ES20261218", new(2026, 12, 7), TimeFrameType.Daily,
        At.UtcDateTime, 7400.25, 0) { CommandId = Guid.NewGuid(), InputsFrozen = true };
    static MessageOrigin Origin() => new(At, "backtesting/journal-test", Guid.NewGuid(), Guid.NewGuid(),
        Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
    static FuturesItiJournalEnvelope Original(GenerateFuturesItiSignalCommand source, MessageOrigin? origin)
        => new(source, origin?.OriginatedAtUtc.UtcTicks ?? 0, origin?.ClockDomainId, origin?.RunId, origin?.Generation, origin?.CausationId);

    [Fact]
    public void Unknown_and_unframed_journal_bytes_keep_the_exact_original_six_keys()
    {
        foreach (var origin in new MessageOrigin?[] { null, new(At, "system") })
        {
            var source = Source(); if (origin is not null) MessageOrigins.Restore(source, origin);
            var expected = MessagePackSerializer.Serialize(Original(source, origin));
            var actual = FuturesItiJournalEnvelope.Encode(source);
            Assert.Equal(expected, actual);
            var reader = new MessagePackReader(new ReadOnlySequence<byte>(actual)); Assert.Equal(6, reader.ReadArrayHeader());
            var decoded = FuturesItiJournalEnvelope.Decode(actual, 9);
            Assert.Equal(origin, MessageOrigins.Get(decoded)); Assert.Equal(9, decoded.JournalSequence);
        }
    }
    [Fact]
    public void Framed_journal_preserves_all_origin_fields_and_retry_payload_bytes()
    {
        var source = Source(); var origin = Origin(); MessageOrigins.Restore(source, origin);
        var encoded = FuturesItiJournalEnvelope.Encode(source);
        var reader = new MessagePackReader(new ReadOnlySequence<byte>(encoded)); Assert.Equal(2, reader.ReadArrayHeader());
        var restored = FuturesItiJournalEnvelope.Decode(encoded, 77);
        Assert.Equal(origin, MessageOrigins.Get(restored)); Assert.Equal(77, restored.JournalSequence);
        Assert.Equal(encoded, restored.JournalPayload); Assert.Equal(encoded, FuturesItiJournalEnvelope.Encode(restored));
    }
    [Fact]
    public void Replay_wrapper_cannot_change_the_original_origin_fields()
    {
        var source = Source(); var origin = Origin();
        var original = Original(source, origin) with { OriginUtcTicks = origin.OriginatedAtUtc.UtcTicks + 1 };
        var bytes = MessagePackSerializer.Serialize(new FuturesItiReplayJournalEnvelope(original, MessageOriginBinary.Serialize(origin)));
        Assert.Throws<InvalidDataException>(() => FuturesItiJournalEnvelope.Decode(bytes, 0));
    }
    [Fact]
    public void A_capture_owned_creation_is_distinct_from_forwarding_unknown_legacy_provenance()
    {
        var source = Source(); var bytes = FuturesItiJournalEnvelope.Encode(source); var capture = Origin();
        Assert.Null(MessageOrigins.Get(FuturesItiJournalEnvelope.Decode(bytes, 0)));
        var created = FuturesItiJournalEnvelope.DecodeCapturedReplayInput(bytes, 0, capture);
        var origin = MessageOrigins.Get(created)!;
        Assert.Equal(capture.ReplayFrameId, origin.ReplayFrameId); Assert.Equal(source.CommandId, origin.ReplayMessageId);
        Assert.Equal(capture.ReplayMessageId, origin.CausationId);
        Assert.Null(MessageOrigins.Get(FuturesItiJournalEnvelope.Decode(bytes, 0)));
    }
    [Fact]
    public void A_known_legacy_origin_is_never_upgraded_to_another_replay_frame()
    {
        var source = Source(); var capture = Origin();
        MessageOrigins.Restore(source, new(At, capture.ClockDomainId, capture.RunId, capture.Generation));
        var bytes = FuturesItiJournalEnvelope.Encode(source);
        Assert.Throws<InvalidDataException>(() => FuturesItiJournalEnvelope.DecodeCapturedReplayInput(bytes, 0, capture));
    }
}
