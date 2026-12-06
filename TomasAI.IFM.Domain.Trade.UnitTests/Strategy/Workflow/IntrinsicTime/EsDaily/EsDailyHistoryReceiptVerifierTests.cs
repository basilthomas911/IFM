using NSubstitute;
using TomasAI.IFM.Application.Serialization;
using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.History;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventSourcing.ViewModels;

namespace TomasAI.IFM.Domain.Trade.UnitTests.Strategy.Workflow.IntrinsicTime.EsDaily;

public sealed class EsDailyHistoryReceiptVerifierTests
{
    static (AcceptEsDailyHistorySessionCommand Command, EsDailySessionHistoryCompletedEvent Source) Fixture()
    {
        var id = new EsDailySessionEntityId(Guid.NewGuid(), new(2026, 11, 2), "ES20261218", "CompletedSecondBars.v1");
        var fact = new EsDailySessionHistoryCompletedEvent
        {
            Id = Guid.NewGuid(), EventId = 71, EntityId = id, CommandId = Guid.NewGuid(),
            Subject = new(ActorType.Event, EsDailySessionHistoryCompletedEvent.Actor, EsDailySessionHistoryCompletedEvent.Verb, id.Format()),
            Summary = new() { Date = id.Date, Contract = id.Contract, SourceLineage = id.SourceLineage,
                Eligible = true, EligibilityReason = "Qualified", SourceOrdinal = 700, CompletedThroughNs = 1793649600000000000 }
        };
        var command = new AcceptEsDailyHistorySessionCommand
        {
            CommandId = Guid.NewGuid(), EntityId = id.HistoryId,
            Subject = new(ActorType.Command, AcceptEsDailyHistorySessionCommand.Actor, AcceptEsDailyHistorySessionCommand.Verb, id.HistoryId.Format()),
            Session = fact.Summary with { CompletionEventId = fact.Id, CompletionEventLogId = fact.EventId, CompletionStreamVersion = 9 }
        };
        return (command, fact);
    }

    [Theory]
    [InlineData("valid", true)]
    [InlineData("missing", false)]
    [InlineData("wrong source stream", false)]
    [InlineData("wrong revision", false)]
    [InlineData("changed outcome", false)]
    [InlineData("changed source ordinal", false)]
    [InlineData("different scope", false)]
    public async Task Admission_requires_exact_committed_session_receipt(string change, bool expected)
    {
        var (command, fact) = Fixture(); var source = Substitute.For<IEventSourceActorDbContext>();
        if (change == "changed outcome") command = command with { Session = command.Session with { Waves = [new(EsDailyHistoryClock.Bear, -1, 1, 2, true, true)] } };
        if (change == "changed source ordinal") command = command with { Session = command.Session with { SourceOrdinal = 701 } };
        if (change == "different scope") command = command with { EntityId = command.EntityId with { ScopeId = Guid.NewGuid() } };
        var row = new EventLogReadModel(101, nameof(EsDailySessionHistoryCompletedEvent), typeof(EsDailySessionHistoryCompletedEvent).AssemblyQualifiedName!,
            fact.EventId, EventLogMessagePackCodec.Shared.Serialize(fact), fact.CommandId, "2026-11-02T21:00:00Z", change == "wrong revision" ? 8 : 9);
        source.GetEventLogByEventIdAsync(71, Arg.Any<CancellationToken>()).Returns(change == "missing" ? null : row);
        source.GetEventStreamIdFromDbAsync(fact.EntityId.CommandStream).Returns(new EventStreamIdReadModel(change == "wrong source stream" ? 102 : 101, fact.EntityId.CommandStream));
        Assert.Equal(expected, await new EsDailyHistoryReceiptVerifier(source).VerifyAsync(command));
    }
}
