using System.Security.Cryptography;
using System.Text;
using MessagePack;
using MessagePack.Resolvers;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.EventProjector;
using TomasAI.IFM.Application.EventProjector.Contracts;
using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventProjector;
using TomasAI.IFM.Shared.EventProjector.ReadModels;
using TomasAI.IFM.Shared.EventSourcing;

namespace TomasAI.IFM.Application.Backtesting.UnitTests;

public sealed class ReplayImmutableOutboxSerializerTests
{
    public sealed record SlottedFact : DomainEvent, IMessageOriginOwner
    {
        [IgnoreMember] MessageOriginSlot slot;
        [IgnoreMember] public ref MessageOriginSlot MessageOriginSlot => ref slot;
    }
    static readonly MessagePackSerializerOptions Codec = MessagePackSerializerOptions.Standard
        .WithResolver(ContractlessStandardResolver.Instance).WithCompression(MessagePackCompression.Lz4BlockArray);
    static DomainEvent Source(Guid id) => new() { Id=id,EventId=4484,CommandId=Guid.NewGuid(),
        Subject=new(ActorType.Notify,"ImmutableSource","Changed","ES"),EntityId="ES",
        ReceivedOn=new(2026,11,4,14,33,0,DateTimeKind.Utc) };
    static byte[] Bytes(DomainEvent source)=>MessagePackSerializer.Serialize(source,Codec);
    static DomainEvent Read(EventProjectorOutboxMessage value)=>MessagePackSerializer.Deserialize<DomainEvent>(value.EventPayload,Codec);

    [Fact]
    public void NonemptyCanonicalIdentityAndNullMetadataAreNeverChangedByAnyOutboxEffect()
    {
        var source=Source(Guid.NewGuid());var before=Bytes(source);
        var origin=new MessageOrigin(new(2026,11,4,14,33,0,TimeSpan.Zero),"captured/replay",Guid.NewGuid(),Guid.NewGuid(),null,Guid.NewGuid(),Guid.NewGuid());
        MessageOrigins.Restore(source,origin);
        var first=EventProjectorOutboxSerializer.Serialize(source,new("Immutable",4484,EventProjectorEffectKind.ProcessingPublication));
        var retry=EventProjectorOutboxSerializer.Serialize(source,new("Immutable",4484,EventProjectorEffectKind.ProcessingPublication));
        var other=EventProjectorOutboxSerializer.Serialize(source,new("Immutable",4484,EventProjectorEffectKind.CompletedPublication));
        Assert.Equal(before,Bytes(source));Assert.Null(source.AggregateId);Assert.Null(source.EventSource);
        Assert.Equal(origin,MessageOrigins.Get(source));Assert.Equal(source.Id,Read(first).Id);
        Assert.Equal(before,first.EventPayload);Assert.Equal(first.EventPayload,retry.EventPayload);
        Assert.Equal(first.Origin,retry.Origin);Assert.NotEqual(first.Origin!.ReplayMessageId,other.Origin!.ReplayMessageId);
        Assert.NotEqual(origin.ReplayMessageId,first.Origin.ReplayMessageId);
        Assert.Equal(origin.ReplayMessageId,first.Origin.CausationId);
    }

