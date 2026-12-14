using TomasAI.IFM.Application.Storage.TradeDb;
using System.Reflection;
using System.Runtime.CompilerServices;
using FluentAssertions;
using MessagePack;
using NSubstitute;
using TomasAI.IFM.Domain.Trade.Shared;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Commands;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Events;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Model;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Queries;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.ViewModels;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Command;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Command.Actor;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Command.EventProjector;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Command.Model;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Projection;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Realtime.Actor;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Query.Actor;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Query.Model;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.RegimeDiscovery.ViewModels;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.MarketCondition.Model;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.MarketCondition.Assessment;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.Commands;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.Events;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.EventSourcing;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.TradeSelection;

namespace TomasAI.IFM.Domain.Trade.UnitTests.Strategy.Workflow.IntrinsicTime;

/// <summary>Qualifies ITSW-7 through ITSW-11 structural boundaries.</summary>
public sealed class IntrinsicTimeStrategyWorkflowGateQualificationTests
{
    [Fact]
    public async Task Current_workflow_observation_uses_latest_verified_projection()
    {
        var view = IntrinsicTimeStrategyWorkflowCommandStateTests.CreateStartedSnapshotForQualification().State;
        var entity = view.EntityId.Format();
        var store = Substitute.For<ITradeDbReadContext>();
        var history = new IntrinsicTimeStrategyWorkflowHistoryReadModel(
            entity, view.StartedAtUtc, view.WorkflowId, StrategyWorkflowStatus.Running, view.Outcome, view.CurrentStage,
            view.WorkflowRevision, null, view.StopReasonCode);
        var before = DateTime.SpecifyKind(DateTime.MaxValue, DateTimeKind.Utc);
        store.GetIntrinsicTimeStrategyWorkflowsByEntityAsync(entity, before, 1, CancellationToken.None)
            .Returns(Task.FromResult<ICollection<IntrinsicTimeStrategyWorkflowHistoryReadModel>>([history]));
        store.GetIntrinsicTimeStrategyWorkflowViewAsync(view.WorkflowId, CancellationToken.None).Returns(view);

        var loaded = await ProjectedWorkflowView.ReadCurrentAsync(store, entity, CancellationToken.None);

        loaded.Should().BeEquivalentTo(view);
        store.GetIntrinsicTimeStrategyWorkflowViewAsync(view.WorkflowId, CancellationToken.None)
            .Returns(view with { WorkflowRevision = view.WorkflowRevision - 1 });
        var inconsistent = async () => await ProjectedWorkflowView.ReadCurrentAsync(store, entity, CancellationToken.None);
        await inconsistent.Should().ThrowAsync<InvalidDataException>();
    }

    [Fact]
    public async Task Missing_trade_selection_activation_returns_typed_initialization_failure()
    {
        var view = IntrinsicTimeStrategyWorkflowCommandStateTests.CreateStartedSnapshotForQualification().State with
        {
            SelectionBinding = null,
            CurrentStage = StrategyWorkflowStage.TradeSelection
        };
        var context = Substitute.For<IIntrinsicTimeStrategyWorkflowRealtimeContext>();
        context.Options.Returns(new IntrinsicTimeStrategyWorkflowOptions { Activations = [] });

        var result = await StartTradeSelectionPipeline.StartPipelineAsync(view, context, Guid.NewGuid());

        result.Success.Should().BeFalse();
        result.Error!.ErrorCode.Should().Be("TS.INIT.ACTIVATION_MISSING");
        result.Error.ReasonCodes.Should().ContainSingle("TS.INIT.ACTIVATION_MISSING");
    }

    /// <summary>Confirms cache writes are monotonic by workflow revision.</summary>
    [Fact]
    public void Projection_cache_rejects_older_revision()
    {
        var cache = new IntrinsicTimeStrategyWorkflowProjectionCache();
        var newer = Active(4);
        cache.Set(newer);
        cache.Set(Active(3));

        cache.TryGet(newer.WorkflowEntityId, out var actual).Should().BeTrue();
        actual!.WorkflowRevision.Should().Be(4);
    }

    /// <summary>Confirms live automatic triggering defaults to disabled.</summary>
    [Fact]
    public void Live_workflow_feature_defaults_to_disabled()
        => new IntrinsicTimeStrategyWorkflowOptions().Enabled.Should().BeFalse();

