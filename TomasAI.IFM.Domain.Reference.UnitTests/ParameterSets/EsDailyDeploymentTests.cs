using MessagePack;
using TomasAI.IFM.Domain.Reference.ParameterSets.EsDaily;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Shared.EventModelActor;

namespace TomasAI.IFM.Domain.Reference.UnitTests.ParameterSets;

public sealed class EsDailyDeploymentTests
{
    [Fact]
    public void Saga_resumes_from_every_committed_checkpoint_without_reinterpreting_guard_or_history()
    {
        var state = new EsDailyDeploymentState(); var begin = Begin();
        Assert.True(begin.Execute(state).Success);
        var guard = new EsDailyGuardSnapshot { CalculationEventId = Guid.NewGuid(), CalculationEventLogId = 91,
            ForecastMonth = new(2026, 12, 1), HistoryFenceHash = new('a', 64) };
        var children = Enumerable.Range(0, 5).Select(_ => new ParameterVersionRef(Guid.NewGuid(), 1, "fixture", new('a', 64))).ToArray();
        var root = new ParameterVersionRef(begin.Request.Portfolio.ParameterSetId, 1, ParameterSchemaRegistry.EsDailyPortfolioComponent, new('b', 64));
        var receipt = new EsDailyDeploymentReceipt { Phase = EsDailyDeploymentPhase.GuardCalculated, Guard = guard };
        foreach (var phase in Enum.GetValues<EsDailyDeploymentPhase>().Skip(1))
        {
            receipt = receipt with { Phase = phase };
            if (phase >= EsDailyDeploymentPhase.ChildrenPublished) receipt = receipt with { Children = children };
            if (phase >= EsDailyDeploymentPhase.PortfolioPublished) receipt = receipt with { Portfolio = root };
            if (phase >= EsDailyDeploymentPhase.Assigned) receipt = receipt with { AssignmentId = begin.EntityId.Value, AssignmentRevision = 1, Activation = begin.Request.Activation };
            if (phase == EsDailyDeploymentPhase.Activated) receipt = receipt with { SessionRevision = 1 };
            var checkpoint = state.Events.OfType<EsDailyDeploymentStateSnapshottedEvent>().Last();
            var restored = new EsDailyDeploymentState();
            Assert.True(restored.Update(MessagePackSerializer.Deserialize<EsDailyDeploymentStateSnapshottedEvent>(MessagePackSerializer.Serialize(checkpoint)), begin));
            var command = Advance(state, receipt);
            Assert.True(command.Execute(state).Success); Assert.True(command.Execute(restored).Success);
            Assert.Equal(MessagePackSerializer.Serialize(state.Definition), MessagePackSerializer.Serialize(restored.Definition));
            var count = state.Events.Count; Assert.True(command.Execute(state).Success); Assert.Equal(count, state.Events.Count);
            Assert.Throws<InvalidOperationException>(() => (command with { Receipt = receipt with { Guard = guard with { AtrQ40 = 2 } } }).Execute(state));
        }
        Assert.Equal(EsDailyDeploymentPhase.Activated, state.Definition!.Receipt.Phase);
        Assert.Throws<ArgumentException>(() => Advance(state, receipt with { Phase = EsDailyDeploymentPhase.Requested }).Execute(state));
    }

    [Fact]
    public void Phase_skips_and_disabled_or_wrong_scope_deployments_cannot_activate()
    {
        var begin = Begin(); var state = new EsDailyDeploymentState();
        Assert.True(begin.Execute(state).Success);
        Assert.Throws<ArgumentException>(() => Advance(state, new() { Phase = EsDailyDeploymentPhase.Assigned,
            Guard = new(), AssignmentId = Guid.NewGuid(), AssignmentRevision = 1, Activation = begin.Request.Activation }).Execute(state));
        Assert.Equal(1, state.Definition!.Revision);
        Assert.Throws<ArgumentException>(() => (begin with { Request = begin.Request with
            { Portfolio = begin.Request.Portfolio with { Enabled = false } } }).Execute(new EsDailyDeploymentState()));
        Assert.Throws<ArgumentException>(() => (begin with { Request = begin.Request with
            { Portfolio = begin.Request.Portfolio with { Scope = new() { Root = "NQ" } } } }).Execute(new EsDailyDeploymentState()));
    }

