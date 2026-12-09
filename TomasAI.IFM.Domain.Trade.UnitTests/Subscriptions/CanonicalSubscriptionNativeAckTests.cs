using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using TomasAI.IFM.Application.MarketData.Contracts;
using TomasAI.IFM.Application.MarketData.Pricing;
using TomasAI.IFM.Application.MarketData.Subscriptions;
using TomasAI.IFM.Application.MarketData.Subscriptions.Persistence;
using TomasAI.IFM.Domain.Trade.Shared.Futures.Position;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Execution;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Execution;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.OrderComposer.Model;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.OrderComposer.Realtime;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.EventProjector;
using TomasAI.IFM.Shared.EventSourcing;
using TomasAI.IFM.Shared.EventSourcing.ViewModels;

namespace TomasAI.IFM.Domain.Trade.UnitTests.Subscriptions;

/// <summary>Owning adapter boundary mocks only; not an actual native acknowledgement proof.</summary>
public sealed class CanonicalSubscriptionNativeAckTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Canonical_position_or_order_marker_reconciles_even_without_pending_workflow(bool marker)
    {
        var journal=Substitute.For<ICommittedBusinessEventJournal>();var store=Substitute.For<IDurableSubscriptionIntentStore>();
        var source=Substitute.For<ICommittedBusinessSubscriptionSource>();var market=Substitute.For<IMarketDataApi>();
        journal.ReadPendingHandoffsAsync(Arg.Any<CancellationToken>()).Returns(Array.Empty<EventLogReadModel>());
        var discovery=new CompositionDiscoveryHandoff(journal,store,Substitute.For<ICompositionPreparationStore>(),market);
        IEvent item=marker?new OrderSubscriptionOwnershipTransferredEvent { Id=Guid.NewGuid() }:new FuturesPositionChangedEvent { Id=Guid.NewGuid() };
        var fact=new DurableAuthorityMutation("IFM","GLBX.MDP3",Guid.NewGuid(),Guid.NewGuid(),0,"test-owner",1,item.Id,
            new("TradePosition","test","SelectedContracts"),DurableAuthorityStatus.Terminal,"CommittedTerminal",[],[],true);
        source.ReadCommittedAsync(item,Arg.Any<BusinessSubscriptionSourceKind>(),Arg.Any<long>(),Arg.Any<long>(),Arg.Any<long>(),Arg.Any<CancellationToken>()).Returns(fact);
        store.ApplyAsync(fact,Arg.Any<CancellationToken>()).Returns(new DurableIntentResult(fact.OperationId,DurableIntentResultCode.Committed,1,Guid.NewGuid()));
        market.ReconcileCommittedSubscriptionsAsync(Arg.Any<CancellationToken>()).Returns(new DurableRealization(1,Guid.NewGuid(),false));
        using var projector=new CommittedCompositionSubscriptionProjector(journal,source,store,NullLogger<CommittedCompositionSubscriptionProjector>.Instance,discovery);
        var context=new ProjectionExecutionContext("test",11,7,new("test",11,EventProjectorEffectKind.TargetProjection),Guid.NewGuid(),EventProjectionIdempotencyStrategy.NaturalKeyMutation,default,1);
        await projector.ProjectCommittedAsync(item,context);
        await market.Received(1).ReconcileCommittedSubscriptionsAsync(Arg.Any<CancellationToken>());
        await store.DidNotReceive().AcknowledgeOutboxAsync(Arg.Any<string>(),Arg.Any<string>(),Arg.Any<Guid>(),Arg.Any<CancellationToken>());
        market.ReconcileCommittedSubscriptionsAsync(Arg.Any<CancellationToken>()).Returns(_=>Task.FromException<DurableRealization?>(new IOException("adapter read failed")));
        await Assert.ThrowsAsync<IOException>(()=>projector.ProjectCommittedAsync(item,context));
    }

    [Fact]
    public async Task Joined_recovery_retries_outbox_with_empty_workflow_journal_and_does_not_fabricate_ack()
    {
        var journal=Substitute.For<ICommittedBusinessEventJournal>();var store=Substitute.For<IDurableSubscriptionIntentStore>();
        var market=Substitute.For<IMarketDataApi>();journal.ReadPendingHandoffsAsync(Arg.Any<CancellationToken>()).Returns(Array.Empty<EventLogReadModel>());
        store.ReadAsync("IFM","GLBX.MDP3",Arg.Any<CancellationToken>()).Returns(new DurableSubscriptionSnapshot(1,"IFM","GLBX.MDP3",1,[]));
        store.ReadPendingOutboxAsync("IFM","GLBX.MDP3",1,Arg.Any<CancellationToken>()).Returns(new[] { new DurableSubscriptionOutboxItem(Guid.NewGuid(),Guid.NewGuid(),Guid.NewGuid(),1,"source",1,DurableAuthorityStatus.Terminal,"done",DateTimeOffset.UnixEpoch) });
        var falseReceipt=new DurableRealization(1,Guid.NewGuid(),false);var trueReceipt=falseReceipt with { AllRoutesReady=true };
        market.ReconcileCommittedSubscriptionsAsync(Arg.Any<CancellationToken>()).Returns(falseReceipt,trueReceipt);
        var discovery=new CompositionDiscoveryHandoff(journal,store,Substitute.For<ICompositionPreparationStore>(),market);
        var bridge=new CanonicalSubscriptionOwnershipBridge(null!,Substitute.For<ICommittedCompositionSubscriptionProjector>(),store,
            Substitute.For<IActorSupervisor>(),TimeProvider.System,journal,null!,null!,discovery);
        await bridge.RecoverPendingAsync(default);await bridge.RecoverPendingAsync(default);
        await market.Received(2).ReconcileCommittedSubscriptionsAsync(Arg.Any<CancellationToken>());
        await store.DidNotReceive().AcknowledgeOutboxAsync(Arg.Any<string>(),Arg.Any<string>(),Arg.Any<Guid>(),Arg.Any<CancellationToken>());
        market.ReconcileCommittedSubscriptionsAsync(Arg.Any<CancellationToken>()).Returns(_=>Task.FromException<DurableRealization?>(new IOException("retry failed")));
        await Assert.ThrowsAsync<IOException>(()=>bridge.RecoverPendingAsync(default));
    }
}
