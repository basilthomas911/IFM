using MessagePack;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.History;
using TomasAI.IFM.Shared.EventModelActor;

namespace TomasAI.IFM.Domain.Trade.UnitTests.Strategy.Workflow.IntrinsicTime.EsDaily;

public sealed class EsDailyHistoryTests
{
    [Fact]
    public void Runtime_pressure_context_keeps_identical_counts_and_receipts_without_copying_guard_history_into_every_tick_checkpoint()
    {
        var state = new EsDailyHistoryCommandState();
        for (var day = 1; day <= 7; day++) Assert.True(Command(day, day - 1).Execute(state).Success);
        var full = state.Definition!; var before = MessagePackSerializer.Serialize(full);
        var prior = Enumerable.Range(3, 5).Select(day => new DateOnly(2026, 10, day)).ToArray();
        var runtime = EsDailyPressureHistoryContext.Select(full, prior);
        Assert.Equal(full.Id, runtime.Id); Assert.Equal(full.Revision, runtime.Revision);
        Assert.Equal(5, runtime.Sessions.Length); Assert.Empty(runtime.Operations); Assert.Empty(runtime.Calibrations);
        Assert.All(runtime.Sessions, session => Assert.Empty(session.MorningRows));
        foreach (var clock in Enum.GetValues<EsDailyHistoryClock>())
            foreach (var direction in new[] { -1, 1 })
            {
                var expected = EsDailyHistoryCalculations.FailureContext(full, new(2026, 10, 8), prior, clock, direction);
                var actual = EsDailyHistoryCalculations.FailureContext(runtime, new(2026, 10, 8), prior, clock, direction);
                Assert.Equal(expected.Qualified, actual.Qualified); Assert.Equal(expected.Resolved, actual.Resolved);
                Assert.Equal(expected.Failed, actual.Failed); Assert.Equal(expected.Severity, actual.Severity);
                Assert.Equal(expected.CompletionEvents, actual.CompletionEvents); Assert.Equal(expected.MaximumSourceNs, actual.MaximumSourceNs);
            }
        Assert.Equal(before, MessagePackSerializer.Serialize(full));
        Assert.Throws<InvalidOperationException>(() => EsDailyHistoryCalculations.Guard(runtime, new(2026, 11, 1), full.Sessions.Select(session => session.Date).ToArray()));
    }
    [Fact]
    public void Creation_plus_complete_checkpoint_plus_suffix_restores_the_same_history()
    {
        var state = new EsDailyHistoryCommandState();
        var commands = Enumerable.Range(1, 7).Select(day => Command(day, day - 1)).ToArray();
        foreach (var command in commands) command.Execute(state);
        var facts = state.Events.OfType<EsDailyHistoryStateSnapshottedEvent>().ToArray();
        var restored = new EsDailyHistoryCommandState();
        restored.Update(facts[0], commands[0]); restored.Update(facts[5], commands[5]); restored.Update(facts[6], commands[6]);
        Assert.Equal(MessagePackSerializer.Serialize(state.Definition), MessagePackSerializer.Serialize(restored.Definition));
        var incompatible = facts[6] with { Definition = facts[6].Definition with
        { Operations = facts[6].Definition.Operations.Select((value, index) => index == 0 ? value with { RequestHash = new('f', 64) } : value).ToArray() } };
        var bad = new EsDailyHistoryCommandState(); bad.Update(facts[0], commands[0]);
        Assert.Throws<InvalidDataException>(() => bad.Update(incompatible, commands[6]));
    }

    [Fact]
    public void Monthly_guard_is_a_committed_immutable_calculation_and_later_sessions_do_not_rewrite_it()
    {
        var state = new EsDailyHistoryCommandState();
        for (var day = 1; day <= 5; day++) Assert.True(Command(day, day - 1).Execute(state).Success);
        var command = new CalculateEsDailyGuardCommand
        {
            CommandId = Guid.NewGuid(), EntityId = Id, ExpectedRevision = 5, ForecastMonth = new(2026, 11, 1),
            ExpectedSessions = Enumerable.Range(1, 5).Select(day => new DateOnly(2026, 10, day)).ToArray(),
            Subject = new(ActorType.Command, CalculateEsDailyGuardCommand.Actor, CalculateEsDailyGuardCommand.Verb, Id.Format())
        };
        Assert.True(command.Execute(state).Success); var count = state.Events.Count;
        Assert.True(command.Execute(state).Success); Assert.Equal(count, state.Events.Count);
        var calculated = Assert.Single(state.Events.OfType<EsDailyGuardCalibratedEvent>());
        Assert.Equal(5, calculated.Calibration.HistoryRevision); Assert.Equal(5, calculated.Calibration.Guard.HistoryWaves);
        Assert.Equal(.526, calculated.Calibration.Guard.AtrQ40, 12); Assert.Equal(.1, calculated.Calibration.Guard.EfficiencyQ40);
        var frozen = MessagePackSerializer.Serialize(calculated.Calibration);
        Assert.True(Command(6, 6).Execute(state).Success);
        Assert.Equal(frozen, MessagePackSerializer.Serialize(Assert.Single(state.Definition!.Calibrations)));
        var before = state.Definition.Revision;
        Assert.Throws<InvalidOperationException>(() => (command with { CommandId = Guid.NewGuid(), ExpectedRevision = before,
            ExpectedSessions = command.ExpectedSessions.Append(new(2026, 10, 7)).ToArray() }).Execute(state));
        Assert.Equal(before, state.Definition.Revision);
    }

