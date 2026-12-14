using NSubstitute;
using Microsoft.Extensions.Logging.Abstractions;
using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.Storage.ConfigurationDb;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Domain.Strategy.Contracts.Shared.Configuration;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.MarketCondition.Assessment;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily;
using MessagePack;
using TomasAI.IFM.Domain.Trade.Shared;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Commands;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Events;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Model;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Command;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Command.Actor;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Command.State;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Realtime.Actor;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Runtime;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.RegimeDiscovery.Options;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Events;
using TomasAI.IFM.Shared.EventModelActor;

namespace TomasAI.IFM.Domain.Application.UnitTests;

public sealed class EsDailyMarketPermissionTests
{
    static readonly EsDailyParameterReference Portfolio = new(Guid.Parse("86632904-85a9-45eb-9d3f-a3d025219643"),
        1, "strategy-workflow.es-daily-portfolio", new string('a', 64));
    static readonly DateTime At = new(2026, 11, 4, 14, 35, 0, DateTimeKind.Utc);

    [Theory]
    [InlineData(EsDailyPolicyIds.Morning)]
    [InlineData(EsDailyPolicyIds.BullFade)]
    [InlineData(EsDailyPolicyIds.BearExtension)]
    public async Task Frozen_published_permission_survives_command_admission_lifecycle_recovery_and_RD_handoff(string policy)
    {
        var parameters = EsDailyMarketPermission.Create(Portfolio, policy);
        var binding = new MarketConditionAssessmentBinding
        { Parameters = parameters, PayloadSha256 = MarketConditionAssessmentHash.Parameters(parameters) };
        binding.Validate();
        var signal = new FuturesItiSignalEntityId("ES20261218", new(2026, 11, 4), TimeFrameType.Daily);
        var entity = IntrinsicTimeStrategyWorkflowEntityId.Create(signal);
        var trigger = Guid.NewGuid();
        var command = new ExecuteIntrinsicTimeStrategyWorkflowCommand
        {
            CommandId = Guid.NewGuid(), EntityId = entity,
            Subject = new(ActorType.Command, ExecuteIntrinsicTimeStrategyWorkflowCommand.Actor, ExecuteIntrinsicTimeStrategyWorkflowCommand.Verb, entity.Format()),
            ProposedWorkflowId = new(Guid.NewGuid()), TriggerEventId = trigger,
            TriggerEvent = new FuturesItiSignalGeneratedEvent { Id = trigger, EntityId = signal },
            RequestedAtUtc = At, WorkflowDefinitionVersion = 1, AssessmentBinding = binding
        };
        command = MessagePackSerializer.Deserialize<ExecuteIntrinsicTimeStrategyWorkflowCommand>(MessagePackSerializer.Serialize(command));
        var context = Substitute.For<IIntrinsicTimeStrategyWorkflowCommandContext>();
        context.TimeProvider.Returns(new PermissionClock());
        context.ExecutionOptions.Returns(new RegimeDiscoveryExecutionOptions { MaximumExecutionDuration = TimeSpan.FromMinutes(2) });
        context.Logger.Returns(NullLogger<IntrinsicTimeStrategyWorkflowCommandActor>.Instance);
        var state = new IntrinsicTimeStrategyWorkflowCommandState();
        Assert.True(command.Execute(context, state).Success);
        var started = Assert.Single(state.Events.OfType<WorkflowStrategyStateUpdatedEvent>());
        Assert.NotNull(started.State.AssessmentBinding);
        var restored = MessagePackSerializer.Deserialize<WorkflowStrategyStateUpdatedEvent>(MessagePackSerializer.Serialize(started));
        var recovered = new IntrinsicTimeStrategyWorkflowCommandState();
        Assert.True(recovered.Apply(restored, addEvent: false));
        var complete = new CompleteRegimeDiscoveryCommand
        {
            CommandId = Guid.NewGuid(), EntityId = entity,
            Subject = new(ActorType.Command, CompleteRegimeDiscoveryCommand.Actor, CompleteRegimeDiscoveryCommand.Verb, entity.Format()),
            WorkflowId = command.ProposedWorkflowId, InputWorkflowRevision = restored.State.WorkflowRevision,
            SourceEventId = Guid.NewGuid(), Result = new(), CompletedAtUtc = At
        };
        Assert.True(complete.Execute(context, recovered).Success);
        var market = Assert.Single(recovered.Events.OfType<WorkflowStrategyStateUpdatedEvent>());
        Assert.Equal(StrategyWorkflowStage.MarketCondition, market.State.CurrentStage);
        market = MessagePackSerializer.Deserialize<WorkflowStrategyStateUpdatedEvent>(MessagePackSerializer.Serialize(market));
        Assert.Equal(parameters.ParameterSetId, market.State.MarketCondition.ParameterSetId);
        Assert.Equal(parameters.Version, market.State.MarketCondition.ParameterSetVersion);
        Assert.Equal(binding.PayloadSha256, market.State.MarketCondition.ParameterPayloadSha256);
        var realtime = Substitute.For<IIntrinsicTimeStrategyWorkflowRealtimeContext>();
        realtime.PreparedConfiguration.Returns(new WorkflowPreparedConfigurationCache());
        realtime.TimeProvider.Returns(new PermissionClock());
        var start = await global::TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.MarketCondition.Realtime.StartMarketConditionPipeline.StartPipelineAsync(market, realtime);
        Assert.True(start.Success);
        Assert.Equal(binding.PayloadSha256, start.Value!.State.AssessmentBinding!.PayloadSha256);
        Assert.Equal(parameters.ParameterSetId, start.Value.State.AssessmentBinding.Parameters.ParameterSetId);
        Assert.DoesNotContain(realtime.ReceivedCalls(), call => call.GetMethodInfo().Name == "get_ConfigurationDb");
    }

