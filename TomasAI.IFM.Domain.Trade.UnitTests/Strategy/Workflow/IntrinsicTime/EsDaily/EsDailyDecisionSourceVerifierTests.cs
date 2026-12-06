using NSubstitute;
using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventSourcing.ViewModels;

namespace TomasAI.IFM.Domain.Trade.UnitTests.Strategy.Workflow.IntrinsicTime.EsDaily;

public sealed class EsDailyDecisionSourceVerifierTests
{
    [Theory]
    [InlineData(329, 330)]
    [InlineData(330, 375)]
    [InlineData(374, 375)]
    public void Bearish_entry_deadline_preserves_early_and_late_window_ownership(int signalMinutes, int deadlineMinutes)
    {
        var open = new DateTime(2026, 11, 2, 14, 30, 0, DateTimeKind.Utc);
        var activation = new EsDailySessionActivation { RthOpenUtc = open, FlattenUtc = open.AddMinutes(385) };
        var decision = new EsDailyEntryDecision { Policy = "ES.Daily.AfternoonBear.ExtensionShort.v1",
            SignalNs = (open.AddMinutes(signalMinutes).Ticks - DateTime.UnixEpoch.Ticks) * 100 };
        Assert.Equal(open.AddMinutes(deadlineMinutes), EsDailyDecisionSourceVerifier.EntryWindowEnd(activation, decision));
        Assert.Equal(open.AddMinutes(195), EsDailyDecisionSourceVerifier.EntryWindowEnd(
            activation with { FlattenUtc = open.AddMinutes(195) }, decision));
    }

    [Theory]
    [InlineData("valid", true)]
    [InlineData("capture-only", false)]
    [InlineData("wrong stream", false)]
    [InlineData("changed side", false)]
    [InlineData("changed filter", false)]
    [InlineData("changed assignment", false)]
    [InlineData("changed publication", false)]
    [InlineData("extended entry window", false)]
    public async Task Only_the_exact_committed_trade_decision_can_authorize_selection(string change, bool expected)
    {
        var source = Substitute.For<IEventSourceActorDbContext>();
        var id = new EsDailySessionEntityId(Guid.NewGuid(), new(2026, 11, 2), "ES20261218", "RawWithInitialBarCalibration.v1");
        var decision = new EsDailyEntryDecision { Id = Guid.NewGuid(), Accepted = true, TradeDirection = -1,
            Policy = "ES.Daily.AfternoonBull.ExtensionFade.v1", Reason = "BaselinePressureCompatible" };
        var activation = new EsDailySessionActivation { CaptureOnly = change == "capture-only", SourceEpoch = Guid.NewGuid(),
            Portfolio = new(id.ScopeId, 1, "strategy-workflow.es-daily-portfolio", new('a', 64)), AssignmentId = Guid.NewGuid(),
            AssignmentRevision = 7, CalendarVersion = "Fixture", RthOpenUtc = new(2026, 11, 2, 14, 30, 0, DateTimeKind.Utc),
            FlattenUtc = new(2026, 11, 2, 20, 55, 0, DateTimeKind.Utc) };
        var fact = new EsDailySessionStateSnapshottedEvent
        {
            Id = Guid.NewGuid(), EntityId = id, EventId = 91, CommandId = Guid.NewGuid(),
            Subject = new(ActorType.Event, EsDailySessionStateSnapshottedEvent.Actor, EsDailySessionStateSnapshottedEvent.Verb, id.Format()),
            Definition = new() { Id = id, Revision = 2, Activation = activation, CapacityDecisionId = decision.Id, Decisions = [decision] },
            NewDecisionIds = [decision.Id]
        };
        var evidence = new EsDailyEntryEvidence
        {
            DecisionEventLogId = 91, DecisionStreamVersion = 3, DecisionSourceEventId = fact.Id, SessionId = id,
            Decision = decision, Portfolio = activation.Portfolio, AssignmentId = activation.AssignmentId,
            AssignmentRevision = activation.AssignmentRevision, SourceEpoch = activation.SourceEpoch,
            CalendarVersion = activation.CalendarVersion, FlattenAtUtc = activation.FlattenUtc,
            EntryWindowEndUtc = activation.RthOpenUtc.AddMinutes(330)
        };
        evidence = change switch
        {
            "changed side" => evidence with { Decision = decision with { TradeDirection = 1 } },
            "changed filter" => evidence with { Decision = decision with { Reason = "BaselineFallbackMissingContext" } },
            "changed assignment" => evidence with { AssignmentRevision = 8 },
            "changed publication" => evidence with { Portfolio = activation.Portfolio with { Version = 2 } },
            "extended entry window" => evidence with { EntryWindowEndUtc = activation.FlattenUtc },
            _ => evidence
        };
        source.GetEventLogByEventIdAsync(91, Arg.Any<CancellationToken>()).Returns(new EventLogReadModel(101,
            nameof(EsDailySessionStateSnapshottedEvent), typeof(EsDailySessionStateSnapshottedEvent).AssemblyQualifiedName!, 91,
            EventLogMessagePackCodec.Shared.Serialize(fact), fact.CommandId, "2026-11-02T19:00:00Z", 3));
        source.GetEventStreamIdFromDbAsync(id.CommandStream).Returns(new EventStreamIdReadModel(change == "wrong stream" ? 102 : 101, id.CommandStream));
        Assert.Equal(expected, await new EsDailyDecisionSourceVerifier(source).VerifyAsync(evidence));
    }
}