    static readonly EsDailyHistoryEntityId Id = new(Guid.NewGuid(), "CompletedSecondBars.v1");
    static AcceptEsDailyHistorySessionCommand Command(int day, long revision, bool zeroWaves = false) => new()
    {
        CommandId = Guid.NewGuid(), EntityId = Id, ExpectedRevision = revision,
        Subject = new(ActorType.Command, AcceptEsDailyHistorySessionCommand.Actor, AcceptEsDailyHistorySessionCommand.Verb, Id.Format()),
        Session = new()
        {
            Date = new(2026, 10, day), Contract = day < 4 ? "ES20260918" : "ES20261218",
            Eligible = true, EligibilityReason = "QualifiedFixture", SourceLineage = Id.SourceLineage,
            SourceOrdinal = 100, CompletedThroughNs = 10000 + day, CompletionEventId = Guid.NewGuid(), CompletionEventLogId = 1000 + day, CompletionStreamVersion = 2,
            Waves = zeroWaves ? [] : [new(EsDailyHistoryClock.Bear, -1, 100, 200, day % 2 == 0, true), new(EsDailyHistoryClock.Bear, -1, 300, 400, false, false)],
            MorningRows = [new(100, .5 + day / 100d, .1, .2, .3, .05)]
        }
    };

    [Fact]
    public void Commands_apply_events_once_and_replay_without_mutating_published_input()
    {
        var state = new EsDailyHistoryCommandState(); var command = Command(1, 0);
        Assert.True(command.Execute(state).Success); Assert.True(command.Execute(state).Success);
        Assert.Equal(1, state.Definition!.Revision); Assert.Single(state.Events);
        var snapshot = MessagePackSerializer.Deserialize<EsDailyHistoryStateSnapshottedEvent>(MessagePackSerializer.Serialize((EsDailyHistoryStateSnapshottedEvent)state.Events.Single()));
        var restored = new EsDailyHistoryCommandState(); Assert.True(restored.Update(snapshot, command));
        Assert.Equal(state.Definition.Sessions[0].CompletionEventId, restored.Definition!.Sessions[0].CompletionEventId);
        state.Definition.Sessions[0].Waves[0] = new(EsDailyHistoryClock.Bull, 1, 100, 200, true, true);
        Assert.Equal(EsDailyHistoryClock.Bear, state.Definition.Sessions[0].Waves[0].Clock);
        Assert.Throws<InvalidOperationException>(() => (command with { Session = command.Session with { Contract = "Other" } }).Execute(state));
        Assert.Throws<InvalidOperationException>(() => Command(2, 0).Execute(state));
    }

    [Fact]
    public void Five_prior_sessions_include_zero_waves_exclude_unresolved_and_survive_contract_roll()
    {
        var state = new EsDailyHistoryCommandState();
        for (var day = 1; day <= 5; day++) Assert.True(Command(day, day - 1, day == 3).Execute(state).Success);
        var expected = Enumerable.Range(1, 5).Select(day => new DateOnly(2026, 10, day)).ToArray();
        var context = EsDailyHistoryCalculations.FailureContext(state.Definition!, new(2026, 10, 6), expected, EsDailyHistoryClock.Bear, -1);
        Assert.True(context.Qualified); Assert.Equal(5, context.PriorSessions); Assert.Equal(4, context.Resolved);
        Assert.Equal(2, context.Failed); Assert.Equal(.5, context.Severity); Assert.Equal(5, context.CompletionEvents.Length);
        Assert.False(EsDailyHistoryCalculations.FailureContext(state.Definition!, new(2026, 10, 6), expected, EsDailyHistoryClock.Bull, 1).Qualified);
    }

    [Fact]
    public void Missing_expected_history_blocks_instead_of_faking_cold_start()
    {
        var state = new EsDailyHistoryCommandState(); Assert.True(Command(1, 0).Execute(state).Success);
        Assert.Throws<InvalidOperationException>(() => EsDailyHistoryCalculations.FailureContext(state.Definition!, new(2026, 10, 3),
            [new(2026, 10, 1), new(2026, 10, 2)], EsDailyHistoryClock.Bear, -1));
        Assert.False(EsDailyHistoryCalculations.FailureContext(state.Definition!, new(2026, 10, 2), [new(2026, 10, 1)], EsDailyHistoryClock.Bear, -1).Qualified);
        Assert.Throws<ArgumentException>(() => EsDailyHistoryCalculations.FailureContext(state.Definition!, new(2026, 10, 1), [new(2026, 10, 1)], EsDailyHistoryClock.Bear, -1));
    }
}