    sealed class PermissionClock : TimeProvider
    { public override DateTimeOffset GetUtcNow() => new(At); }

    [Theory]
    [InlineData(EsDailyPolicyIds.Morning)]
    [InlineData(EsDailyPolicyIds.BullFade)]
    [InlineData(EsDailyPolicyIds.BearExtension)]
    public async Task Each_policy_binds_actual_published_permission_to_its_frozen_DC_stage_without_legacy_cache(string policy)
    {
        var expected = EsDailyMarketPermission.Create(Portfolio, policy);
        var stage = EsDailyFrozenRegime.Configuration(Portfolio, policy);
        var normal = MarketConditionAssessmentParameterSet.CreateDefault(expected.MarketProfileId,
            TimeFrameType.Daily, expected.ParameterSetId, stage.ParameterSetId, stage.Version);
        Assert.Equal(MarketConditionAssessmentHash.Parameters(normal), MarketConditionAssessmentHash.Parameters(expected));
        var database = Substitute.For<IConfigurationDbReadContext>();
        database.GetEffectiveMarketConditionAssessmentAsync(At, expected.MarketProfileId, "ES", TimeFrameType.Daily, default)
            .Returns(new ResolvedMarketConditionAssessmentParameterSet(expected, MarketConditionAssessmentHash.Parameters(expected),
                At.AddDays(-1), ConfigurationParameterSetStatus.Published));
        var binding = await EsDailyMarketPermission.ResolveAsync(database, Portfolio, policy, At, default);
        binding.Validate();
        Assert.Equal(stage.ParameterSetId, binding.Parameters.HorizonProfile.RegimeProfileId);
        Assert.Equal(stage.Version, binding.Parameters.HorizonProfile.RegimeProfileVersion);
        Assert.Single(database.ReceivedCalls());
    }