    [Theory]
    [InlineData(TimeFrameType.Daily)]
    [InlineData(TimeFrameType.Weekly)]
    [InlineData(TimeFrameType.Monthly)]
    public void Live_workflow_admits_each_horizon_before_indicator_restoration(TimeFrameType horizon)
    {
        var context = new IntrinsicTimeStrategyWorkflowCommandContext(
            Substitute.For<IActorSupervisor>(), Substitute.For<TomasAI.IFM.Application.Storage.IDbContextFactory>(),
            new TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.RegimeDiscovery.Options.RegimeDiscoveryExecutionOptions(),
            new IntrinsicTimeStrategyWorkflowOptions { Enabled = true },
            Microsoft.Extensions.Logging.Abstractions.NullLogger<IntrinsicTimeStrategyWorkflowCommandActor>.Instance);
        var snapshot = IntrinsicTimeStrategyWorkflowCommandStateTests.CreateStartedSnapshotForQualification().State;
        var entity = snapshot.EntityId with { ItiSignalEntityId = snapshot.EntityId.ItiSignalEntityId with { TimePeriod = horizon } };
        var command = new ExecuteIntrinsicTimeStrategyWorkflowCommand
        {
            CommandId = Guid.NewGuid(),
            EntityId = entity,
            ProposedWorkflowId = snapshot.WorkflowId,
            TriggerEventId = snapshot.TriggerEventId,
            TriggerEvent = snapshot.TriggerEvent with { EntityId = entity.ItiSignalEntityId },
            WorkflowDefinitionVersion = snapshot.WorkflowDefinitionVersion,
        };
        var preparation = new WorkflowSnapshotPreparation(null);

        command.PrepareWorkflow(context, preparation).Success.Should().BeTrue();

        var started = preparation.Freeze().Should().ContainSingle().Which.WorkflowDefinition;
        started.EntityId.ItiSignalEntityId.TimePeriod.Should().Be(horizon);
        started.CurrentStage.Should().Be(StrategyWorkflowStage.RegimeDiscovery);
    }

    /// <summary>Confirms ITSW-9 introduces no durable workflow Event actor.</summary>
    [Fact]
    public void Workflow_assembly_contains_no_durable_event_actor()
    {
        var eventActors = typeof(IntrinsicTimeStrategyWorkflowRealtimeActor).Assembly.GetTypes()
            .Where(type => type.Namespace?.Contains("Strategy.Workflow.IntrinsicTime", StringComparison.Ordinal) == true)
            .Where(type => type.Name.EndsWith("EventActor", StringComparison.Ordinal))
            .ToArray();

        eventActors.Should().BeEmpty();
    }

    /// <summary>Confirms ITI workflow admission no longer depends on a realtime route.</summary>
    [Fact]
    public void Realtime_actor_declares_no_external_trigger_route()
    {
        typeof(IntrinsicTimeStrategyWorkflowRealtimeActor)
            .GetField("TriggerRoute", BindingFlags.NonPublic | BindingFlags.Static).Should().BeNull();
        typeof(IntrinsicTimeStrategyWorkflowRealtimeActor)
            .GetField("ExternalRoutes", BindingFlags.NonPublic | BindingFlags.Static).Should().BeNull();
    }

    /// <summary>Confirms the exact snapshot and committed ownership event contracts.</summary>
    [Fact]
    public void Workflow_projector_projects_state_snapshots_and_committed_ownership()
    {
        var projector = (IntrinsicTimeStrategyWorkflowEventProjector)RuntimeHelpers.GetUninitializedObject(
            typeof(IntrinsicTimeStrategyWorkflowEventProjector));

        projector.ProjectedEventTypes.Should().Equal(typeof(WorkflowStrategyStateUpdatedEvent),
            typeof(TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Execution.WorkflowSubscriptionOwnershipTransferredEvent));
    }

    /// <summary>Confirms workflow admission is an Execute command in every exact dispatch map.</summary>
    [Fact]
    public void Workflow_command_maps_use_execute_admission_contract()
    {
        ReadMap(typeof(IntrinsicTimeStrategyWorkflowCommandActor), "_parseMap")
            .Contains(ExecuteIntrinsicTimeStrategyWorkflowCommand.Verb).Should().BeTrue();
        ReadMap(typeof(IntrinsicTimeStrategyWorkflowCommandActor), "_validationMap")
            .Contains(typeof(ExecuteIntrinsicTimeStrategyWorkflowCommand)).Should().BeTrue();
        ReadMap(typeof(IntrinsicTimeStrategyWorkflowCommandActor), "_receiveMap")
            .Contains(typeof(ExecuteIntrinsicTimeStrategyWorkflowCommand)).Should().BeTrue();
    }