    [Fact]
    public void Resume_records_a_new_checkpoint_without_changing_receipts_or_original_effect_identities()
    {
        var begin = Begin(); var state = new EsDailyDeploymentState();
        Assert.True(begin.Execute(state).Success);
        var receipt = new EsDailyDeploymentReceipt { Phase = EsDailyDeploymentPhase.GuardCalculated,
            Guard = new() { CalculationEventId = Guid.NewGuid(), CalculationEventLogId = 91 } };
        Assert.True(Advance(state, receipt).Execute(state).Success);
        var before = state.Definition!;
        var resume = new ResumeEsDailyDeploymentCommand
        {
            CommandId = Guid.NewGuid(), EntityId = before.Id, ExpectedRevision = before.Revision,
            Subject = new(ActorType.Command, ResumeEsDailyDeploymentCommand.Actor, ResumeEsDailyDeploymentCommand.Verb, before.Id.Format())
        };
        var originalEffect = EsDailyDeploymentCommands.Operation(before.Id, "publish/fixture/1");
        Assert.True(resume.Execute(state).Success);
        Assert.Equal(before.Revision + 1, state.Definition!.Revision);
        Assert.Equal(MessagePackSerializer.Serialize(before.Receipt), MessagePackSerializer.Serialize(state.Definition.Receipt));
        Assert.Equal(originalEffect, EsDailyDeploymentCommands.Operation(state.Definition.Id, "publish/fixture/1"));
        var count = state.Events.Count;
        Assert.True(resume.Execute(state).Success); Assert.Equal(count, state.Events.Count);
        Assert.Throws<InvalidOperationException>(() => (resume with { ExpectedRevision = state.Definition.Revision }).Execute(state));
        Assert.Throws<InvalidOperationException>(() => (resume with { CommandId = Guid.NewGuid() }).Execute(state));
    }

    static AdvanceEsDailyDeploymentCommand Advance(EsDailyDeploymentState state, EsDailyDeploymentReceipt receipt) => new()
    {
        CommandId = Guid.NewGuid(), EntityId = state.Definition!.Id, ExpectedRevision = state.Definition.Revision, Receipt = receipt,
        Subject = new(ActorType.Command, AdvanceEsDailyDeploymentCommand.Actor, AdvanceEsDailyDeploymentCommand.Verb, state.Definition.Id.Format())
    };
    static BeginEsDailyDeploymentCommand Begin()
    {
        var id = new EsDailyDeploymentId(Guid.NewGuid()); var scope = Guid.NewGuid();
        var session = new EsDailySessionEntityId(scope, new(2026, 12, 4), "ES20261218", "RawWithInitialBarCalibration.v1");
        return new()
        {
            CommandId = Guid.NewGuid(), EntityId = id, Subject = new(ActorType.Command, BeginEsDailyDeploymentCommand.Actor, BeginEsDailyDeploymentCommand.Verb, id.Format()),
            Request = new()
            {
                SessionId = session, Portfolio = new() { ParameterSetId = scope, Version = 1, Enabled = true, PortfolioId = 7, FundId = 101, AccountAlias = "Isolated-ES" },
                Strategies = Enum.GetValues<EsDailyStrategyKind>().Select(kind => new EsDailyStrategyParameterSet
                { Kind = kind, ParameterSetId = Guid.NewGuid(), Version = 1, Workflow = new(Guid.NewGuid(), 1, new('a', 64), default) }).ToArray(),
                Filter = new() { ParameterSetId = Guid.NewGuid(), Version = 1 }, GuardSetId = Guid.NewGuid(), GuardVersion = 1,
                GuardCalculation = new() { CommandId = Guid.NewGuid(), EntityId = session.HistoryId, ForecastMonth = new(2026, 12, 1),
                    Subject = new(ActorType.Command, CalculateEsDailyGuardCommand.Actor, CalculateEsDailyGuardCommand.Verb, session.HistoryId.Format()) },
                Activation = new() { SourceEpoch = Guid.NewGuid() }
            }
        };
    }
}