    [Fact]
    public void EmptyLegacyIdentityGetsItsOldDeterministicOutboundIdentityOnAnIsolatedCopyOnly()
    {
        var source=Source(Guid.Empty);var before=Bytes(source);var identity=new EventProjectorEffectIdentity("Legacy",4484,EventProjectorEffectKind.ProcessingPublication);
        var expected=new Guid(SHA256.HashData(Encoding.UTF8.GetBytes(identity.MessageId)).AsSpan(0,16));
        var first=EventProjectorOutboxSerializer.Serialize(source,identity);
        var retry=EventProjectorOutboxSerializer.Serialize(source,identity);
        Assert.Equal(Guid.Empty,source.Id);Assert.Equal(before,Bytes(source));Assert.Null(MessageOrigins.Get(source));
        Assert.Null(first.Origin);Assert.Equal(expected,Read(first).Id);Assert.Equal(first.EventPayload,retry.EventPayload);
        Assert.Equal(Bytes(source with {Id=expected}),first.EventPayload);
        var other=EventProjectorOutboxSerializer.Serialize(source,new("Legacy",4484,EventProjectorEffectKind.CompletedPublication));
        Assert.NotEqual(expected,Read(other).Id);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ExplicitUnknownAndNormalNonReplayProvenanceRemainUnchanged(bool unknown)
    {
        var source=Source(Guid.NewGuid());MessageOrigin? origin=unknown?null:new(new(2026,11,4,14,33,0,TimeSpan.Zero),"development");
        MessageOrigins.Restore(source,origin);
        var result=EventProjectorOutboxSerializer.Serialize(source,new("Normal",4484,EventProjectorEffectKind.ProcessingPublication));
        Assert.Equal(origin,result.Origin);Assert.Equal(origin,MessageOrigins.Get(source));Assert.Equal(source.Id,Read(result).Id);
    }

    [Fact]
    public void CloneOriginSlotCannotReplaceItsCanonicalSourcesAssociation()
    {
        var source=new SlottedFact {Id=Guid.NewGuid(),Subject=new(ActorType.Notify,"Slot","Changed","ES")};
        var origin=new MessageOrigin(new(2026,11,4,14,33,0,TimeSpan.Zero),"slotted/replay",Guid.NewGuid(),Guid.NewGuid(),null,Guid.NewGuid(),Guid.NewGuid());
        MessageOrigins.Restore(source,origin);
        var result=EventProjectorOutboxSerializer.Serialize(source,new("Slots",4484,EventProjectorEffectKind.ProcessingPublication));
        Assert.Equal(origin,MessageOrigins.Get(source));Assert.NotEqual(origin.ReplayMessageId,result.Origin!.ReplayMessageId);
        Assert.Equal(origin.ReplayMessageId,result.Origin.CausationId);
    }

    [Fact]
    public async Task ActualProcessingOutboxEngineLeavesTheCommittedFactIntactBeforeTargetSourceVerification()
    {
        var clock=new ReplayTimeProvider(new(2026,11,4,14,33,0,TimeSpan.Zero),new(Guid.NewGuid(),1));
        var barrier=new ReplayCausalBarrier(clock.Identity);var registry=new ReplayCausalWorkRegistry(clock,barrier);registry.RequireFrames();
        var root=barrier.BeginFrame(clock.Identity,1);var store=Substitute.For<IEventSourceActorDbContext>();
        var now=new DateTime(2026,11,4,14,33,0,DateTimeKind.Utc);
        var state=new EventProjectorExecutionStateReadModel(4484,"Actor","ImmutableEngine",false,1,
            EventProjectorOutcomeType.Processing,EventProjectorStageType.PublishProcessingEvent,"",now,now,
            1,nameof(DomainEvent),0,Guid.NewGuid(),now.AddMinutes(1),0,null,null,"",EventProjectorStageType.None,now,StreamVersion:1);
        store.GetEventProjectorExecutionStateAsync(Arg.Any<EventProjectorIdentity>(),Arg.Any<CancellationToken>()).Returns(state);
        store.TryClaimEventProjectorExecutionAsync(Arg.Any<EventProjectorLease>(),Arg.Any<CancellationToken>()).Returns(state);
        EventProjectorOutboxMessage? staged=null;
        store.TryTransitionEventProjectorExecutionWithOutboxAsync(Arg.Any<EventProjectorStateTransition>(),Arg.Any<EventProjectorOutboxMessage>(),Arg.Any<DateTime>(),Arg.Any<CancellationToken>())
            .Returns(call=>{staged=call.Arg<EventProjectorOutboxMessage>();return state with {Stage=EventProjectorStageType.ApplyProjection,Revision=1};});
        store.TryTerminalizeEventProjectorExecutionAsync(Arg.Any<EventProjectorStateTransition>(),Arg.Any<DateTime>(),Arg.Any<CancellationToken>())
            .Returns(state with {Stage=EventProjectorStageType.Completed,Outcome=EventProjectorOutcomeType.Completed,Revision=2});
        var engine=new EventProjectorExecutionEngine(store,new(){FencedExecutionEnabled=true,TransactionalOutboxEnabled=true},"Actor","ImmutableEngine",
            (_,_)=>throw new InvalidOperationException("Durable outbox owns publication."),()=>{},NullLogger.Instance,clock,registry);
        using(registry.EnterRoot(root))
        {
            var source=Source(Guid.NewGuid());MessageOrigins.ForPublication(source,clock);var original=Bytes(source);var id=source.Id;
            var applied=0;
            var descriptor=new EventProjectionDescriptor(typeof(DomainEvent),EventProjectionIdempotencyStrategy.NaturalKeyMutation,
                (value,_)=>{Assert.Equal(id,value.Id);Assert.Equal(original,Bytes((DomainEvent)value));applied++;return ValueTask.FromResult(new EventProjectionApplyResult(EventProjectionApplyOutcome.Applied));},
                _=>null,(_,_)=>null,publishTerminalEvent:false);
            await engine.ExecuteAsync(source,descriptor);
            Assert.Equal(1,applied);Assert.NotNull(staged);Assert.Equal(id,Read(staged!).Id);Assert.Equal(original,Bytes(source));
        }
        root.CompleteAfterDurableEffectsRegistered();
        Assert.Equal(1,barrier.OutstandingCount); // Staged outbox still genuinely needs dispatch/ACK.
    }
}