    /// <summary>Confirms every receive entry has one command-named extension-handler class.</summary>
    [Fact]
    public void Workflow_receive_map_is_implemented_by_typed_command_extensions()
    {
        var receiveTypes = ReadMap(typeof(IntrinsicTimeStrategyWorkflowCommandActor), "_receiveMap")
            .Keys.Cast<Type>();
        var handlers = typeof(ExecuteIntrinsicTimeStrategyWorkflow).Assembly.GetTypes()
            .Where(type => type.Namespace == typeof(ExecuteIntrinsicTimeStrategyWorkflow).Namespace)
            .SelectMany(type => type.GetMethods(BindingFlags.Public | BindingFlags.Static))
            .Where(method => method.Name is "Execute" or "ExecuteAsync" && method.IsDefined(typeof(ExtensionAttribute), false))
            .ToArray();

        handlers.Select(method => method.GetParameters()[0].ParameterType)
            .Should().BeEquivalentTo(receiveTypes);
        foreach (var commandType in receiveTypes)
        {
            var expectedHandlerName = commandType.Name[..^"Command".Length];
            handlers.Should().ContainSingle(method =>
                method.GetParameters()[0].ParameterType == commandType &&
                method.DeclaringType!.Name == expectedHandlerName);
        }
        typeof(IntrinsicTimeStrategyWorkflowCommandActor)
            .GetMethod("ProcessWorkflowCommand", BindingFlags.Instance | BindingFlags.NonPublic)
            .Should().BeNull();
        typeof(ExecuteIntrinsicTimeStrategyWorkflow).Assembly
            .GetType("TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Command.Extensions." +
                     "IntrinsicTimeStrategyWorkflowTransitions")
            .Should().BeNull();
    }

    /// <summary>Confirms every executable workflow stage has exactly one committed-state handler.</summary>
    [Fact]
    public void Workflow_pipeline_execution_map_covers_every_stage()
    {
        var map = ReadMap(typeof(IntrinsicTimeStrategyWorkflowRealtimeActor), "_pipelineExecutionMap");

        map.Keys.Cast<StrategyWorkflowStage>().Should().Equal(
            StrategyWorkflowStage.RegimeDiscovery,
            StrategyWorkflowStage.MarketCondition,
            StrategyWorkflowStage.TradeSelection,
            StrategyWorkflowStage.OrderComposition,
            StrategyWorkflowStage.RiskManagement);
    }

    /// <summary>Confirms only Started/Regime snapshots produce deterministic Regime execution commands.</summary>
    [Fact]
    public void Regime_execute_requires_committed_started_regime_snapshot_and_is_deterministic()
    {
        var started = IntrinsicTimeStrategyWorkflowCommandStateTests.CreateStartedSnapshotForQualification();

        var first = IntrinsicTimeStrategyWorkflowRealtimeActor.CreateRegimeExecute(started);
        var duplicate = IntrinsicTimeStrategyWorkflowRealtimeActor.CreateRegimeExecute(started);
        var terminal = IntrinsicTimeStrategyWorkflowRealtimeActor.CreateRegimeExecute(started with
        {
            State = started.State with { Status = WorkflowStrategyMachineStatus.Failed }
        });
        var laterStage = IntrinsicTimeStrategyWorkflowRealtimeActor.CreateRegimeExecute(started with
        {
            State = started.State with { CurrentStage = StrategyWorkflowStage.MarketCondition }
        });

        first.Should().NotBeNull();
        duplicate!.CommandId.Should().Be(first!.CommandId);
        duplicate.EntityId.Should().Be(first.EntityId);
        first.WorkflowView.Should().BeEquivalentTo(started.State);
        first.ExpiresAtUtc.Should().Be(started.State.ExpiresAtUtc);
        terminal.Should().BeNull();
        laterStage.Should().BeNull();
    }

