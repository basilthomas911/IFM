using TomasAI.IFM.Domain.Reference.Configuration;
using TomasAI.IFM.Domain.Portfolio.Shared.Common;
using TomasAI.IFM.Domain.Trade.Shared;
using NSubstitute;
using TomasAI.IFM.Application.Api.Nats.Client;
using TomasAI.IFM.Domain.Portfolio.Shared.ServiceApi;
using TomasAI.IFM.Domain.Portfolio.Shared.Commands;
using TomasAI.IFM.Domain.Portfolio.Shared.ViewModels;
using FluentAssertions;
using MessagePack;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using TomasAI.IFM.Application.Actor.IntegrationTests;
using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Application.Storage.TradeDb.Schema;
using TomasAI.IFM.Application.Storage.ConfigurationDb;
using TomasAI.IFM.Domain.Strategy.Contracts.Shared.Configuration;
using TomasAI.IFM.Application.Storage.ConfigurationDb.Schema;
using TomasAI.IFM.Application.Strategy.StrategyCatalog;
using TomasAI.IFM.Domain.Reference.Shared.StrategyCatalog;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Identity;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.Commands;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.Events;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.TradeSelection;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.Configuration.TradeSelection;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.TradeSelection;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.TradeSelection.Function.State;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Realtime.Actor;
using TomasAI.IFM.Domain.Trade.UnitTests.Strategy.Workflow.IntrinsicTime.TradeSelection;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.EventSourcing;
using TomasAI.IFM.Framework.Messaging.NatsJetStream;
using TomasAI.IFM.Framework.Messaging.NatsJetStream.Contracts;
namespace TomasAI.IFM.Domain.Trade.IntegratedTests.Strategy.Workflow.IntrinsicTime;

[Collection(IntrinsicTimeStrategyWorkflowRuntimeCollection.Name)]
[Trait("Category", "Integration")]
public sealed partial class TradeSelectionRuntimeTests(TomasAI.IFM.IntegrationTesting.KestrelWebApplicationFactory<TomasAI.IFM.Application.Api.Server.ApiServerEntryPoint> sourceFactory, TradeDatabaseFixture database, Xunit.Abstractions.ITestOutputHelper output) : IClassFixture<TomasAI.IFM.IntegrationTesting.KestrelWebApplicationFactory<TomasAI.IFM.Application.Api.Server.ApiServerEntryPoint>>, IClassFixture<TradeDatabaseFixture>
{
    [Theory]
    [InlineData(TomasAI.IFM.Domain.MarketData.Analytics.Shared.TimeFrameType.Daily)]
    [InlineData(TomasAI.IFM.Domain.MarketData.Analytics.Shared.TimeFrameType.Weekly)]
    [InlineData(TomasAI.IFM.Domain.MarketData.Analytics.Shared.TimeFrameType.Monthly)]
    public async Task Expired_market_permission_does_not_lose_a_durable_NoTrade_result(TomasAI.IFM.Domain.MarketData.Analytics.Shared.TimeFrameType horizon)
    {
        await using var isolated = new TomasAI.IFM.IntegrationTesting.IsolatedIntegrationInfrastructure("selectiondeadline", includeCql: false);
        await isolated.StartBrokerOnlyAsync();
        await using var factory = Host(brokerUrl: isolated.NatsUrl); _ = factory.CreateClient();
        await IsolatedApplicationStartup.StartAsync(factory.Services);
        var producer = factory.Services.GetRequiredService<IActorProducer>();
        await producer.StartAsync(new(ActorType.Realtime, "SelectionDeadlineVerification"));
        try
        {
            await factory.Services.GetRequiredService<TradeSchemaDb>().CreateAllAsync();
            var command = await TradeSelectionFixture.Command(horizon: horizon, atUtc: DateTime.UtcNow);
            command = TradeSelectionTestInputs.Authority(command, command.SelectionBinding.PortfolioSnapshot with
            { Fund = command.SelectionBinding.PortfolioSnapshot.Fund with { PermittedTradeStrategyFamilies = [] } });
            var expiry = command.EvaluatedAtUtc.AddMilliseconds(100);
            command = TradeSelectionTestInputs.Evidence(command, assessmentChange: assessment => TradeSelectionTestInputs.Set(assessment, "ValidUntilUtc", expiry));
            command = TradeSelectionDispatch.Create(command.WorkflowView, Guid.NewGuid());
            await Task.Delay(TimeSpan.FromMilliseconds(Math.Max(0, (expiry - DateTime.UtcNow).TotalMilliseconds) + 20));
            var reply = await producer.RequestFunctionAsync<ExecuteTradeSelectionPipelineCommand, TradeSelectionExecutionId,
                FunctionResult<TradeSelectionFunctionCompletedEvent, TradeSelectionFunctionFailedEvent>>(command.Subject, command, command.EntityId);
            reply.Value!.IsCompleted.Should().BeTrue(reply.Value.Failed?.ErrorMessage ?? reply.ErrorMessage);
            var result = TradeSelectionContracts.ReadResult(reply.Value.Completed!.Result);
            result.Outcome.Should().Be(SelectionOutcome.NoTrade);
            result.PrimaryReasonCode.Should().Be("TS.NO_AUTHORIZED_CANDIDATE");
            result.ValidUntilUtc.Should().Be(expiry);
            var projection = await database.TradeDb.GetTradeSelectionInvocationAsync(command.WorkflowId, command.CommandId);
            projection!.Result.PayloadSha256.Should().Be(reply.Value.Completed.Result.PayloadSha256);
            var repository = factory.Services.GetRequiredService<SimpleInjector.Container>()
                .GetInstance<IEventSourceFunctionStateRepository<TradeSelectionFunctionState, ExecuteTradeSelectionPipelineCommand>>();
            var restored = await repository.LoadStateAsync(command);
            restored.IsCompleted.Should().BeTrue();
            restored.Matches(command).Should().BeTrue();
        }
        finally { await global::SupervisorTestLifecycle.ShutdownAsync(factory.Services); await producer.StopAsync(); }
    }

