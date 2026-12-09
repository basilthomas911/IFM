using System.Security.Cryptography;
using System.Text.Json;
using MessagePack;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.EventProjector;
using TomasAI.IFM.Application.EventSourcing;
using TomasAI.IFM.Domain.Trade.Shared.Futures.Position;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventProjector;
using TomasAI.IFM.Shared.EventSourcing;

namespace TomasAI.IFM.Application.Backtesting.UnitTests;

/// <summary>Original captured controlled-run bytes across event-log, outbox and
/// replay registry boundaries. No actors, database writes or native replay run.</summary>
public sealed class ReplayCanonicalOutboxIdentityTests
{
    static JsonDocument Fixture()=>JsonDocument.Parse(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,
        "Fixtures","Outbox","controlled-7805-position-source-v1.json")));
    static string Hash(FuturesPositionChangedEvent value)=>Convert.ToHexStringLower(SHA256.HashData(MessagePackSerializer.Serialize(value)));

    [Fact]
    public void Captured_canonical_source_survives_outbox_effects_and_identical_realtime_retry_is_accepted()
    {
        using var fixture=Fixture();var original=fixture.RootElement.GetProperty("Source");
        var source=EventLogMessagePackCodec.Shared.Deserialize<FuturesPositionChangedEvent>(
            original.GetProperty("EventLogId").GetInt64(),Convert.FromBase64String(original.GetProperty("PayloadBase64").GetString()!));
        var origin=JsonSerializer.Deserialize<MessageOrigin>(original.GetProperty("Origin").GetString()!)!;
        MessageOrigins.Restore(source,origin);var bytes=MessagePackSerializer.Serialize(source);
        var generation=new ReplayGeneration(origin.RunId!.Value,1);var clock=new ReplayTimeProvider(origin.OriginatedAtUtc,generation);
        Assert.Equal(origin.Generation,clock.WorkerGenerationId);
        var barrier=new ReplayCausalBarrier(generation);ReplayCausalBarrier.Work? root=null;
        // Locate the actual captured deterministic frame in a bounded replay
        // prefix, without modifying the original source origin to fit a fixture.
        for(var i=1;i<=10000;i++) { var candidate=barrier.BeginFrame(generation,i);
            if(candidate.FrameId==origin.ReplayFrameId) { root=candidate;break; }
            candidate.CompleteAfterDurableEffectsRegistered(); }
        Assert.NotNull(root);var registry=new ReplayCausalWorkRegistry(clock,barrier);registry.RequireFrames();
        var realtime=new ActorSubject(ActorType.Realtime,"FuturesTradePositionRealtime","StrategyPositionChanged",source.EntityId.Format());
        using(registry.EnterRoot(root!))
        {
            FuturesPositionChangedEvent Realtime()=>MessageOrigins.DerivePublication(source,source with { Subject=realtime },"Position.ChangedRealtime.v1");
            var first=Realtime();var firstHash=Hash(first);var firstWork=registry.PreparePublication(MessageOrigins.Get(first),realtime,firstHash);
            var processing=new EventProjectorEffectIdentity("FuturesPositionEventProjector",4484,EventProjectorEffectKind.ProcessingPublication);
            var completion=new EventProjectorEffectIdentity("FuturesPositionEventProjector",4484,EventProjectorEffectKind.CompletedPublication);
            var outbound=EventProjectorOutboxSerializer.Serialize(source,processing);
            var outboundRetry=EventProjectorOutboxSerializer.Serialize(source,processing);
            var next=EventProjectorOutboxSerializer.Serialize(source,completion);
            Assert.Equal(bytes,MessagePackSerializer.Serialize(source));Assert.Equal(origin,MessageOrigins.Get(source));
            Assert.Equal(outbound.EventPayload,outboundRetry.EventPayload);Assert.Equal(outbound.Origin,outboundRetry.Origin);
            Assert.NotEqual(origin.ReplayMessageId,outbound.Origin!.ReplayMessageId);
            Assert.NotEqual(outbound.Origin.ReplayMessageId,next.Origin!.ReplayMessageId);
            var decoded=EventProjectorOutboxSerializer.Deserialize(outbound.EventTypeName,outbound.EventPayload);
            Assert.Equal(source.Id,decoded.Id);Assert.Equal(4484,decoded.EventId);
            var retry=Realtime();Assert.Equal(firstHash,Hash(retry));
            Assert.Same(firstWork,registry.PreparePublication(MessageOrigins.Get(retry),realtime,Hash(retry)));
            // A genuinely changed payload is still rejected; the fix does not
            // weaken source/provenance checks to make the retry succeed.
            Assert.Throws<InvalidOperationException>(()=>registry.PreparePublication(MessageOrigins.Get(retry),realtime,
                Hash(retry with { Id=Guid.NewGuid() })));
        }
    }

    [Fact]
    public void Captured_legacy_outbox_payload_keeps_its_historical_uuid_and_original_source_stays_distinct()
    {
        using var fixture=Fixture();var legacy=fixture.RootElement.GetProperty("LegacyOutbox");
        var bytes=Convert.FromBase64String(legacy.GetProperty("OriginalPayloadBase64").GetString()!);
        var decoded=EventProjectorOutboxSerializer.Deserialize(legacy.GetProperty("EventType").GetString()!,bytes);
        Assert.Equal(Guid.Parse("126dc543-0024-d4a2-3996-e6e97c70db64"),decoded.Id);
        var source=fixture.RootElement.GetProperty("Source");
        var canonical=EventLogMessagePackCodec.Shared.Deserialize<FuturesPositionChangedEvent>(4484,
            Convert.FromBase64String(source.GetProperty("PayloadBase64").GetString()!));
        Assert.NotEqual(canonical.Id,decoded.Id);Assert.NotEqual(Guid.Empty,canonical.Id);
        Assert.Equal(4484,decoded.EventId);Assert.Equal(4484,canonical.EventId);
        // Stored bytes are decoded, not passed through today's fallback-ID
        // generation or normalized to the new canonical-source policy.
        Assert.Equal(bytes,Convert.FromBase64String(legacy.GetProperty("OriginalPayloadBase64").GetString()!));
    }
}