    [Theory]
    [InlineData("missing")]
    [InlineData("draft")]
    [InlineData("retired")]
    [InlineData("future")]
    [InlineData("wrong-hash")]
    [InlineData("changed-quote-age")]
    [InlineData("other-portfolio")]
    [InlineData("other-policy")]
    public async Task Missing_or_changed_published_authority_fails_closed(string failure)
    {
        var expected = EsDailyMarketPermission.Create(Portfolio, EsDailyPolicyIds.Morning);
        var actual = failure switch
        {
            "changed-quote-age" => expected with { Sources = expected.Sources.Select(source =>
                source.SourceId == "ReferenceQuote" ? source with { MaximumAgeSeconds = 999 } : source).ToArray() },
            "other-portfolio" => EsDailyMarketPermission.Create(Portfolio with { PayloadSha256 = new string('b', 64) }, EsDailyPolicyIds.Morning),
            "other-policy" => EsDailyMarketPermission.Create(Portfolio, EsDailyPolicyIds.BullFade),
            _ => expected
        };
        var database = Substitute.For<IConfigurationDbReadContext>();
        database.GetEffectiveMarketConditionAssessmentAsync(At, expected.MarketProfileId, "ES", TimeFrameType.Daily, default)
            .Returns(failure == "missing" ? null : new ResolvedMarketConditionAssessmentParameterSet(actual,
                failure == "wrong-hash" ? new string('0', 64) : MarketConditionAssessmentHash.Parameters(actual),
                failure == "future" ? At.AddSeconds(1) : At.AddDays(-1),
                failure == "draft" ? ConfigurationParameterSetStatus.Draft
                    : failure == "retired" ? ConfigurationParameterSetStatus.Retired : ConfigurationParameterSetStatus.Published));
        await Assert.ThrowsAsync<InvalidOperationException>(() => EsDailyMarketPermission.ResolveAsync(database,
            Portfolio, EsDailyPolicyIds.Morning, At, default));
        Assert.Single(database.ReceivedCalls());
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public async Task Resume_verifies_every_selected_policy_and_does_not_republish_missing_configuration(int missingIndex)
    {
        var database = Substitute.For<IConfigurationDbContext>();
        var databases = Substitute.For<IDbContextFactory>();
        databases.ConfigurationDb.Returns(database);
        var kinds = Enum.GetValues<EsDailyStrategyKind>();
        for (var index = 0; index < kinds.Length; index++)
        {
            var expected = EsDailyMarketPermission.Create(Portfolio, EsDailyPolicyIds.For(kinds[index]));
            database.GetEffectiveMarketConditionAssessmentAsync(At, expected.MarketProfileId, "ES", TimeFrameType.Daily, default)
                .Returns(index == missingIndex ? null : new ResolvedMarketConditionAssessmentParameterSet(expected,
                    MarketConditionAssessmentHash.Parameters(expected), At.AddDays(-1), ConfigurationParameterSetStatus.Published));
        }
        var publisher = new EsDailyExecutionCatalogPublisher(databases,
            Substitute.For<TomasAI.IFM.Domain.Reference.Shared.ServiceApi.IReferenceCommandApi>(),
            Substitute.For<TomasAI.IFM.Application.MarketData.Contracts.IInstrumentDefinitionStore>(),
            NullLogger<EsDailyExecutionCatalogPublisher>.Instance);
        var deployment = new EsDailyDeploymentDefinition(new(Guid.NewGuid()), 1, new()
        {
            Strategies = kinds.Select(kind => new EsDailyStrategyParameterSet { Kind = kind }).ToArray(),
            Activation = new() { RthOpenUtc = At }
        }, new() { Phase = EsDailyDeploymentPhase.PortfolioPublished }, []);
        var valid = await publisher.VerifyMarketPermissionsAsync(deployment,
            new(Portfolio.SetId, Portfolio.Version, Portfolio.ComponentCode, Portfolio.PayloadSha256), default);
        Assert.Equal(missingIndex < 0, valid);
        Assert.All(database.ReceivedCalls(), call => Assert.Equal(nameof(IConfigurationDbReadContext.GetEffectiveMarketConditionAssessmentAsync), call.GetMethodInfo().Name));
        if (missingIndex < 0) Assert.Equal(kinds.Length, database.ReceivedCalls().Count());
    }
}
