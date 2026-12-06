using MessagePack;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Commands;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily;

namespace TomasAI.IFM.Domain.Trade.UnitTests.Strategy.Workflow.IntrinsicTime.EsDaily;

public sealed class EsDailyNativeCommandFactoryTests
{
    static readonly DateTime At = new(2026, 12, 7, 14, 30, 0, DateTimeKind.Utc);
    static readonly DateOnly Date = new(2026, 12, 7);
    static readonly Guid Epoch = Guid.Parse("c4aad253-e72c-4784-b748-1f4888bcb918");
    static GenerateFuturesItiSignalCommand Source(long ordinal)
    {
        var cursor = new FuturesItiSourceCursor("GLBX.MDP3", 1, 123, Epoch, ordinal, 1234, At, At);
        return new("ES20261218", Date, TimeFrameType.Daily, At, 6000.25, 0)
        {
            InputsFrozen = true, SourceCursor = cursor,
            CommandId = EsDailyNativeCommandFactory.SourceIdentity("ES20261218", Date, cursor),
            MorningObservation = new() { SourceId = Guid.NewGuid(), Size = 7, TradeUsable = true, ContractVerified = true,
                EventTimestampNanoseconds = (At.Ticks - DateTime.UnixEpoch.Ticks) * 100 + 17 }
        };
    }
    static readonly EsDailySessionEntityId Session = new(Guid.Parse("94897128-18b5-42e2-87a3-0b88acf39004"), Date, "ES20261218", "Raw.v1");

    [Fact]
    public void Original_trade_identity_and_nanoseconds_survive_transport_and_repeat_without_session_revision()
    {
        var sources = new[] { Source(101), Source(102) };
        var command = EsDailyNativeCommandFactory.Create(Session, Epoch, sources, [new(), new()]);
        var copy = MessagePackSerializer.Deserialize<ObserveEsDailyFramesCommand>(MessagePackSerializer.Serialize(command));
        Assert.Equal(0, copy.ExpectedRevision);
        Assert.Equal(command.CommandId, EsDailyNativeCommandFactory.Create(Session, Epoch, sources, [new(), new()]).CommandId);
        Assert.Equal(sources.Select(value => value.CommandId), copy.NativeCursor!.SourceIds);
        Assert.Equal(101, copy.NativeCursor.FirstOrdinal);
        Assert.Equal(102, copy.NativeCursor.LastOrdinal);
        Assert.All(copy.Frames, value => { Assert.Equal(6000.25m, value.Price); Assert.Equal(7, value.Size);
            Assert.Equal(sources[0].MorningObservation!.EventTimestampNanoseconds, value.EventNs); });
        Assert.NotEqual(command.CommandId, EsDailyNativeCommandFactory.Create(Session, Epoch, [Source(103)], [new()]).CommandId);
    }

    [Theory]
    [InlineData("Unfrozen")]
    [InlineData("ForgedIdentity")]
    [InlineData("WrongContract")]
    [InlineData("WrongDate")]
    [InlineData("Quote")]
    [InlineData("WrongClock")]
    [InlineData("WrongTimestamp")]
    [InlineData("MissingSource")]
    [InlineData("WrongDataset")]
    [InlineData("Gap")]
    [InlineData("EpochFork")]
    public void Unqualified_or_changed_original_sources_fail_before_actor_dispatch(string fault)
    {
        var original = Source(101); var second = Source(102);
        original = fault switch
        {
            "Unfrozen" => original with { InputsFrozen = false },
            "ForgedIdentity" => original with { CommandId = Guid.NewGuid() },
            "WrongContract" => original with { ContractId = "NQ20261218" },
            "WrongDate" => original with { ValueDate = Date.AddDays(1) },
            "Quote" => original with { MorningObservation = original.MorningObservation! with { TradeUsable = false } },
            "WrongClock" => original with { Timestamp = DateTime.SpecifyKind(At, DateTimeKind.Unspecified) },
            "WrongTimestamp" => original with { MorningObservation = original.MorningObservation! with { EventTimestampNanoseconds = 1 } },
            "MissingSource" => original with { MorningObservation = original.MorningObservation! with { SourceId = Guid.Empty } },
            "WrongDataset" => original with { SourceCursor = original.SourceCursor! with { Dataset = "OTHER" } },
            _ => original
        };
        if (fault == "Gap") second = Source(103);
        if (fault == "EpochFork") second = second with { SourceCursor = second.SourceCursor! with { Epoch = Guid.NewGuid() } };
        Assert.Throws<ArgumentException>(() => EsDailyNativeCommandFactory.Create(Session, Epoch, [original, second], [new(), new()]));
    }
}