    /// <summary>Confirms only committed Started/MarketCondition snapshots produce deterministic Function requests.</summary>
    [Fact]
    public void Market_condition_execute_requires_committed_stage_and_freezes_configuration()
    {
        var command = MarketCondition.AssessmentFixture.Command();
        var marketCondition = new WorkflowStrategyStateUpdatedEvent
        {
            Id = Guid.NewGuid(),
            EntityId = command.WorkflowEntityId,
            WorkflowId = command.WorkflowId,
            State = command.WorkflowView
        };

        var first = IntrinsicTimeStrategyWorkflowRealtimeActor.CreateAssessmentExecute(marketCondition);
        var duplicate = IntrinsicTimeStrategyWorkflowRealtimeActor.CreateAssessmentExecute(marketCondition);
        Action terminal = () => IntrinsicTimeStrategyWorkflowRealtimeActor.CreateAssessmentExecute(marketCondition with
        {
            State = marketCondition.State with { Status = WorkflowStrategyMachineStatus.Completed }
        });

        first.Should().NotBeNull();
        duplicate!.CommandId.Should().Be(first!.CommandId);
        first.EntityId.WorkflowEntityId.Should().Be(marketCondition.EntityId);
        first.EntityId.WorkflowId.Should().Be(marketCondition.WorkflowId);
        first.ParameterSet.Should().BeEquivalentTo(marketCondition.State.AssessmentBinding!.Parameters);
        first.ParameterPayloadSha256.Should().Be(marketCondition.State.AssessmentBinding!.PayloadSha256);
        (first.ExpiresAtUtc <= marketCondition.State.ExpiresAtUtc).Should().BeTrue();
        terminal.Should().Throw<ArgumentException>();
    }

    [Fact]
    public async Task Market_assessment_does_not_resolve_selection_configuration_before_requesting_the_market_snapshot()
    {
        var command = MarketCondition.AssessmentFixture.Command();
        var snapshot = new WorkflowStrategyStateUpdatedEvent { Id = Guid.NewGuid(), State = command.WorkflowView };
        var context = Substitute.For<IIntrinsicTimeStrategyWorkflowRealtimeContext>();
        context.TimeProvider.Returns(TimeProvider.System);
        context.Options.Returns(new IntrinsicTimeStrategyWorkflowOptions { Activations = [] });
        context.RequestFunctionAsync<ExecuteMarketConditionAssessmentCommand, MarketConditionAssessmentExecutionId,
                FunctionResult<MarketConditionAssessmentCompletedEvent, MarketConditionAssessmentFailedEvent>>(
                Arg.Any<ExecuteMarketConditionAssessmentCommand>(), Arg.Any<CancellationToken>())
            .Returns(new ServiceResult<FunctionResult<MarketConditionAssessmentCompletedEvent, MarketConditionAssessmentFailedEvent>>());
        context.ClearReceivedCalls();

        await IntrinsicTimeStrategyWorkflowRealtimeActor.ExecuteAssessmentAsync(context, snapshot);

        var calls = context.ReceivedCalls().Select(call => call.GetMethodInfo().Name).ToArray();
        calls.Should().Contain(nameof(context.RequestFunctionAsync));
        calls.Should().NotContain(["get_Options", "get_ConfigurationDb", "get_CatalogDeployments"]);
        await context.Received(1).RequestFunctionAsync<ExecuteMarketConditionAssessmentCommand, MarketConditionAssessmentExecutionId,
            FunctionResult<MarketConditionAssessmentCompletedEvent, MarketConditionAssessmentFailedEvent>>(
            Arg.Is<ExecuteMarketConditionAssessmentCommand>(request =>
                request.WorkflowId == snapshot.State.WorkflowId && request.InputWorkflowRevision == snapshot.State.WorkflowRevision &&
                request.WorkflowView.SelectionBinding == snapshot.State.SelectionBinding), Arg.Any<CancellationToken>());
    }

    /// <summary>Confirms the typed query contract survives the default MessagePack transport boundary.</summary>
    [Fact]
    public void Workflow_query_contract_round_trips_through_messagepack()
    {
        var expected = new GetActiveIntrinsicTimeStrategyWorkflowQuery
        {
            Subject = new ActorSubject(ActorType.Query, GetActiveIntrinsicTimeStrategyWorkflowQuery.Actor,
                GetActiveIntrinsicTimeStrategyWorkflowQuery.Verb, "IntrinsicTimeStrategy.ES.20260825.Daily"),
            EntityId = new ActorEntityId("IntrinsicTimeStrategy.ES.20260825.Daily"),
            WorkflowEntityId = "IntrinsicTimeStrategy.ES.20260825.Daily",
            MinimumWorkflowRevision = 7
        };

        var actual = MessagePackSerializer.Deserialize<GetActiveIntrinsicTimeStrategyWorkflowQuery>(
            MessagePackSerializer.Serialize(expected));

        actual.Subject.Should().Be(expected.Subject);
        actual.EntityId.Format().Should().Be(expected.EntityId.Format());
        actual.WorkflowEntityId.Should().Be(expected.WorkflowEntityId);
        actual.MinimumWorkflowRevision.Should().Be(7);
    }

