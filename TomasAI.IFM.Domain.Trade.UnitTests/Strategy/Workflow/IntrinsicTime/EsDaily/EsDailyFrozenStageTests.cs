using NSubstitute;
using Microsoft.Extensions.Logging.Abstractions;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Domain.Trade.Shared;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.Commands;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.Configuration.RegimeDiscovery;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.RegimeDiscovery.Model;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Realtime.Actor;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.RegimeDiscovery.Realtime;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.RegimeDiscovery.Model;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.RegimeDiscovery.Command.Validation;
using TomasAI.IFM.Shared.Validation;

namespace TomasAI.IFM.Domain.Trade.UnitTests.Strategy.Workflow.IntrinsicTime.EsDaily;

public sealed class EsDailyFrozenStageTests
{
    static readonly DateTime At = new(2026, 11, 4, 15, 0, 0, DateTimeKind.Utc);
    static long Ns(DateTime value) => (value.Ticks - DateTime.UnixEpoch.Ticks) * 100;
    internal static EsDailyEntryEvidence Evidence(string policy, int direction) => new()
    {
        DecisionEventLogId = 81, DecisionStreamVersion = 2, DecisionSourceEventId = Guid.NewGuid(),
        Portfolio = new(Guid.NewGuid(), 1, "strategy-workflow.es-daily-portfolio", new('a', 64)),
        SessionId = new(Guid.NewGuid(), new(2026, 11, 4), "ES20261218", "RawWithInitialBarCalibration.v1"),
        Decision = new() { Id = Guid.NewGuid(), Policy = policy, Accepted = true, DcNs = Ns(At.AddMinutes(-2)),
            SignalNs = Ns(At.AddSeconds(-1)), Threshold = 15, DcIndicators = new()
            { EmaEventLogId = 79, BarEndNs = Ns(At.AddMinutes(-5)), PublishedNs = Ns(At.AddMinutes(-3)),
                Ema20 = 7400 + direction, Ema50 = 7400, Ema200 = 7400 - direction } }
    };

    [Theory]
    [InlineData(EsDailyPolicyIds.Morning, 1)]
    [InlineData(EsDailyPolicyIds.BullFade, 1)]
    [InlineData(EsDailyPolicyIds.BearExtension, -1)]
    public async Task Explicit_stage_initializes_and_calculates_without_any_legacy_cache_or_default_configuration(string policy, int direction)
    {
        var evidence = Evidence(policy, direction); var workflow = Guid.NewGuid();
        var context = Substitute.For<IIntrinsicTimeStrategyWorkflowRealtimeContext>();
        context.TimeProvider.Returns(new FixedClock()); context.Logger.Returns(NullLogger<IntrinsicTimeStrategyWorkflowRealtimeActor>.Instance);
        var runtime = Substitute.For<IParameterRuntimeSnapshot>(); runtime.Enabled.Returns(true); // legacy startup intentionally absent
        context.ParameterRuntime.Returns(runtime);
        context.PreparedConfiguration.Returns(new TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Runtime.WorkflowPreparedConfigurationCache());
        var command = new ExecuteRegimeDiscoveryPipelineCommand { CommandId = Guid.NewGuid(), TargetHorizon = TimeFrameType.Daily,
            RequestedAtUtc = At.AddSeconds(-1), ExpiresAtUtc = At.AddSeconds(10),
            WorkflowView = new() { DailyFuturesEntry = EsDailyWorkflowEntry.Create(evidence, workflow) } };
        var initialized = await command.StartPipelineAsync(context);
        Assert.True(initialized.Success, initialized.Error?.Message);
        var ready = initialized.Value!;
        Assert.Equal(EsDailyFrozenRegime.StagePolicy, ready.CalculationPolicy);
        Assert.Equal(0, ready.ParameterSet.SchemaVersion); Assert.Null(ready.ParameterSet.Trend); Assert.Null(ready.ParameterSet.Fusion);
        Assert.Equal(evidence.Portfolio.SetId, ready.ParameterSet.StrategyParameterSetId);
        Assert.True(EsDailyFrozenRegime.ConfigurationMatches(evidence, ready.ParameterSet, ready.ParameterPayloadSha256));
        Assert.Empty(new List<ValidationError>().ValidateRegimeDiscoveryExecutionParameters(ready));
        Assert.Empty(runtime.ReceivedCalls()); Assert.Empty(context.ConfigurationDb.ReceivedCalls());
        Assert.Empty(context.RegimeDiscoverySnapshotProvider.ReceivedCalls());
        var result = await new RegimeDiscoveryCalculationModel().CalculateAsync(new()
        { CalculationPolicy = ready.CalculationPolicy, ParameterSet = ready.ParameterSet, Snapshot = ready.Snapshot, ProducedAtUtc = At });
        Assert.True(EsDailyFrozenRegime.Matches(evidence, result));
        Assert.Equal(direction > 0 ? RegimeDirection.Up : RegimeDirection.Down, result.Decision.Direction);
        Assert.Equal(At.AddMinutes(-5), result.MarketDataAsOfUtc); // original DC evidence, never refreshed to entry time
        var forged = ready with { ParameterSet = ready.ParameterSet with { Version = 2 } };
        Assert.NotEmpty(new List<ValidationError>().ValidateRegimeDiscoveryExecutionParameters(forged));
        Assert.NotEmpty(new RegimeDiscoveryParameterSetValidationRules().Execute(ready.ParameterSet)); // internal envelope cannot masquerade as published legacy parameters
    }

