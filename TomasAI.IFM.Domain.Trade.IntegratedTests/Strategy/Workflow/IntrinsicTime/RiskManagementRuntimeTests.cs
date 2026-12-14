using TomasAI.IFM.Domain.Reference.Configuration;
using TomasAI.IFM.Domain.Trade.Shared;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Identity;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.Commands;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.Events;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.RiskManagement;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.RiskManager.Function.Actor;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.RiskManager.Function.State;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.RiskManager.Model;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.RiskManager.Realtime;
using TomasAI.IFM.Domain.Trade.UnitTests.Strategy.Workflow.IntrinsicTime.RiskManager;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.EventSourcing;
using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Commands;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Events;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Model;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Command.State;

namespace TomasAI.IFM.Domain.Trade.IntegratedTests.Strategy.Workflow.IntrinsicTime;

public sealed partial class TradeSelectionRuntimeTests
{
    [Fact, Trait("Category", "PortfolioFinancialRuntime")]
    public async Task Real_risk_actor_persists_independent_resized_attempt_and_replays_both_results()
    {
        var broker = Environment.GetEnvironmentVariable("IFM_FINANCIAL_TEST_NATS_URL")
            ?? throw new InvalidOperationException("An isolated test broker is required.");
        await using var host = Host(brokerUrl: broker); await IsolatedApplicationStartup.StartHostAsync(host);
        var supervisor = host.Services.GetRequiredService<IActorSupervisor>();
        var producer = host.Services.GetRequiredService<IActorProducer>();
        await producer.StartAsync(new(ActorType.Realtime, $"RiskResize{Guid.NewGuid():N}"));
        try
        {
            await host.Services.GetRequiredService<TomasAI.IFM.Application.Storage.TradeDb.Schema.TradeSchemaDb>().CreateAllAsync();
            // Initialize assertion diagnostics before opening the fixed one-second market window.
            true.Should().BeTrue();
            new RiskEvaluator().Calculate(await RiskFixture.Command());
            var original = await RiskFixture.Command(atUtc: DateTime.UtcNow, contractId: $"RMR{Guid.NewGuid():N}", environment: "Emulator");
            async Task<RiskManagementFunctionCompletedEvent> Execute(ExecuteRiskManagementPipelineCommand request)
            {
                var reply = await producer.RequestFunctionAsync<ExecuteRiskManagementPipelineCommand, RiskManagementExecutionId,
                    FunctionResult<RiskManagementFunctionCompletedEvent, RiskManagementFunctionFailedEvent>>(request.Subject, request, request.EntityId);
                reply.Success.Should().BeTrue(reply.ErrorMessage);
                reply.Value!.IsCompleted.Should().BeTrue(reply.Value.Failed?.ErrorMessage);
                return reply.Value.Completed!;
            }
            var first = await Execute(original);
            first.Result.StrategyUnits.Should().Be(10);
            var view = new IntrinsicTimeStrategyWorkflowView
            {
                EntityId = original.WorkflowEntityId,
                WorkflowId = original.WorkflowId,
                CorrelationId = original.CorrelationId,
                WorkflowRevision = original.InputWorkflowRevision + 1,
                ExpiresAtUtc = original.ExpiresAtUtc,
                Status = WorkflowStrategyMachineStatus.Started,
                CurrentStage = StrategyWorkflowStage.RiskManagement,
                RiskExecution = original,
                RiskManagement = new()
                {
                    ProcessingStatus = StrategyActorProcessingStatus.Completed,
                    Result = StrategyStageResultEnvelope.CreateRisk(first.Result),
                    SourceEventId = original.CommandId
                }
            };
            // Labelled financial snapshot models contention before a reservation is sent.
            // The absent-receipt/exclusive-fence protocol is separately exercised against real PostgreSQL.
            var snapshot = new TomasAI.IFM.Domain.Portfolio.Shared.Financial.FinancialAdmissionSnapshot(1,
                first.Result.PortfolioId, first.Result.FundId, "Active", true, true, original.Authority,
                original.SizingAuthority.AvailableCash, original.SizingAuthority.Limits.ToArray(),
                original.SizingAuthority.Limits.Where(x => x.Measure == TomasAI.IFM.Domain.Portfolio.Shared.Financial.CapacityMeasure.GrossContracts)
                    .Select(x => new TomasAI.IFM.Domain.Portfolio.Shared.Financial.CapacityUsed(x.ScopeKind, x.ScopeKey, x.Measure, x.Unit, x.Maximum - 2, 0, 0)).ToArray(),
                "Emulator", "resize-fixture/account", original.SizingAuthority.PerTradeLossBudget);
            var now = DateTime.UtcNow;
            var resized = RiskResizing.Next(view, new(TomasAI.IFM.Domain.Portfolio.Shared.Financial.FinancialReadStatus.Found,
                snapshot, 2, now), now).RiskExecution!;
            var second = await Execute(resized);
            second.Result.StrategyUnits.Should().Be(2);
            second.Result.UnitCandidateHash.Should().Be(first.Result.UnitCandidateHash);
            second.Result.SizedOrderHash.Should().NotBe(first.Result.SizedOrderHash);
            var repository = host.Services.GetRequiredService<SimpleInjector.Container>()
                .GetInstance<IEventSourceFunctionStateRepository<RiskManagementFunctionState, ExecuteRiskManagementPipelineCommand>>();
            var store = host.Services.GetRequiredService<IDbContextFactory>().TradeDb.DbReader;
            var recovery = host.Services.GetRequiredService<RiskObservationRecoveryService>();
            foreach (var (request, result) in new[] { (original, first), (resized, second) })
            {
                var persisted = await repository.LoadStateAsync(request);
                RiskContracts.Hash(persisted.CompletedEvent!.Result).Should().Be(RiskContracts.Hash(result.Result));
                RiskContracts.Hash((await Execute(request)).Result).Should().Be(RiskContracts.Hash(result.Result));
                var projected = await store.GetRiskCompletionAsync(request.WorkflowId.Value, request.CommandId);
                projected.Should().NotBeNull("the completion and its read model must commit together");
                projected!.EventId.Should().Be(persisted.CompletedEvent.EventId);
                RiskContracts.Hash(projected.Result).Should().Be(RiskContracts.Hash(result.Result));
            }

            // A legacy completion is reconstructed from verified committed history.
            var postgres = host.Services.GetRequiredService<TomasAI.IFM.Application.Storage.EventSourceDb.IPostgresEventTransaction>();
            // The shared qualification database can contain more than one
            // recovery page from preceding cases. Drain those receipts before
            // fault-injecting this case's two adjacent completion facts.
            using (var recoveryDeadline = new CancellationTokenSource(TimeSpan.FromSeconds(30)))
                while (await recovery.ProjectCompletionPageAsync(recoveryDeadline.Token) > 0) { }
            var sourceIds = new[] { first.EventId, second.EventId };
            sourceIds.Should().OnlyContain(id => id > 0);
            const string receiptConstraint = "test_reject_second_risk_completion_receipt";
            await postgres.ExecuteAsync(async (db, token) =>
            {
                await db.ExecuteAsync("DELETE FROM trade.risk_management_completion WHERE workflow_id=$1 AND invocation_id=ANY($2)",
                    [original.WorkflowId.Value, new[] { original.CommandId, resized.CommandId }], token);
                await db.ExecuteAsync("DELETE FROM risk_history_projection_receipt WHERE projection_name='risk-completion-v1' AND event_id=ANY($1)",
                    [sourceIds], token);
                var rejectedId = second.EventId.ToString(System.Globalization.CultureInfo.InvariantCulture);
                await db.ExecuteAsync($"ALTER TABLE risk_history_projection_receipt ADD CONSTRAINT {receiptConstraint} CHECK (event_id <> {rejectedId}) NOT VALID",
                    [], token);
                return true;
            });
            try
            {
                await FluentActions.Awaiting(() => recovery.ProjectCompletionPageAsync(CancellationToken.None))
                    .Should().ThrowAsync<Npgsql.PostgresException>()
                    .Where(error => error.ConstraintName == receiptConstraint);
                (await store.GetRiskCompletionAsync(original.WorkflowId.Value, original.CommandId)).Should().BeNull();
                (await store.GetRiskCompletionAsync(resized.WorkflowId.Value, resized.CommandId)).Should().BeNull();
                var receipts = await postgres.ExecuteOnceAsync((db, token) => db.ScalarAsync(
                    "SELECT count(*) FROM risk_history_projection_receipt WHERE projection_name='risk-completion-v1' AND event_id=ANY($1)",
                    [sourceIds], token));
                receipts.Should().Be(0L);
            }
            finally
            {
                await postgres.ExecuteOnceAsync((db, token) => db.ExecuteAsync(
                    $"ALTER TABLE risk_history_projection_receipt DROP CONSTRAINT {receiptConstraint}", [], token));
            }
            while (await recovery.ProjectCompletionPageAsync(CancellationToken.None) > 0) { }
            var rebuilt = await store.GetRiskCompletionAsync(original.WorkflowId.Value, original.CommandId);
            rebuilt.Should().NotBeNull();
            RiskContracts.Hash(rebuilt!.Result).Should().Be(RiskContracts.Hash(first.Result));
            var rebuiltResize = await store.GetRiskCompletionAsync(resized.WorkflowId.Value, resized.CommandId);
            rebuiltResize.Should().NotBeNull();
            RiskContracts.Hash(rebuiltResize!.Result).Should().Be(RiskContracts.Hash(second.Result));
            var rebuiltReceipts = await postgres.ExecuteOnceAsync((db, token) => db.ScalarAsync(
                "SELECT count(*) FROM risk_history_projection_receipt WHERE projection_name='risk-completion-v1' AND event_id=ANY($1)",
                [sourceIds], token));
            rebuiltReceipts.Should().Be(2L);
        }
        finally { await global::SupervisorTestLifecycle.ShutdownAsync(host.Services); await producer.StopAsync(); }
    }
    [Fact, Trait("Category", "PortfolioFinancialRuntime"), Trait("Gate", "PF-FIN-05")]
    public async Task Risk_profiles_publish_exact_horizon_versions_in_real_configuration_storage()
    {
        var broker = Environment.GetEnvironmentVariable("IFM_FINANCIAL_TEST_NATS_URL") ?? throw new InvalidOperationException("An isolated test broker is required.");
        await using var host = Host(brokerUrl: broker); await IsolatedApplicationStartup.StartHostAsync(host); var supervisor = host.Services.GetRequiredService<IActorSupervisor>();
        try
        {
            await host.Services.GetRequiredService<TomasAI.IFM.Application.Storage.ConfigurationDb.Schema.ConfigurationSchemaDb>().CreateAllAsync();
            var db = host.Services.GetRequiredService<TomasAI.IFM.Application.Storage.ConfigurationDb.IConfigurationDbContext>();
            foreach (var horizon in new[] { TomasAI.IFM.Domain.MarketData.Analytics.Shared.TimeFrameType.Daily, TomasAI.IFM.Domain.MarketData.Analytics.Shared.TimeFrameType.Weekly, TomasAI.IFM.Domain.MarketData.Analytics.Shared.TimeFrameType.Monthly })
            {
                var policy = RiskParameterSet.Default(horizon) with { ParameterSetId = Guid.NewGuid() };
                await db.InsertRiskManagementDraftAsync(policy, "Isolated Risk publication qualification", "risk-publication-fixture");
                var kind = TomasAI.IFM.Domain.Reference.Shared.StrategyCatalog.CatalogPipelineParameterKind.RiskManagement;
                var draft = await db.GetSelectionPipelinePolicyAsync(kind, policy.ParameterSetId, 1); draft!.Status.Should().Be(TomasAI.IFM.Domain.Reference.Shared.StrategyCatalog.CatalogLifecycleStatus.Draft);
                await db.PublishQualifiedAsync(TomasAI.IFM.Domain.Strategy.Contracts.Shared.Configuration.StrategyParameterSetKind.RiskManagement, policy.ParameterSetId, 1, DateTime.UtcNow.AddSeconds(-1));
                var published = await db.GetSelectionPipelinePolicyAsync(kind, policy.ParameterSetId, 1);
                published!.Status.Should().Be(TomasAI.IFM.Domain.Reference.Shared.StrategyCatalog.CatalogLifecycleStatus.Published);
                published.PayloadSha256.Should().Be(policy.Hash()); RiskParameterSet.Read(published.PayloadJson).TargetHorizon.Should().Be(horizon);
                await FluentActions.Awaiting(() => db.InsertRiskManagementDraftAsync(policy with { MaximumUnits = 11 }, "Conflicting identity", "fixture")).Should().ThrowAsync<Exception>();
                (await db.GetSelectionPipelinePolicyAsync(kind, policy.ParameterSetId, 1))!.PayloadSha256.Should().Be(policy.Hash());
            }
        }
        finally { await global::SupervisorTestLifecycle.ShutdownAsync(host.Services); }
    }
    [Theory, Trait("Category", "PortfolioFinancialRuntime"), Trait("Gate", "PF-FIN-05")]
    [InlineData(TomasAI.IFM.Domain.MarketData.Analytics.Shared.TimeFrameType.Daily)]
    [InlineData(TomasAI.IFM.Domain.MarketData.Analytics.Shared.TimeFrameType.Weekly)]
    [InlineData(TomasAI.IFM.Domain.MarketData.Analytics.Shared.TimeFrameType.Monthly)]
    public async Task Real_risk_actor_qualifies_all_twelve_variants_for_one_triggering_horizon(TomasAI.IFM.Domain.MarketData.Analytics.Shared.TimeFrameType horizon)
    {
        var broker = Environment.GetEnvironmentVariable("IFM_FINANCIAL_TEST_NATS_URL") ?? throw new InvalidOperationException("An isolated test broker is required.");
        await using var host = Host(brokerUrl: broker); await IsolatedApplicationStartup.StartHostAsync(host);
        var supervisor = host.Services.GetRequiredService<IActorSupervisor>(); var producer = host.Services.GetRequiredService<IActorProducer>();
        await producer.StartAsync(new(ActorType.Realtime, $"RiskMatrix{Guid.NewGuid():N}"));
        try
        {
            foreach (var variant in TomasAI.IFM.Domain.Trade.UnitTests.Strategy.Workflow.IntrinsicTime.OrderComposer.CompositionFixture.Variants)
            {
                // Upstream market/configuration envelopes are labelled fixtures; the Risk calculation, actor and persistence are real.
                new RiskEvaluator().Calculate(await RiskFixture.Command(variant, horizon: horizon));
                var request = await RiskFixture.Command(variant, DateTime.UtcNow, $"RMM{Guid.NewGuid():N}", horizon);
                var reply = await producer.RequestFunctionAsync<ExecuteRiskManagementPipelineCommand, RiskManagementExecutionId,
                    FunctionResult<RiskManagementFunctionCompletedEvent, RiskManagementFunctionFailedEvent>>(request.Subject, request, request.EntityId);
                reply.Success.Should().BeTrue($"{horizon}/{variant}: {reply.ErrorMessage}");
                reply.Value!.IsCompleted.Should().BeTrue($"{horizon}/{variant}: {reply.Value.Failed?.ErrorMessage}");
                var result = reply.Value.Completed!.Result;
                result.Outcome.Should().Be(RiskAssessmentOutcome.Approved, $"{horizon}/{variant}: {string.Join(',', result.Reasons)}");
                result.TargetHorizon.Should().Be(horizon); result.StrategyUnits.Should().Be(10);
                result.Legs.Should().HaveCount(request.CompositionResult.ReadCompositionResult().Candidate!.Legs.Length);
                var repository = host.Services.GetRequiredService<SimpleInjector.Container>().GetInstance<IEventSourceFunctionStateRepository<RiskManagementFunctionState, ExecuteRiskManagementPipelineCommand>>();
                var restored = await repository.LoadStateAsync(request); RiskContracts.Hash(restored.CompletedEvent!.Result).Should().Be(RiskContracts.Hash(result));
            }
        }
        finally { await global::SupervisorTestLifecycle.ShutdownAsync(host.Services); await producer.StopAsync(); }
    }
    [Fact, Trait("Category", "PortfolioFinancialRuntime"), Trait("Gate", "PF-FIN-05")]
    public async Task Audited_but_uncommitted_risk_preparation_is_resumed_by_the_actual_workflow_actor()
    {
        string broker = Environment.GetEnvironmentVariable("IFM_FINANCIAL_TEST_NATS_URL")
            ?? throw new InvalidOperationException("An isolated IFM_FINANCIAL_TEST_NATS_URL is required.");
        await using var host = Host(brokerUrl: broker); await IsolatedApplicationStartup.StartHostAsync(host);
        var supervisor = host.Services.GetRequiredService<IActorSupervisor>(); var producer = host.Services.GetRequiredService<IActorProducer>();
        await producer.StartAsync(new(ActorType.Realtime, "FinancialPreparationVerification"));
        try
        {
            var input = await RiskFixture.Command(atUtc: DateTime.UtcNow, contractId: $"RMQ{Guid.NewGuid():N}"); var composition = input.CompositionResult.ReadCompositionResult();
            var command = new PrepareRiskManagementCommand
            {
                CommandId = Guid.NewGuid(),
                EntityId = input.WorkflowEntityId,
                Subject = new(ActorType.Command, PrepareRiskManagementCommand.Actor, PrepareRiskManagementCommand.Verb, input.WorkflowEntityId.Format()),
                WorkflowId = input.WorkflowId,
                InputWorkflowRevision = 5,
                EvidenceCollected = true
            };
            var view = new IntrinsicTimeStrategyWorkflowView
            {
                EntityId = input.WorkflowEntityId,
                WorkflowId = input.WorkflowId,
                WorkflowRevision = 5,
                Status = WorkflowStrategyMachineStatus.Started,
                CurrentStage = StrategyWorkflowStage.RiskManagement,
                ExpiresAtUtc = input.ExpiresAtUtc,
                CorrelationId = input.CorrelationId,
                OrderComposition = new() { Result = input.CompositionResult, SourceEventId = composition.ResultId },
                RiskManagement = new() { ProcessingStatus = StrategyActorProcessingStatus.Processing, InputWorkflowRevision = 5 },
                SelectionBinding = new() { CatalogDefinitions = [new() { Key = composition.Candidate!.DeploymentKey, PipelineParameters = [] }] }
            };
            var seed = new WorkflowStrategyStateUpdatedEvent
            {
                Id = Guid.NewGuid(),
                CommandId = Guid.NewGuid(),
                EntityId = view.EntityId,
                State = view,
                WorkflowId = view.WorkflowId,
                WorkflowRevision = 5,
                AggregateId = view.EntityId.Format(),
                ReceivedOn = DateTime.UtcNow,
                Subject = new(ActorType.Event, WorkflowStrategyStateUpdatedEvent.Actor, WorkflowStrategyStateUpdatedEvent.Verb, view.EntityId.Format())
            };
            var db = host.Services.GetRequiredService<IEventSourceActorDbContext>();
            await db.SaveEventsAsync(command.StreamId, seed.CommandId, new DomainEventCollection([seed]), 0, CancellationToken.None);
            (await (new TomasAI.IFM.Application.EventSourcing.Command.CommandAuditCoordinator(db)).TryReserveAsync(command)).Accepted.Should().BeTrue();
            var reply = await producer.RequestAsync<PrepareRiskManagementCommand, IntrinsicTimeStrategyWorkflowEntityId, GuidResult>(command.Subject, command, command.EntityId);
            reply.Success.Should().BeTrue(reply.ErrorMessage);
            var container = host.Services.GetRequiredService<SimpleInjector.Container>();
            var repository = container.GetInstance<IEventSourceActorStateRepository<IntrinsicTimeStrategyWorkflowCommandState>>();
            var actual = (await repository.LoadStateAsync(command)).CurrentView!;
            actual.WorkflowRevision.Should().Be(6);
            actual.RiskManagement.Failure!.ErrorType.Should().Be("RiskPreparationFailed");
            actual.RiskManagement.Failure.ErrorMessage.Should().Be("RM.CONFIG.MISSING");
            // Duplicate confirmation must not turn a durable failed preparation into a different invocation.
            var replay = await producer.RequestAsync<PrepareRiskManagementCommand, IntrinsicTimeStrategyWorkflowEntityId, GuidResult>(command.Subject, command, command.EntityId);
            replay.Success.Should().BeTrue(replay.ErrorMessage);
            (await repository.LoadStateAsync(command)).CurrentView!.WorkflowRevision.Should().Be(6);
        }
        finally { await global::SupervisorTestLifecycle.ShutdownAsync(host.Services); await producer.StopAsync(); }
    }
    [Fact, Trait("Category", "PortfolioFinancialRuntime"), Trait("Gate", "PF-FIN-05")]
    public async Task Risk_real_actor_pool_NATS_Postgres_completion_reconstruction_and_conflict()
    {
        string broker = Environment.GetEnvironmentVariable("IFM_FINANCIAL_TEST_NATS_URL")
            ?? throw new InvalidOperationException("An isolated IFM_FINANCIAL_TEST_NATS_URL is required.");
        await using var host = Host(brokerUrl: broker); await IsolatedApplicationStartup.StartHostAsync(host);
        var supervisor = host.Services.GetRequiredService<IActorSupervisor>();
        var producer = host.Services.GetRequiredService<IActorProducer>();
        await producer.StartAsync(new(ActorType.Realtime, "FinancialRiskVerification"));
        try
        {
            // Warm the calculation/JIT before creating the one-second live input; no production deadline override.
            new RiskEvaluator().Calculate(await RiskFixture.Command());
            var request = await RiskFixture.Command(atUtc: DateTime.UtcNow, contractId: $"RMQ{Guid.NewGuid():N}");
            var reply = await producer.RequestFunctionAsync<ExecuteRiskManagementPipelineCommand, RiskManagementExecutionId,
                FunctionResult<RiskManagementFunctionCompletedEvent, RiskManagementFunctionFailedEvent>>(request.Subject, request, request.EntityId);
            reply.Success.Should().BeTrue(reply.ErrorMessage);
            reply.Value!.IsCompleted.Should().BeTrue(reply.Value.Failed?.ErrorMessage);
            var completed = reply.Value.Completed!;
            completed.CapacityAssessment.Eligible.Should().BeTrue(); completed.EventId.Should().BePositive();
            var container = host.Services.GetRequiredService<SimpleInjector.Container>();
            container.GetInstance<IRiskManagementFunctionContext>().Should().BeSameAs(container.GetInstance<IFunctionActorContext<RiskManagementFunctionActor>>());
            var repository = container.GetInstance<IEventSourceFunctionStateRepository<RiskManagementFunctionState, ExecuteRiskManagementPipelineCommand>>();
            var reconstructed = await repository.LoadStateAsync(request);
            reconstructed.Matches(request).Should().BeTrue();
            RiskContracts.Hash(reconstructed.CompletedEvent!.Result).Should().Be(RiskContracts.Hash(completed.Result));
            var replay = await producer.RequestFunctionAsync<ExecuteRiskManagementPipelineCommand, RiskManagementExecutionId,
                FunctionResult<RiskManagementFunctionCompletedEvent, RiskManagementFunctionFailedEvent>>(request.Subject, request, request.EntityId);
            replay.Value!.Completed!.Id.Should().Be(completed.Id);
            var changed = request with { IncrementalLossReserve = 1 }; changed = changed with { InputSha256 = changed.Fingerprint() };
            var conflict = await producer.RequestFunctionAsync<ExecuteRiskManagementPipelineCommand, RiskManagementExecutionId,
                FunctionResult<RiskManagementFunctionCompletedEvent, RiskManagementFunctionFailedEvent>>(changed.Subject, changed, changed.EntityId);
            conflict.Value!.Failed!.ReasonCode.Should().Be("RM.INPUT.CONFLICTING_DUPLICATE");
        }
        finally { await global::SupervisorTestLifecycle.ShutdownAsync(host.Services); await producer.StopAsync(); }
    }
}