    /// <summary>Confirms the operational query retains its stable workflow entity across transport.</summary>
    [Fact]
    public void Workflow_observation_query_round_trips_through_messagepack()
    {
        var entity = IntrinsicTimeStrategyWorkflowCommandStateTests
            .CreateStartedSnapshotForQualification().EntityId;
        var expected = new GetIntrinsicTimeStrategyWorkflowObservationQuery
        {
            Subject = new ActorSubject(ActorType.Query, GetIntrinsicTimeStrategyWorkflowObservationQuery.Actor,
                GetIntrinsicTimeStrategyWorkflowObservationQuery.Verb, entity.Format()),
            EntityId = new ActorEntityId(entity.Format()),
            WorkflowEntity = entity
        };

        var actual = MessagePackSerializer.Deserialize<GetIntrinsicTimeStrategyWorkflowObservationQuery>(
            MessagePackSerializer.Serialize(expected));

        actual.Subject.Should().Be(expected.Subject);
        actual.EntityId.Format().Should().Be(entity.Format());
        actual.WorkflowEntity.Should().Be(entity);
    }

    /// <summary>Confirms deadline observation is derived without changing authoritative state.</summary>
    [Fact]
    public void Operational_view_derives_running_and_expired_without_mutation()
    {
        var snapshot = IntrinsicTimeStrategyWorkflowCommandStateTests.CreateStartedSnapshotForQualification().State;
        var original = MessagePackSerializer.Serialize(snapshot);

        var running = IntrinsicTimeStrategyWorkflowQueryModel.CreateObservation(
            snapshot.EntityId.Format(), snapshot, null, snapshot.ExpiresAtUtc.AddTicks(-1));
        var expired = IntrinsicTimeStrategyWorkflowQueryModel.CreateObservation(
            snapshot.EntityId.Format(), snapshot, null, snapshot.ExpiresAtUtc);

        running.OperationalStatus.Should().Be(IntrinsicTimeStrategyWorkflowOperationalStatus.Running);
        expired.OperationalStatus.Should().Be(IntrinsicTimeStrategyWorkflowOperationalStatus.ExpiredNotClosed);
        expired.IsOperationalIssue.Should().BeTrue();
        MessagePackSerializer.Serialize(snapshot).Should().Equal(original);
    }

    /// <summary>Confirms all terminal operations states and migration blocking are distinguishable.</summary>
    [Theory]
    [InlineData(WorkflowStrategyMachineStatus.Failed, IntrinsicTimeStrategyWorkflowOperationalStatus.Failed)]
    [InlineData(WorkflowStrategyMachineStatus.TimedOut, IntrinsicTimeStrategyWorkflowOperationalStatus.TimedOut)]
    [InlineData(WorkflowStrategyMachineStatus.Completed, IntrinsicTimeStrategyWorkflowOperationalStatus.Completed)]
    public void Operational_view_distinguishes_terminal_states(
        WorkflowStrategyMachineStatus machine,
        IntrinsicTimeStrategyWorkflowOperationalStatus operational)
        => IntrinsicTimeStrategyWorkflowQueryModel.Classify(machine, expired: false).Should().Be(operational);

    /// <summary>Confirms Regime terminal notification acceptance is correlated by workflow, revision, and source.</summary>
    [Fact]
    public void Operational_view_correlates_regime_terminal_to_workflow_snapshot()
    {
        var snapshot = IntrinsicTimeStrategyWorkflowCommandStateTests.CreateStartedSnapshotForQualification().State;
        var source = Guid.NewGuid();
        snapshot = snapshot with
        {
            RegimeDiscovery = snapshot.RegimeDiscovery with { SourceEventId = source }
        };
        var regime = new RegimeDiscoveryReadModel
        {
            WorkflowId = snapshot.WorkflowId,
            WorkflowEntityId = snapshot.EntityId.Format(),
            InputWorkflowRevision = snapshot.RegimeDiscovery.InputWorkflowRevision,
            SourceEventId = source,
            Status = "Completed"
        };

        var accepted = IntrinsicTimeStrategyWorkflowQueryModel.CreateObservation(
            snapshot.EntityId.Format(), snapshot, regime, snapshot.StartedAtUtc);
        var lost = IntrinsicTimeStrategyWorkflowQueryModel.CreateObservation(
            snapshot.EntityId.Format(), snapshot,
            regime with { SourceEventId = Guid.NewGuid() }, snapshot.ExpiresAtUtc);

        accepted.WorkflowAcceptedRegimeTerminal.Should().BeTrue();
        lost.WorkflowAcceptedRegimeTerminal.Should().BeFalse();
        lost.NotificationLossSuspected.Should().BeTrue();
    }

