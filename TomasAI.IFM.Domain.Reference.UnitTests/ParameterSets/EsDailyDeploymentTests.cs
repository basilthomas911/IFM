using MessagePack;
using TomasAI.IFM.Domain.Reference.ParameterSets.EsDaily;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Shared.EventModelActor;

namespace TomasAI.IFM.Domain.Reference.UnitTests.ParameterSets;

public sealed class EsDailyDeploymentTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Saga_resumes_from_every_committed_checkpoint_without_reinterpreting_guard_or_history(bool four)
    {
        var state = new EsDailyDeploymentState(); var begin = Begin(four);
        Assert.True(begin.Execute(state).Success);
        var guard = new EsDailyGuardSnapshot { CalculationEventId = Guid.NewGuid(), CalculationEventLogId = 91,
            ForecastMonth = new(2026, 12, 1), HistoryFenceHash = new('a', 64) };
        var children = Enumerable.Range(0, begin.Request.Strategies.Length + 2).Select(_ => new ParameterVersionRef(Guid.NewGuid(), 1, "fixture", new('a', 64))).ToArray();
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

    [Theory]
    [InlineData(EsDailyDeploymentPhase.PortfolioPublished)]
    [InlineData(EsDailyDeploymentPhase.Activated)]
    public void Explicit_profile_repair_commits_intent_then_same_phase_proof_without_reinterpreting_history(EsDailyDeploymentPhase phase)
    {
        var begin = Begin(); var original = new EsDailyDeploymentState(); begin.Execute(original);
        var before = original.Definition! with { Receipt = new() { Phase = phase, Guard = new() { CalculationEventLogId = 91 },
            Children = Enumerable.Range(0, 5).Select(_ => new ParameterVersionRef(Guid.NewGuid(), 1, "fixture", new('a', 64))).ToArray(),
            Portfolio = new(begin.Request.Portfolio.ParameterSetId, 1, ParameterSchemaRegistry.EsDailyPortfolioComponent, new('b', 64)),
            AssignmentId = Guid.NewGuid(), AssignmentRevision = 4, SessionRevision = 7, Activation = begin.Request.Activation } };
        var state = new EsDailyDeploymentState();
        Assert.True(state.Update(new EsDailyDeploymentStateSnapshottedEvent { EntityId = before.Id, Definition = before }, begin));
        var resume = new ResumeEsDailyDeploymentCommand { EntityId = before.Id, ExpectedRevision = before.Revision,
            CommandId = Guid.NewGuid(), PrepareMarketPermissions = true,
            Subject = new(ActorType.Command, ResumeEsDailyDeploymentCommand.Actor, ResumeEsDailyDeploymentCommand.Verb, before.Id.Format()) };
        Assert.True(resume.Execute(state).Success);
        Assert.True(state.Definition!.Receipt.MarketPermissionPreparationRequested);
        Assert.Equal(0, state.Definition.Receipt.MarketPermissionVersion);
        var pending = state.Definition;
        Assert.True(resume.Execute(state).Success); Assert.Equal(pending.Revision, state.Definition.Revision);
        var proof = pending.Receipt with { MarketPermissionPreparationRequested = false, MarketPermissionVersion = 1 };
        Assert.Throws<ArgumentException>(() => Advance(state, proof with { AssignmentRevision = 99 }).Execute(state));
        Assert.Throws<ArgumentException>(() => Advance(state, proof with { SessionRevision = 99 }).Execute(state));
        Assert.Throws<ArgumentException>(() => Advance(state, proof with { Phase = EsDailyDeploymentPhase.Assigned }).Execute(state));
        var complete = Advance(state, proof); Assert.True(complete.Execute(state).Success);
        Assert.Equal(phase, state.Definition!.Receipt.Phase);
        Assert.Equal(MessagePackSerializer.Serialize(before.Receipt), MessagePackSerializer.Serialize(
            state.Definition.Receipt with { MarketPermissionVersion = 0 }));
        Assert.True(state.Events.OfType<EsDailyDeploymentStateSnapshottedEvent>().Last().MarketPermissionPreparationOnly);
        var count = state.Events.Count; Assert.True(complete.Execute(state).Success); Assert.Equal(count, state.Events.Count);
    }

    [Fact]
    public void Historical_eight_slot_receipts_and_resume_hashes_remain_compatible_and_do_not_request_effects()
    {
        var legacy = new EsDailyDeploymentCommands.LegacyReceipt(EsDailyDeploymentPhase.Activated, new(), [], null, Guid.NewGuid(), 1, 2, null);
        var bytes = MessagePackSerializer.Serialize(legacy);
        var current = MessagePackSerializer.Deserialize<EsDailyDeploymentReceipt>(bytes);
        Assert.False(current.MarketPermissionPreparationRequested); Assert.Equal(0, current.MarketPermissionVersion);
        Assert.Equal(EsDailyDeploymentCommands.Hash((5L, legacy)), EsDailyDeploymentCommands.AdvanceHash(5, current));
        var begin = Begin(); var state = new EsDailyDeploymentState(); begin.Execute(state);
        var resume = new ResumeEsDailyDeploymentCommand { EntityId = begin.EntityId, ExpectedRevision = 1, CommandId = Guid.NewGuid(),
            Subject = new(ActorType.Command, ResumeEsDailyDeploymentCommand.Actor, ResumeEsDailyDeploymentCommand.Verb, begin.EntityId.Format()) };
        var oldCommandBytes = MessagePackSerializer.Serialize(resume);
        Assert.Equal(0x98, oldCommandBytes[0]); Assert.Equal(0xc2, oldCommandBytes[^1]);
        oldCommandBytes[0] = 0x97;
        var oldCommand = MessagePackSerializer.Deserialize<ResumeEsDailyDeploymentCommand>(oldCommandBytes[..^1]);
        Assert.False(oldCommand.PrepareMarketPermissions);
        Assert.True(oldCommand.Execute(state).Success);
        Assert.Equal(EsDailyDeploymentCommands.Hash(("resume", begin.EntityId, 1L)), state.Definition!.Operations[^1].Hash);
        Assert.False(state.Definition.Receipt.MarketPermissionPreparationRequested);
        Assert.Throws<InvalidOperationException>(() => (resume with { PrepareMarketPermissions = true }).Execute(state));
    }

    [Fact]
    public void Profile_preparation_requires_committed_root_and_cannot_be_forged_by_phase_advance()
    {
        var begin = Begin(); var state = new EsDailyDeploymentState(); begin.Execute(state);
        var resume = new ResumeEsDailyDeploymentCommand { EntityId = begin.EntityId, ExpectedRevision = 1, CommandId = Guid.NewGuid(), PrepareMarketPermissions = true,
            Subject = new(ActorType.Command, ResumeEsDailyDeploymentCommand.Actor, ResumeEsDailyDeploymentCommand.Verb, begin.EntityId.Format()) };
        Assert.Throws<InvalidOperationException>(() => resume.Execute(state));
        Assert.Throws<ArgumentException>(() => Advance(state, new() { Phase = EsDailyDeploymentPhase.GuardCalculated,
            Guard = new(), MarketPermissionPreparationRequested = true }).Execute(state));
    }

    [Fact]
    public void Prepared_configuration_commits_no_guard_calculation_or_activation_and_preserves_provenance()
    {
        var b=PreparedBegin();var state=new EsDailyDeploymentState();Assert.True(b.Execute(state).Success);
        Assert.Equal(EsDailyDeploymentPhase.Requested,state.Definition!.Receipt.Phase);
        var children=Enumerable.Range(0,b.Request.Strategies.Length+2).Select(_=>new ParameterVersionRef(Guid.NewGuid(),1,"controlled",new('a',64))).ToArray();
        var receipt=new EsDailyDeploymentReceipt{Phase=EsDailyDeploymentPhase.ChildrenPublished,Children=children};
        Assert.True(Advance(state,receipt).Execute(state).Success);
        receipt=receipt with{Phase=EsDailyDeploymentPhase.PortfolioPublished,Portfolio=new(b.Request.Portfolio.ParameterSetId,1,ParameterSchemaRegistry.EsDailyPortfolioComponent,new('b',64))};
        Assert.True(Advance(state,receipt).Execute(state).Success);
        receipt=receipt with{Phase=EsDailyDeploymentPhase.Assigned,AssignmentId=Guid.NewGuid(),AssignmentRevision=1};
        Assert.True(Advance(state,receipt).Execute(state).Success);
        Assert.Null(state.Definition!.Receipt.Guard);Assert.Null(state.Definition.Receipt.Activation);
        Assert.Equal(b.Request.PreparedConfiguration,state.Definition.Request.PreparedConfiguration);
        Assert.Throws<ArgumentException>(()=>Advance(state,receipt with{Phase=EsDailyDeploymentPhase.Activated,SessionRevision=1}).Execute(state));
    }
    [Fact]
    public void Prepared_wrong_owned_scope_and_fabricated_guard_checkpoint_are_rejected()
    {
        var b=PreparedBegin();Assert.Throws<ArgumentException>(()=>(b with{Request=b.Request with{PreparedConfiguration=b.Request.PreparedConfiguration! with{RunId=Guid.NewGuid()}}}).Execute(new()));
        var state=new EsDailyDeploymentState();b.Execute(state);
        Assert.Throws<InvalidOperationException>(()=>(b with{Request=b.Request with{PreparedConfiguration=b.Request.PreparedConfiguration! with{PreparedDataSha256=new('d',64)}}}).Execute(state));
        Assert.Throws<ArgumentException>(()=>Advance(state,new(){Phase=EsDailyDeploymentPhase.GuardCalculated,Guard=new()}).Execute(state));
    }
    [Fact]
    public void Legacy_begin_hash_retains_original_ten_slot_encoding()
    {
        var r=Begin().Request;var old=new EsDailyDeploymentCommands.LegacyRequest(r.SessionId,r.Portfolio,r.Strategies,r.Filter,r.GuardSetId,r.GuardVersion,r.GuardCalculation,r.Activation,r.ExpectedAssignmentRevision,r.PublishExecutionCatalog);
        Assert.Equal(EsDailyDeploymentCommands.Hash(old),EsDailyDeploymentCommands.RequestHash(r));
        var decoded=MessagePackSerializer.Deserialize<EsDailyDeploymentRequest>(MessagePackSerializer.Serialize(old));
        Assert.Null(decoded.PreparedConfiguration);
        Assert.Equal(EsDailyDeploymentCommands.Hash(old),EsDailyDeploymentCommands.RequestHash(decoded));
    }
    static BeginEsDailyDeploymentCommand PreparedBegin()
    {
        var b=Begin(true);var r=b.Request;
        return b with{Request=r with{GuardCalculation=null!,Activation=r.Activation with{CaptureOnly=true},PreparedConfiguration=new(r.SessionId.ScopeId,1,Guid.NewGuid(),new('a',64),new('b',64),new('c',64),new(){ParameterSetId=r.GuardSetId,Version=r.GuardVersion,ForecastMonth=new(r.SessionId.Date.Year,r.SessionId.Date.Month,1)})}};
    }

    static AdvanceEsDailyDeploymentCommand Advance(EsDailyDeploymentState state, EsDailyDeploymentReceipt receipt) => new()
    {
        CommandId = Guid.NewGuid(), EntityId = state.Definition!.Id, ExpectedRevision = state.Definition.Revision, Receipt = receipt,
        Subject = new(ActorType.Command, AdvanceEsDailyDeploymentCommand.Actor, AdvanceEsDailyDeploymentCommand.Verb, state.Definition.Id.Format())
    };
    static BeginEsDailyDeploymentCommand Begin(bool four = false)
    {
        var id = new EsDailyDeploymentId(Guid.NewGuid()); var scope = Guid.NewGuid();
        var session = new EsDailySessionEntityId(scope, new(2026, 12, 4), "ES20261218", "RawWithInitialBarCalibration.v1");
        return new()
        {
            CommandId = Guid.NewGuid(), EntityId = id, Subject = new(ActorType.Command, BeginEsDailyDeploymentCommand.Actor, BeginEsDailyDeploymentCommand.Verb, id.Format()),
            Request = new()
            {
                SessionId = session, Portfolio = new() { ParameterSetId = scope, Version = 1, Enabled = true, PortfolioId = 7, FundId = 101, AccountAlias = "Isolated-ES" },
                Strategies = (four ? Enum.GetValues<EsDailyStrategyKind>() : EsDailyPolicyIds.LegacyKinds).Select(kind => EsDailyStrategyParameterSet.Create(kind) with
                { Kind = kind, ParameterSetId = Guid.NewGuid(), Version = 1, Workflow = new(Guid.NewGuid(), 1, new('a', 64), default) }).ToArray(),
                Filter = new() { ParameterSetId = Guid.NewGuid(), Version = 1 }, GuardSetId = Guid.NewGuid(), GuardVersion = 1,
                GuardCalculation = new() { CommandId = Guid.NewGuid(), EntityId = session.HistoryId, ForecastMonth = new(2026, 12, 1),
                    Subject = new(ActorType.Command, CalculateEsDailyGuardCommand.Actor, CalculateEsDailyGuardCommand.Verb, session.HistoryId.Format()) },
                Activation = new() { SourceEpoch = Guid.NewGuid() }
            }
        };
    }
}