    [Fact, Trait("Gate", "TS-05"), Trait("Gate", "TS-07")]
    public async Task Production_Function_over_NATS_projects_and_appends_Postgres_with_idempotent_replay()
    {
        await using var broker = new TomasAI.IFM.IntegrationTesting.IsolatedIntegrationInfrastructure("esdailytransport", includeCql: false);
        await broker.StartBrokerOnlyAsync();
        await using var factory = Host(brokerUrl: broker.NatsUrl); _ = factory.CreateClient();
        await IsolatedApplicationStartup.StartAsync(factory.Services);
        var supervisor = factory.Services.GetRequiredService<IActorSupervisor>();
        var bootstrap = ActorSystemBootstrap.For(supervisor);
        output.WriteLine($"Full-host Function preflight: actor bootstrap complete={bootstrap.IsComplete}; business active={bootstrap.BusinessIsActive}; supervisor ready={supervisor.IsReady}.");
        var producer = factory.Services.GetRequiredService<IActorProducer>(); await producer.StartAsync(new(ActorType.Realtime, "TradeSelectionVerification"));
        try
        {
            await factory.Services.GetRequiredService<TradeSchemaDb>().CreateAllAsync();
            var c = await TradeSelectionFixture.Command("LongBalancedIronCondor", atUtc: DateTime.UtcNow);
            var first = await producer.RequestFunctionAsync<ExecuteTradeSelectionPipelineCommand, TradeSelectionExecutionId, FunctionResult<TradeSelectionFunctionCompletedEvent, TradeSelectionFunctionFailedEvent>>(c.Subject, c, c.EntityId);
            first.Success.Should().BeTrue(first.ErrorMessage); first.Value!.IsCompleted.Should().BeTrue(first.Value.Failed?.ErrorMessage);
            var completed = first.Value.Completed!;
            completed.Result.Payload.IsEmpty.Should().BeTrue();
            completed.Result.SelectionResult.Should().NotBeNull();
            var projection = await database.TradeDb.GetTradeSelectionInvocationAsync(c.WorkflowId, c.CommandId);
            projection.Should().NotBeNull(); projection!.Result.PayloadSha256.Should().Be(completed.Result.PayloadSha256);
            projection.Result.SelectionResult.Should().NotBeNull();
            await database.TradeDb.UpsertTradeSelectionAsync(projection with { EventId = 123 });
            var container = factory.Services.GetRequiredService<SimpleInjector.Container>();
            var state = await container.GetInstance<IEventSourceFunctionStateRepository<TradeSelectionFunctionState, ExecuteTradeSelectionPipelineCommand>>().LoadStateAsync(c);
            state.IsCompleted.Should().BeTrue(); state.Matches(c).Should().BeTrue();
            Func<Task> staleAppend = () => factory.Services.GetRequiredService<IEventSourceActorDbContext>()
                .SaveEventsAsync(c.StreamId, Guid.NewGuid(), new DomainEventCollection([completed with { Id = Guid.NewGuid() }]), 0, CancellationToken.None);
            await staleAppend.Should().ThrowAsync<TomasAI.IFM.Shared.Exceptions.ConcurrencyException>();
            var replay = await producer.RequestFunctionAsync<ExecuteTradeSelectionPipelineCommand, TradeSelectionExecutionId, FunctionResult<TradeSelectionFunctionCompletedEvent, TradeSelectionFunctionFailedEvent>>(c.Subject, c, c.EntityId);
            replay.Value!.Completed!.Result.PayloadSha256.Should().Be(completed.Result.PayloadSha256);
            var history = await database.TradeDb.GetTradeSelectionHistoryAsync(1, 1, DateOnly.FromDateTime(c.EvaluatedAtUtc), 200);
            history.Items.Count(x => x.InvocationId == c.CommandId).Should().Be(1);
            var api = new TradeSelectionQueryApi(producer);
            var queried = await api.GetInvocationAsync(c.WorkflowId, c.CommandId);
            queried.Success.Should().BeTrue(queried.ErrorMessage); queried.Value!.AcceptanceUnknown.Should().BeTrue(); queried.Value.WorkflowAccepted.Should().BeFalse();
            (await api.GetResultAsync(c.WorkflowId, c.CommandId, completed.Id)).Value!.ResultId.Should().Be(completed.Id);
            (await api.GetResultAsync(c.WorkflowId, c.CommandId, Guid.NewGuid())).Success.Should().BeFalse();
            var page = await api.GetHistoryAsync(1, 1, DateOnly.FromDateTime(c.EvaluatedAtUtc), 1); page.Success.Should().BeTrue(page.ErrorMessage); page.Value!.Items.Should().ContainSingle();
            if (page.Value.PagingState is not null)
            {
                var next = await api.GetHistoryAsync(1, 1, DateOnly.FromDateTime(c.EvaluatedAtUtc), 1, page.Value.PagingState); next.Success.Should().BeTrue(next.ErrorMessage);
                (await api.GetHistoryAsync(1, 1, DateOnly.FromDateTime(c.EvaluatedAtUtc).AddDays(1), 1, page.Value.PagingState)).Success.Should().BeFalse();
            }
            using (PortfolioAccessScope.Push(new() { Principal = "", Roles = [] }))
                (await api.GetInvocationAsync(c.WorkflowId, c.CommandId)).Success.Should().BeFalse();
            var changed = c with { CausationId = Guid.NewGuid() };
            var conflict = await producer.RequestFunctionAsync<ExecuteTradeSelectionPipelineCommand, TradeSelectionExecutionId, FunctionResult<TradeSelectionFunctionCompletedEvent, TradeSelectionFunctionFailedEvent>>(changed.Subject, changed, changed.EntityId);
            conflict.Value!.Failed!.ReasonCode.Should().Be("TS.CONTRACT.CONFLICTING_DUPLICATE");
        }
        finally { await global::SupervisorTestLifecycle.ShutdownAsync(factory.Services); await producer.StopAsync(); }
    }
    [Fact, Trait("Gate", "TS-02")]
    public async Task Typed_policy_and_activation_use_real_Postgres_immutable_lifecycle()
    {
        await using var isolated = new TomasAI.IFM.IntegrationTesting.IsolatedIntegrationInfrastructure("selectiontyped", includeCql: false);
        await isolated.StartBrokerOnlyAsync();
        await using var factory = Host(brokerUrl: isolated.NatsUrl); _ = factory.CreateClient();
        await IsolatedApplicationStartup.StartAsync(factory.Services);
        var supervisor = factory.Services.GetRequiredService<IActorSupervisor>();
        try
        {
            await factory.Services.GetRequiredService<ConfigurationSchemaDb>().CreateAllAsync();
            var db = factory.Services.GetRequiredService<IConfigurationDbContext>(); var at = DateTime.UtcNow.AddSeconds(-1);
            var p = TradeSelectionDefaultProfiles.Create(Guid.NewGuid(), Domain.MarketData.Analytics.Shared.TimeFrameType.Weekly);
            await db.InsertTradeSelectionDraftAsync(p, "Trade selection integration fixture", "integration");
            var draft = await db.GetTradeSelectionVersionAsync(p.ParameterSetId, p.Version); draft!.PayloadSha256.Should().Be(TradeSelectionPolicy.Hash(p));
            Func<Task> premature = () => db.GetEffectiveTradeSelectionVersionAsync(p.ParameterSetId, p.Version, draft.PayloadSha256, at); await premature.Should().ThrowAsync<InvalidOperationException>();
            await db.PublishQualifiedAsync(StrategyParameterSetKind.TradeSelection, p.ParameterSetId, p.Version, at);
            var exact = await db.GetEffectiveTradeSelectionVersionAsync(p.ParameterSetId, p.Version, draft.PayloadSha256, at); exact.Status.Should().Be(ConfigurationParameterSetStatus.Published);
            var activation = new TradeSelectionActivation
            {
                SchemaVersion = 1,
                ParameterSetId = Guid.NewGuid(),
                Version = 1,
                PortfolioId = 1,
                FundId = 1,
                InstrumentRoot = "ES",
                TargetHorizon = p.TargetHorizon,
                SelectionPolicyReference = new() { Kind = CatalogPipelineParameterKind.TradeSelection, Id = p.ParameterSetId, Version = 1, PayloadSha256 = draft.PayloadSha256 }
            };
            await db.InsertTradeSelectionActivationDraftAsync(activation, "Trade selection integration fixture", "integration");
            await db.PublishQualifiedAsync(StrategyParameterSetKind.IntrinsicTimeStrategyWorkflow, activation.ParameterSetId, 1, at);
            var active = await db.GetEffectiveTradeSelectionActivationAsync(activation.ParameterSetId, 1, activation.Hash(), at); active.Should().BeEquivalentTo(activation);
            var storage = factory.Services.GetRequiredService<IDbContextFactory>();
            async Task Tamper(string table, Guid id) => await storage.ConfigurationDb.Use("SelectionVerification.Immutable", $"UPDATE reference_configuration.{table} SET description='changed' WHERE parameter_set_id=$1 AND version=1;")
                .SetParameters(new Values([id])).ExecuteCommandAsync();
            Func<Task> changePolicy = () => Tamper("trade_selection_parameter_set", p.ParameterSetId); await changePolicy.Should().ThrowAsync<Exception>();
            Func<Task> changeActivation = () => Tamper("intrinsic_time_strategy_workflow_parameter_set", activation.ParameterSetId); await changeActivation.Should().ThrowAsync<Exception>();
            var construction = new SelectionConstructionPolicy { SchemaVersion = 1, ParameterSetId = Guid.NewGuid(), Version = 1, MaximumLegs = 4, MinimumDaysToExpiry = 7, MaximumDaysToExpiry = 90, MinimumWingWidth = 5.000m, MaximumWingWidth = 10m, DeltaUnits = "UnderlyingEquivalent", MaximumDeltaTolerance = .10m };
            await db.InsertSelectionConstructionDraftAsync(construction, "Trade selection constraint fixture", "integration");
            await db.PublishQualifiedAsync(StrategyParameterSetKind.OrderComposition, construction.ParameterSetId, 1, at);
            var stored = await db.GetSelectionPipelinePolicyAsync(CatalogPipelineParameterKind.OrderComposition, construction.ParameterSetId, 1); TradeSelectionContracts.ValidatePipelinePolicy(stored!); stored!.PayloadSha256.Should().Be(construction.Hash());
            Func<Task> changeConstruction = () => Tamper("order_composition_parameter_set", construction.ParameterSetId); await changeConstruction.Should().ThrowAsync<Exception>();
            await db.RetireQualifiedAsync(StrategyParameterSetKind.OrderComposition, construction.ParameterSetId, 1, at.AddMilliseconds(1));
            await db.RetireQualifiedAsync(StrategyParameterSetKind.IntrinsicTimeStrategyWorkflow, activation.ParameterSetId, 1, at.AddMilliseconds(1));
            await db.RetireQualifiedAsync(StrategyParameterSetKind.TradeSelection, p.ParameterSetId, 1, at.AddMilliseconds(1));
            Func<Task> retired = () => db.GetEffectiveTradeSelectionVersionAsync(p.ParameterSetId, p.Version, draft.PayloadSha256, DateTime.UtcNow); await retired.Should().ThrowAsync<InvalidOperationException>();
        }
        finally { await global::SupervisorTestLifecycle.ShutdownAsync(factory.Services); }
    }
    [Fact, Trait("Gate", "TS-03")]
    public async Task Real_Postgres_assignment_paging_crosses_history_and_returns_seventeen_row_overflow_sentinel()
    {
        var settings = new TomasAI.IFM.Shared.Storage.DbConnectionSettings().Add("PortfolioDbConnection",
            Environment.GetEnvironmentVariable("IFM_POSTGRES_EVENTSOURCE_TEST_CONNECTION")
                ?? "Host=localhost;Port=5432;Database=event-source-test-db", "System.Data.Postgres");
        var logger = Substitute.For<Microsoft.Extensions.Logging.ILogger<TomasAI.IFM.Framework.Storage.DbProvider>>();
        await new TomasAI.IFM.Application.Storage.PortfolioDb.Schema.PortfolioSchemaDb(settings, logger).CreateAllAsync();
        var db = new TomasAI.IFM.Application.Storage.PortfolioDb.PortfolioDbContext(settings, logger);
        var c = await TradeSelectionFixture.Command(atUtc: DateTime.UtcNow); var a = c.SelectionBinding.PortfolioSnapshot.Assignments.Single();
        var id = Random.Shared.Next(1000000, 2000000); var now = c.EvaluatedAtUtc;
        try
        {
            for (var n = 0; n < 86; n++)
            {
                var row = a with { PortfolioId = id, FundId = id, TradeTemplateId = Guid.NewGuid(), AssignmentVersion = n + 1, Enabled = n % 2 == 0, AssetType = n % 2 == 0 ? "Futures" : "FuturesOptions", EffectiveUntilUtc = n < 70 ? now.AddSeconds(-1) : null };
                await db.UpsertAssignmentAsync(PortfolioProjection<FundTradeTemplateAssignmentReadModel>.Create(row, n + 1, 3000000 + n, now));
            }
            var rows = await db.GetSelectionAssignmentsAsync(id, id, 1, "Daily", "ES", now); rows.Should().HaveCount(16); rows.Should().Contain(x => !x.Enabled && x.AssetType == "FuturesOptions");
            var extra = a with { PortfolioId = id, FundId = id, TradeTemplateId = Guid.NewGuid(), AssignmentVersion = 87 };
            await db.UpsertAssignmentAsync(PortfolioProjection<FundTradeTemplateAssignmentReadModel>.Create(extra, 87, 3000087, now));
            (await db.GetSelectionAssignmentsAsync(id, id, 1, "Daily", "ES", now)).Should().HaveCount(17);
        }
        finally
        {
            await db.Use("SelectionVerification.CleanupAssignments", "DELETE FROM portfolio.fund_template_assignment WHERE portfolio_id=$1 AND fund_id=$2 AND fund_mandate_version=$3;")
                .SetParameters(new Values(new Npgsql.NpgsqlParameter[]
                {
                    new() { Value = id }, new() { Value = id }, new() { Value = 1L }
                })).ExecuteCommandAsync();
        }
    }
    [Fact, Trait("Gate", "TS-05"), Trait("Gate", "TS-08")]
    public async Task Actual_Postgres_projection_orphan_after_append_failure_is_recovered_by_the_identical_Function_request()
    {
        var recorder = new FailingRepository();
        await using var isolated = new TomasAI.IFM.IntegrationTesting.IsolatedIntegrationInfrastructure("selectioncrash", includeCql: false);
        await isolated.StartBrokerOnlyAsync();
        await using var factory = Host(services =>
        {
            var container = (SimpleInjector.Container)services.Single(x => x.ServiceType == typeof(SimpleInjector.Container)).ImplementationInstance!;
            container.Register<TradeSelectionFunctionStateRepository>(); recorder.Resolve = () => container.GetInstance<TradeSelectionFunctionStateRepository>();
            container.RegisterInstance<IEventSourceFunctionStateRepository<TradeSelectionFunctionState, ExecuteTradeSelectionPipelineCommand>>(recorder);
        }, brokerUrl: isolated.NatsUrl); _ = factory.CreateClient();
        await IsolatedApplicationStartup.StartAsync(factory.Services);
        var supervisor = factory.Services.GetRequiredService<IActorSupervisor>();
        var producer = factory.Services.GetRequiredService<IActorProducer>(); await producer.StartAsync(new(ActorType.Realtime, "SelectionCrashVerification"));
        try
        {
            await factory.Services.GetRequiredService<TradeSchemaDb>().CreateAllAsync();
            var c = await TradeSelectionFixture.Command(atUtc: DateTime.UtcNow);
            var first = await producer.RequestFunctionAsync<ExecuteTradeSelectionPipelineCommand, TradeSelectionExecutionId, FunctionResult<TradeSelectionFunctionCompletedEvent, TradeSelectionFunctionFailedEvent>>(c.Subject, c, c.EntityId);
            first.Value!.IsFailed.Should().BeTrue(); first.Value.Failed!.ReasonCode.Should().Be("TS.PERSISTENCE.FAILED");
            (await database.TradeDb.GetTradeSelectionInvocationAsync(c.WorkflowId, c.CommandId)).Should().NotBeNull("projection precedes completed append");
            (await recorder.Resolve().LoadStateAsync(c)).IsCompleted.Should().BeFalse();
            recorder.Fail = false;
            var retry = await producer.RequestFunctionAsync<ExecuteTradeSelectionPipelineCommand, TradeSelectionExecutionId, FunctionResult<TradeSelectionFunctionCompletedEvent, TradeSelectionFunctionFailedEvent>>(c.Subject, c, c.EntityId);
            retry.Value!.IsCompleted.Should().BeTrue(retry.Value.Failed?.ErrorMessage); (await recorder.Resolve().LoadStateAsync(c)).IsCompleted.Should().BeTrue();
        }
        finally { await global::SupervisorTestLifecycle.ShutdownAsync(factory.Services); await producer.StopAsync(); }
    }
    sealed class FailingRepository : IEventSourceFunctionStateRepository<TradeSelectionFunctionState, ExecuteTradeSelectionPipelineCommand>
    {
        public bool Fail = true; public Func<TradeSelectionFunctionStateRepository> Resolve = null!;
        public ValueTask<TradeSelectionFunctionState> LoadStateAsync(ExecuteTradeSelectionPipelineCommand c, CancellationToken t = default) => Resolve().LoadStateAsync(c, t);
        public ValueTask SaveCompletedStateAsync(IFunctionActorContext context, TradeSelectionFunctionState state, ExecuteTradeSelectionPipelineCommand c, CancellationToken t = default)
            => Fail ? ValueTask.FromException(new InvalidOperationException("Injected completed append failure")) : Resolve().SaveCompletedStateAsync(context, state, c, t);
    }
    static string IsolatedHostBroker(string? requested, bool isolatedTransport)
    {
        var shared = DomainActorIntegrationInfrastructureFixture.NatsUrl;
        if (!isolatedTransport) return requested ?? shared;
        return requested is null || string.Equals(requested, shared, StringComparison.Ordinal)
            ? Environment.GetEnvironmentVariable("IFM_CONFIGURED_TEST_NATS_URL")
                ?? throw new InvalidOperationException("A separately owned broker is required for an additional API host.")
            : requested;
    }

