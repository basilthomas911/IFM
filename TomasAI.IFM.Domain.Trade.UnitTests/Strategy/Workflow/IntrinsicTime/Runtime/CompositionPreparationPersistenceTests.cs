using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using TomasAI.IFM.Application.EventProjector.Contracts;
using TomasAI.IFM.Application.MarketData.Contracts;
using TomasAI.IFM.Application.MarketData.Pricing;
using TomasAI.IFM.Application.MarketData.Subscriptions;
using TomasAI.IFM.Application.MarketData.Subscriptions.Persistence;
using TomasAI.IFM.Application.Storage.EventSourceDb;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Commands;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Events;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Model;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Command.Actor;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Command.State;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.OrderComposer.Model;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.OrderComposer.Realtime;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Runtime;
using TomasAI.IFM.Framework.Serialization;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.EventProjector;
using TomasAI.IFM.TestSupport.ResidentActors;

namespace TomasAI.IFM.Domain.Trade.UnitTests.Strategy.Workflow.IntrinsicTime.Runtime;

public sealed class CompositionPreparationPersistenceTests
{
    internal static async Task VerifyResidentHandoffAsync(WorkflowDecisionBatchRunner.Evidence evidence, WorkflowStrategyStateUpdatedEvent terminal)
    {
        var acceptance = Assert.Single(evidence.Commands.OfType<AcceptOrderCompositionPreparationCommand>());
        var preparation = MessagePackBinarySerializer.Shared.Deserialize<CompositionPreparation>(acceptance.PreparedMarketPayload!.Value.ToArray())!;
        await using var db = new ResidentPilotDatabase();
        await db.InitializeAsync();
        await db.InitializeTradeAsync();
        var state = new IntrinsicTimeStrategyWorkflowCommandState();
        terminal = terminal with { SkipPipelineDispatch = true, State = terminal.State with
        { Status = WorkflowStrategyMachineStatus.Completed, Outcome = StrategyWorkflowOutcome.NoTrade } };
        var snapshot = terminal with { CommandId = acceptance.CommandId };
        Assert.True(state.Apply(snapshot, addEvent: true));
        var projector = Substitute.For<IEventProjector<IntrinsicTimeStrategyWorkflowCommandActor>>();
        var repository = new IntrinsicTimeStrategyWorkflowStateRepository(db.States, db.Events, Substitute.For<IActorService>(),
            projector, NullLogger<IntrinsicTimeStrategyWorkflowStateRepository>.Instance, db.Databases, db.Transactions);
        // An unconfirmed source commit must roll back preparation as well as workflow events.
        db.Transactions.FailNextCommit = true;
        await Assert.ThrowsAsync<InvalidOperationException>(async () => await repository.SaveStateAsync(
            Substitute.For<ICommandActorContext<IntrinsicTimeStrategyWorkflowCommandActor>>(), state, acceptance));
        Assert.Null(await db.Market.ReadAsync(preparation.Key, default));
        await projector.DidNotReceiveWithAnyArgs().DomainEventsProjectionAsync(default!);
        await repository.SaveStateAsync(Substitute.For<ICommandActorContext<IntrinsicTimeStrategyWorkflowCommandActor>>(), state, acceptance);
        Assert.Equal(preparation.Digest, (await db.Market.ReadAsync(preparation.Key, default))!.Digest);

        // A fresh repository reads the identical capture, even after the original quotes expire.
        await using var restarted = new ResidentPilotDatabase(db.TestConnectionString);
        await restarted.InitializeAsync();
        var restored = await restarted.Market.ReadAsync(preparation.Key, default);
        Assert.Equal(preparation.Snapshot.SnapshotId, restored!.Snapshot.SnapshotId);
        Assert.Equal(preparation.PreparedAtUtc, restored.PreparedAtUtc);
        await db.Transactions.ExecuteOnceAsync(async (transaction, token) =>
        {
            await CompositionPreparationPersistence.SaveAsync(transaction, acceptance, token);
            return true;
        });
        var journal = Substitute.For<ICommittedBusinessEventJournal>();
        var intents = Substitute.For<IDurableSubscriptionIntentStore>();
        intents.ReadAsync("IFM", "GLBX.MDP3", default).Returns(new DurableSubscriptionSnapshot(1, "IFM", "GLBX.MDP3", 1,
            [new("IntrinsicTimeWorkflow:" + terminal.WorkflowId, 7, terminal.Id, new('c', 64),
                new("IntrinsicTimeWorkflow", terminal.WorkflowId.ToString(), "SelectedContracts"), DurableAuthorityStatus.Terminal, "CommittedTerminal", [])]));
        var market = Substitute.For<IMarketDataApi>();
        market.ReconcileCommittedSubscriptionsAsync(default).Returns(new DurableRealization(1, Guid.NewGuid(), true));
        var source = Substitute.For<ICommittedBusinessSubscriptionSource>();
        var fact = new DurableAuthorityMutation("IFM", "GLBX.MDP3", Guid.NewGuid(), Guid.NewGuid(), 0,
            "IntrinsicTimeWorkflow:" + terminal.WorkflowId, 7, terminal.Id,
            new("IntrinsicTimeWorkflow", terminal.WorkflowId.ToString(), "SelectedContracts"),
            DurableAuthorityStatus.Terminal, "CommittedTerminal", [], [], true);
        source.ReadCommittedAsync(terminal, BusinessSubscriptionSourceKind.IntrinsicTimeWorkflow, 7, 1, 99, default).Returns(fact);
        intents.ApplyAsync(fact, default).Returns(new DurableIntentResult(fact.OperationId, DurableIntentResultCode.Committed, 1, Guid.NewGuid()));
        using var subscriptions = new CommittedCompositionSubscriptionProjector(journal, source, intents,
            NullLogger<CommittedCompositionSubscriptionProjector>.Instance,
            new CompositionDiscoveryHandoff(journal, intents, restarted.Market, market));
        var projection = new ProjectionExecutionContext(nameof(CommittedCompositionSubscriptionProjector), 99, 1,
            new(nameof(CommittedCompositionSubscriptionProjector), 99, EventProjectorEffectKind.TargetProjection),
            Guid.NewGuid(), EventProjectionIdempotencyStrategy.NaturalKeyMutation, CancellationToken.None, 7);
        await subscriptions.ProjectCommittedAsync(terminal, projection);
        await journal.Received(1).CompleteHandoffAsync(99, default);
        await journal.DidNotReceiveWithAnyArgs().RejectAsync(default, default!, default!, default);
        await market.DidNotReceiveWithAnyArgs().CaptureCompositionAsync(default!, default!, default);

        var altered = preparation with { PreparedAtUtc = preparation.PreparedAtUtc.AddTicks(1) };
        altered = altered with { Digest = PricingSemanticHash.Compute(altered) };
        var conflicting = acceptance with { Evidence = CompositionPreparationAcceptance.Reference(altered),
            PreparedMarketPayload = MessagePackBinarySerializer.Shared.Serialize(altered) };
        await Assert.ThrowsAsync<InvalidDataException>(() => db.Transactions.ExecuteOnceAsync(async (transaction, token) =>
        {
            await CompositionPreparationPersistence.SaveAsync(transaction, conflicting, token);
            return true;
        }));
        Assert.Equal(preparation.Digest, (await db.Market.ReadAsync(preparation.Key, default))!.Digest);
    }
}