    /// <summary>Confirms the observation contract exposes and correlates the complete Market Condition projection.</summary>
    [Fact]
    public void Operational_view_exposes_market_condition_terminal_and_detects_orphans()
    {
        var snapshot = IntrinsicTimeStrategyWorkflowCommandStateTests.CreateStartedSnapshotForQualification().State;
        var source = Guid.NewGuid();
        snapshot = snapshot with
        {
            MarketCondition = snapshot.MarketCondition with
            {
                InputWorkflowRevision = snapshot.WorkflowRevision,
                SourceEventId = source
            }
        };
        var marketCondition = new MarketConditionReadModel
        {
            WorkflowId = snapshot.WorkflowId,
            WorkflowEntityId = snapshot.EntityId.Format(),
            InputWorkflowRevision = snapshot.WorkflowRevision,
            SourceEventId = source,
            Tradeability = MarketTradeability.NotTradeable,
            ConditionType = MarketConditionType.NoOpportunity,
            Direction = MarketConditionDirection.Bullish,
            Phase = MarketConditionPhase.Confirmed,
            Strength = 54m,
            Confidence = 0.64m,
            PrimaryReasonCode = MarketConditionReasonCodes.Strength,
            SummaryText = "Daily ES condition is NotTradeable"
        };

        var accepted = IntrinsicTimeStrategyWorkflowQueryModel.CreateObservation(
            snapshot.EntityId.Format(), snapshot, null, snapshot.StartedAtUtc, marketCondition);
        var orphan = IntrinsicTimeStrategyWorkflowQueryModel.CreateObservation(
            snapshot.EntityId.Format(), snapshot, null, snapshot.ExpiresAtUtc,
            marketCondition with { SourceEventId = Guid.NewGuid() });

        accepted.MarketConditionTerminal.Should().BeEquivalentTo(marketCondition);
        accepted.WorkflowAcceptedMarketConditionTerminal.Should().BeTrue();
        orphan.WorkflowAcceptedMarketConditionTerminal.Should().BeFalse();
        orphan.MarketConditionNotificationLossSuspected.Should().BeTrue();
        orphan.Diagnostic.Should().Be("MarketConditionTerminalNotAccepted");
    }

    /// <summary>Confirms migration-blocked streams have a distinct operational issue status.</summary>
    [Fact]
    public void Operational_view_distinguishes_migration_blocked_stream()
    {
        var result = IntrinsicTimeStrategyWorkflowQueryModel.MigrationBlocked(
            "entity", DateTime.UnixEpoch, "legacy stream");

        result.OperationalStatus.Should().Be(IntrinsicTimeStrategyWorkflowOperationalStatus.MigrationBlocked);
        result.IsOperationalIssue.Should().BeTrue();
        result.Diagnostic.Should().Contain("legacy");
    }

    static ActiveIntrinsicTimeStrategyWorkflowReadModel Active(long revision)
        => new("IntrinsicTimeStrategy.ES.20260825.Daily", default, "ES", new DateOnly(2026, 8, 25),
            Domain.MarketData.Analytics.Shared.TimeFrameType.Daily,
            Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Model.StrategyWorkflowStage.RegimeDiscovery,
            revision, revision, 1, ReadOnlyMemory<byte>.Empty,
            new DateTime(2026, 8, 25, 18, 0, 0, DateTimeKind.Utc),
            new DateTime(2026, 8, 25, 18, 1, 0, DateTimeKind.Utc));

    static System.Collections.IDictionary ReadMap(Type owner, string field)
        => (System.Collections.IDictionary)owner
            .GetField(field, BindingFlags.NonPublic | BindingFlags.Static)!
            .GetValue(null)!;
}
