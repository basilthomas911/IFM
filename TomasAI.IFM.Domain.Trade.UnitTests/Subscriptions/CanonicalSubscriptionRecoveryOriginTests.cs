using MessagePack;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Execution;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Execution;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.Time;

namespace TomasAI.IFM.Domain.Trade.UnitTests.Subscriptions;

public sealed class CanonicalSubscriptionRecoveryOriginTests
{
    sealed class Clock : TimeProvider,IMessageFrameClockIdentity
    {
        public Guid? RunId { get; }=Guid.NewGuid();public Guid? Generation { get; }=Guid.NewGuid();
        public Guid? ReplayFrameId { get; set; }=Guid.NewGuid();public string ClockDomainId=>"backtesting/canonical-origin-test";
        public override DateTimeOffset GetUtcNow()=>new(2026,11,4,14,35,0,TimeSpan.Zero);
        public IDisposable EnterReplayFrame(Guid runId,Guid generation,Guid frameId)=>throw new NotSupportedException();
    }
    static WorkflowSubscriptionOwnershipTransferredEvent Source(Clock clock,Guid? frame=null,Guid? run=null,Guid? generation=null)
    {
        var source=new WorkflowSubscriptionOwnershipTransferredEvent { Id=Guid.NewGuid() };
        MessageOrigins.Restore(source,new(clock.GetUtcNow().AddMinutes(-2),clock.ClockDomainId,
            run??clock.RunId,generation??clock.Generation,null,frame??clock.ReplayFrameId,Guid.NewGuid()));
        return source;
    }
    static TransferWorkflowSubscriptionOwnershipCommand Command()=>new() { CommandId=Guid.NewGuid(),
        Proof=new() { AuthorizationEventLogId=701,AuthorizationEventId=Guid.NewGuid(),CanonicalEventLogId=911,
            CanonicalEventId=Guid.NewGuid(),PositionId=Guid.NewGuid(),PositionRouteGeneration=37,PositionSequence=901 } };

    [Fact]
    public void Same_frame_child_has_distinct_stable_replay_identity_and_preserves_body()
    {
        var clock=new Clock();var source=Source(clock);var command=Command();var bytes=MessagePackSerializer.Serialize(command);
        CanonicalSubscriptionOwnershipBridge.Publication(clock,source,command,"test-transfer","fixed-owner");
        var origin=MessageOrigins.Get(command)!;
        Assert.Equal(clock.ReplayFrameId,origin.ReplayFrameId);Assert.Equal(clock.RunId,origin.RunId);
        Assert.NotEqual(MessageOrigins.Get(source)!.ReplayMessageId,origin.ReplayMessageId);
        var retry=command with { };
        CanonicalSubscriptionOwnershipBridge.Publication(clock,source,retry,"test-transfer","fixed-owner");
        Assert.Equal(origin.ReplayMessageId,MessageOrigins.Get(retry)!.ReplayMessageId);
        Assert.Equal(bytes,MessagePackSerializer.Serialize(command));
    }

    [Fact]
    public void Delayed_same_run_recovery_uses_current_admitted_frame_without_restoring_old_creation_origin()
    {
        var clock=new Clock();var oldFrame=Guid.NewGuid();var source=Source(clock,oldFrame);var original=MessageOrigins.Get(source)!;
        var command=Command();var bytes=MessagePackSerializer.Serialize(command);
        CanonicalSubscriptionOwnershipBridge.Publication(clock,source,command,"test-transfer","fixed-owner");
        var origin=MessageOrigins.Get(command)!;
        Assert.Equal(clock.GetUtcNow(),origin.OriginatedAtUtc);Assert.Equal(clock.ReplayFrameId,origin.ReplayFrameId);
        Assert.NotEqual(oldFrame,origin.ReplayFrameId);Assert.Equal(original.ReplayMessageId,origin.CausationId);
        Assert.Equal(clock.RunId,origin.RunId);Assert.Equal(clock.Generation,origin.Generation);
        Assert.Equal(bytes,MessagePackSerializer.Serialize(command));Assert.Equal(original,MessageOrigins.Get(source));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Foreign_run_or_generation_cannot_be_rebound(bool foreignRun)
    {
        var clock=new Clock();var source=Source(clock,Guid.NewGuid(),foreignRun?Guid.NewGuid():null,foreignRun?null:Guid.NewGuid());
        var command=Command();var bytes=MessagePackSerializer.Serialize(command);
        Assert.Throws<InvalidDataException>(()=>CanonicalSubscriptionOwnershipBridge.Publication(clock,source,command,"test-transfer","owner"));
        Assert.Null(MessageOrigins.Get(command));Assert.Equal(bytes,MessagePackSerializer.Serialize(command));
    }
}
