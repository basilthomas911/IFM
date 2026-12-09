using NSubstitute;
using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Application.MarketData.Pricing;
using TomasAI.IFM.Application.MarketData.Subscriptions.Persistence;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Events;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Execution;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Model;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Execution;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.OrderComposer.Model;
using TomasAI.IFM.Domain.Trade.UnitTests.Strategy.Workflow.IntrinsicTime;
using TomasAI.IFM.Shared.EventSourcing;
using TomasAI.IFM.Shared.EventSourcing.ViewModels;

namespace TomasAI.IFM.Domain.Trade.UnitTests.Subscriptions;

/// <summary>Mapper/transition qualification with a mocked owning authentication
/// boundary; not a replacement for committed-evidence authentication tests.</summary>
public sealed class CanonicalSubscriptionSettlementFenceTests
{
    sealed class Fixture
    {
        public readonly ICanonicalSubscriptionOwnershipVerifier Verifier=Substitute.For<ICanonicalSubscriptionOwnershipVerifier>();
        public readonly IDurableSubscriptionIntentStore Store=Substitute.For<IDurableSubscriptionIntentStore>();
        public readonly WorkflowStrategyStateUpdatedEvent Later;
        public readonly WorkflowSubscriptionOwnershipTransferredEvent Marker;
        public readonly EventLogReadModel MarkerRow;
        public readonly CommittedCompositionSubscriptionSource Source;
        public Fixture()
        {
            var source=IntrinsicTimeStrategyWorkflowCommandStateTests.CreateStartedSnapshotForQualification();
            Later=source with { Id=Guid.NewGuid(),WorkflowRevision=8,State=source.State with { WorkflowRevision=8,
                Status=WorkflowStrategyMachineStatus.Completed,Outcome=StrategyWorkflowOutcome.Completed,
                CompositionContracts=new(new('a',64),["ES20261218"]) } };
            Marker=new() { Id=Guid.NewGuid(),WorkflowId=Later.WorkflowId,EntityId=Later.EntityId,Proof=new() };
            MarkerRow=new(7001,Marker.EventName,Marker.GetType().AssemblyQualifiedName!,800,
                EventLogMessagePackCodec.Shared.Serialize(Marker),Guid.NewGuid(),"2026-11-04T14:33:00Z",41);
            Store.ReadAsync("IFM","GLBX.MDP3",Arg.Any<CancellationToken>()).Returns(new DurableSubscriptionSnapshot(1,"IFM","GLBX.MDP3",0,[]));
            Verifier.ReadWorkflowMarkerAsync(Later.EntityId,Later.WorkflowId,Arg.Any<CancellationToken>()).Returns(MarkerRow);
            Verifier.VerifyAsync(Marker.Proof,true,Arg.Any<CancellationToken>()).Returns(Later);
            Source=new(Substitute.For<IEventSourceActorDbContext>(),Substitute.For<ICommittedBusinessEventJournal>(),Store,
                Substitute.For<ICompositionRoutePlanStore>(),canonical:Verifier);
        }
        public Task<DurableAuthorityMutation?> Read(WorkflowStrategyStateUpdatedEvent? source=null,long version=42,long log=900)
            =>Source.ReadCommittedAsync(source??Later,BusinessSubscriptionSourceKind.IntrinsicTimeWorkflow,version,7001,log,default);
    }

    [Fact]
    public async Task Later_settlement_uses_its_real_stream_version_without_reviving_unknown_and_old_retry_stays_stale()
    {
        var f=new Fixture();var fact=(await f.Read())!;
        Assert.Equal(DurableAuthorityStatus.Terminal,fact.Status);Assert.Equal(42,fact.SourceVersion);Assert.Equal(f.Later.Id,fact.SourceEventId);
        Assert.NotEqual(f.Marker.Id,fact.SourceEventId);Assert.Empty(fact.Adds);
        var plan=DurableSubscriptionCommand.Prepare(fact);
        var empty=new DurableSubscriptionSnapshot(1,"IFM","GLBX.MDP3",0,[]);
        Assert.Equal(DurableIntentResultCode.Committed,DurableSubscriptionTransition.Apply(empty,plan.Input,plan.FactDigest,out var current));
        var oldEvent=f.Later with { Id=Guid.NewGuid(),WorkflowRevision=7,State=f.Later.State with { WorkflowRevision=7 } };
        var old=(await f.Read(oldEvent,version:40,log:799))!;Assert.Equal(DurableAuthorityStatus.Unknown,old.Status);
        var prior=DurableSubscriptionCommand.Prepare(old);
        Assert.Equal(DurableIntentResultCode.StaleAuthority,DurableSubscriptionTransition.Apply(current,prior.Input,prior.FactDigest,out var unchanged));
        Assert.Same(current,unchanged);Assert.Equal(DurableAuthorityStatus.Terminal,unchanged.Authorities.Single().Status);
    }

    [Fact]
    public async Task Missing_or_not_yet_committed_marker_does_not_infer_terminal_from_completion()
    {
        var f=new Fixture();Assert.Equal(DurableAuthorityStatus.Unknown,(await f.Read(log:800))!.Status);
        f.Verifier.ReadWorkflowMarkerAsync(f.Later.EntityId,f.Later.WorkflowId,Arg.Any<CancellationToken>()).Returns((EventLogReadModel?)null);
        Assert.Equal(DurableAuthorityStatus.Unknown,(await f.Read())!.Status);
    }

    [Fact]
    public async Task Changed_contracts_or_authorized_owner_cannot_use_an_earlier_marker()
    {
        var f=new Fixture();
        await Assert.ThrowsAsync<InvalidDataException>(()=>f.Read(f.Later with { State=f.Later.State with { CompositionContracts=new(new('a',64),["NQ20261218"]) } }));
        f.Verifier.VerifyAsync(f.Marker.Proof,true,Arg.Any<CancellationToken>()).Returns(f.Later with { WorkflowId=new(Guid.NewGuid()) });
        await Assert.ThrowsAsync<InvalidDataException>(()=>f.Read());
    }
}