    [Fact]
    public void Additional_host_transport_cannot_share_the_assembly_hosts_command_consumers()
    {
        var shared = DomainActorIntegrationInfrastructureFixture.NatsUrl;
        var separate = Environment.GetEnvironmentVariable("IFM_CONFIGURED_TEST_NATS_URL")!;
        Assert.NotEqual(shared, separate);
        Assert.Equal(separate, IsolatedHostBroker(null, true));
        Assert.Equal(separate, IsolatedHostBroker(shared, true));
        Assert.Equal("nats://127.0.0.1:45678", IsolatedHostBroker("nats://127.0.0.1:45678", true));
        Assert.Equal(shared, IsolatedHostBroker(null, false));
    }

    TomasAI.IFM.IntegrationTesting.KestrelWebApplicationFactory<TomasAI.IFM.Application.Api.Server.ApiServerEntryPoint> Host(Action<IServiceCollection>? configure = null, string? brokerUrl = null, bool actualPortfolio = false, bool isolatedTransport = true, bool actualMarketData = false) => sourceFactory.WithWebHostBuilder(builder => EventLogEngineQualification.Configure(builder).UseSetting("IFM_TEST_ACTOR_DOMAIN", "TomasAI.IFM.Domain.Application.Actor,TomasAI.IFM.Domain.Trade,TomasAI.IFM.Domain.MarketData.Analytics" + (actualPortfolio ? ",TomasAI.IFM.Domain.Portfolio" : "")
        + (actualMarketData ? ",TomasAI.IFM.Domain.MarketData,TomasAI.IFM.Domain.MarketData.Securities,TomasAI.IFM.Domain.Reference" : ""))
        .UseSetting("IFM_TEST_NATS_URL", IsolatedHostBroker(brokerUrl, isolatedTransport)).ConfigureServices(services =>
        {
            services.RemoveAll<TomasAI.IFM.Domain.Application.Shared.IApplicationStartupActivities>();
            services.AddSingleton<TomasAI.IFM.Domain.Application.Shared.IApplicationStartupActivities, IsolatedApplicationStartup>();
            if (isolatedTransport)
            {
                var transportUrl = IsolatedHostBroker(brokerUrl, isolatedTransport);
                // The assembly-shared host remains alive on its own broker. Bind every
                // transport role explicitly so its consumers cannot steal this host's requests.
                services.RemoveAll<INatsProducerOptions>();
                services.AddSingleton<INatsProducerOptions>(new NatsProducerOptions { Url = transportUrl });
                services.RemoveAll<INatsEventListenerOptions>();
                services.AddSingleton<INatsEventListenerOptions>(new NatsEventListenerOptions { Url = transportUrl });
                services.RemoveAll<INatsJetStreamProducerOptions>();
                services.AddSingleton<INatsJetStreamProducerOptions>(new NatsJetStreamProducerOptions { Url = transportUrl });
                var consumer = services.Last(value => value.ServiceType == typeof(INatsConsumerOptions)).ImplementationInstance as NatsConsumerOptions
                    ?? throw new InvalidOperationException("Expected explicit Core NATS consumer settings.");
                consumer.Url = transportUrl;
                var eventConsumer = services.Last(value => value.ServiceType == typeof(INatsJetStreamConsumerOptions)).ImplementationInstance as NatsJetStreamConsumerOptions
                    ?? throw new InvalidOperationException("Expected explicit JetStream consumer settings.");
                eventConsumer.Url = transportUrl;
            }
            services.AddSingleton(new IntrinsicTimeStrategyWorkflowOptions { Enabled = false });
            var validators = TradeSelectionCatalogCapabilities.Create().Concat(TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.OrderComposer.Model.CompositionCatalogCapabilities.Create())
                .Concat(TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.RiskManager.Model.RiskCatalogCapabilities.Create());
            var registry = new StrategyCatalogCapabilityRegistry(validators); services.RemoveAll<IStrategyCatalogCapabilities>(); services.AddSingleton<IStrategyCatalogCapabilities>(registry);
            var container = (SimpleInjector.Container)services.Single(x => x.ServiceType == typeof(SimpleInjector.Container)).ImplementationInstance!;
            container.Options.AllowOverridingRegistrations = true;
            container.Register<TomasAI.IFM.Domain.Application.Shared.IApplicationStartupActivities>(
                () => new IsolatedApplicationStartup(container.GetInstance<IActorSupervisor>()), SimpleInjector.Lifestyle.Singleton);
            if (!actualPortfolio)
            {
                var authority = Substitute.For<IPortfolioQueryApi>();
                authority.GetFundAsync(1, 1, Arg.Any<long?>(), Arg.Any<CancellationToken>()).Returns(new ServiceOk<FundMandateReadModel>(new() { PortfolioId = 1, FundId = 1 }));
                services.RemoveAll<IPortfolioQueryApi>(); services.AddSingleton(authority);
                container.Options.AllowOverridingRegistrations = true; container.RegisterInstance<IPortfolioQueryApi>(authority);
            }
            container.RegisterInstance<IStrategyCatalogCapabilities>(registry); configure?.Invoke(services);
        }));
    readonly record struct Values(object[] Items) : TomasAI.IFM.Shared.Storage.IBindValue { public object Bind() => Items; }
}