    [Theory]
    [InlineData(EsDailyPolicyIds.Morning, "valid")]
    [InlineData(EsDailyPolicyIds.BullFade, "valid")]
    [InlineData(EsDailyPolicyIds.BearExtension, "valid")]
    [InlineData(EsDailyPolicyIds.Morning, "publication")]
    [InlineData(EsDailyPolicyIds.BullFade, "unknown-policy")]
    [InlineData(EsDailyPolicyIds.BearExtension, "snapshot")]
    [InlineData(EsDailyPolicyIds.Morning, "configuration")]
    public async Task Actual_function_source_guard_requires_original_serialized_decision_and_exact_frozen_stage(string policy, string change)
    {
        // Controlled serialized source fixture, never a historical trading proof.
        var evidence = Evidence(policy, policy == EsDailyPolicyIds.BearExtension ? -1 : 1);
        var activation = new EsDailySessionActivation { Portfolio = evidence.Portfolio, AssignmentId = Guid.NewGuid(),
            AssignmentRevision = 1, SourceEpoch = Guid.NewGuid(), CalendarVersion = "ControlledSourceFixture",
            RthOpenUtc = new(2026, 11, 4, 14, 30, 0, DateTimeKind.Utc), FlattenUtc = new(2026, 11, 4, 20, 55, 0, DateTimeKind.Utc) };
        evidence = evidence with { AssignmentId = activation.AssignmentId, AssignmentRevision = 1,
            SourceEpoch = activation.SourceEpoch, CalendarVersion = activation.CalendarVersion, FlattenAtUtc = activation.FlattenUtc,
            EntryWindowEndUtc = EsDailyDecisionSourceVerifier.EntryWindowEnd(activation, evidence.Decision)!.Value };
        var fact = new EsDailySessionStateSnapshottedEvent { Id = evidence.DecisionSourceEventId, EntityId = evidence.SessionId,
            CommandId = Guid.NewGuid(), Definition = new() { Id = evidence.SessionId, Revision = 1, Activation = activation,
                CapacityDecisionId = evidence.Decision.Id, Decisions = [evidence.Decision] }, NewDecisionIds = [evidence.Decision.Id] };
        var source = Substitute.For<TomasAI.IFM.Application.Storage.IEventSourceActorDbContext>();
        source.GetEventLogByEventIdAsync(evidence.DecisionEventLogId, Arg.Any<CancellationToken>()).Returns(
            new TomasAI.IFM.Shared.EventSourcing.ViewModels.EventLogReadModel(101, nameof(EsDailySessionStateSnapshottedEvent),
                typeof(EsDailySessionStateSnapshottedEvent).AssemblyQualifiedName!, evidence.DecisionEventLogId,
                TomasAI.IFM.Application.EventSourcing.EventLogMessagePackCodec.Shared.Serialize(fact), fact.CommandId, At.ToString("O"), evidence.DecisionStreamVersion));
        source.GetEventStreamIdFromDbAsync(evidence.SessionId.CommandStream).Returns(
            new TomasAI.IFM.Shared.EventSourcing.ViewModels.EventStreamIdReadModel(101, evidence.SessionId.CommandStream));
        var metadata = EsDailyFrozenRegime.Configuration(evidence);
        var command = new ExecuteRegimeDiscoveryPipelineCommand { CalculationPolicy = EsDailyFrozenRegime.StagePolicy,
            ParameterSet = metadata, ParameterPayloadSha256 = RegimeDiscoveryParameterPayload.ComputeSha256(metadata),
            Snapshot = EsDailyFrozenRegime.Snapshot(evidence, At), WorkflowView = new()
                { DailyFuturesEntry = EsDailyWorkflowEntry.Create(evidence, Guid.NewGuid()) } };
        command = change switch
        {
            "publication" => command with { WorkflowView = command.WorkflowView with { DailyFuturesEntry = command.WorkflowView.DailyFuturesEntry! with
                { EsDaily = evidence with { Portfolio = evidence.Portfolio with { PayloadSha256 = new('b', 64) } } } } },
            "unknown-policy" => command with { WorkflowView = command.WorkflowView with { DailyFuturesEntry = command.WorkflowView.DailyFuturesEntry! with
                { EsDaily = evidence with { Decision = evidence.Decision with { Policy = "UnknownPolicy" } } } } },
            "snapshot" => command with { Snapshot = command.Snapshot with { Observations = command.Snapshot.Observations.Select((o,i) => i == 0 ? o with { Value = o.Value + 1 } : o).ToArray() } },
            "configuration" => command with { ParameterSet = metadata with { Version = 2 } },
            _ => command
        };
        var context = Substitute.For<TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.RegimeDiscovery.Function.Actor.IRegimeDiscoveryFunctionContext>();
        var container = Substitute.For<TomasAI.IFM.Shared.EventModelActor.Contracts.IContainerInstance>();
        container.Resolve<EsDailyDecisionSourceVerifier>().Returns(new EsDailyDecisionSourceVerifier(source)); context.Container.Returns(container);
        var action = () => TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.RegimeDiscovery.Function.Actor.RegimeDiscoveryFunctionActor
            .VerifyFrozenCohortAsync(context, command, default).AsTask();
        if (change == "valid") await action();
        else await Assert.ThrowsAsync<InvalidOperationException>(action);
        await source.Received(1).GetEventLogByEventIdAsync(evidence.DecisionEventLogId, Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData("UnknownPolicy")]
    [InlineData("")]
    public void Unknown_policy_cannot_create_a_frozen_stage(string policy)
        => Assert.Throws<ArgumentException>(() => EsDailyFrozenRegime.Configuration(Evidence(policy, 1)));

    [Fact]
    public void Changed_published_reference_or_future_DC_evidence_cannot_match_the_original_stage()
    {
        var evidence = Evidence(EsDailyPolicyIds.Morning, 1); var config = EsDailyFrozenRegime.Configuration(evidence);
        var hash = RegimeDiscoveryParameterPayload.ComputeSha256(config);
        Assert.False(EsDailyFrozenRegime.ConfigurationMatches(evidence with { Portfolio = evidence.Portfolio with { Version = 2 } }, config, hash));
        Assert.Throws<ArgumentException>(() => EsDailyFrozenRegime.Configuration(evidence with { Portfolio = evidence.Portfolio with { PayloadSha256 = "" } }));
        Assert.Throws<ArgumentException>(() => EsDailyFrozenRegime.Snapshot(evidence with { Decision = evidence.Decision with
            { DcIndicators = evidence.Decision.DcIndicators with { PublishedNs = evidence.Decision.DcNs + 1_000_000_000 } } }, At));
    }
    sealed class FixedClock : TimeProvider { public override DateTimeOffset GetUtcNow() => new(At); }
}
