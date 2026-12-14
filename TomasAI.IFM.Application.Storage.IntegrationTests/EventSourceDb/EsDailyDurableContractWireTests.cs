using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using MessagePack;
using TomasAI.IFM.Application.EventSourcing;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Framework.Messaging.Nats;
using TomasAI.IFM.Shared.EventProjector;
using TomasAI.IFM.Shared.EventSourcing;
using Xunit;

namespace TomasAI.IFM.Application.Storage.IntegrationTests.EventSourceDb;

public sealed class EsDailyDurableContractWireTests
{
    [Theory]
    [InlineData(typeof(EsDailySessionStateSnapshottedEvent), 10)]
    [InlineData(typeof(EsDailyFramesObservedEvent), 14)]
    public void Existing_numbered_payload_has_no_new_wire_slots_and_restores_required_metadata(Type type, int slots)
    {
        var source = (IEvent)Activator.CreateInstance(type)!;
        type.GetProperty(nameof(IEvent.Id))!.SetValue(source, Guid.NewGuid());
        type.GetProperty(nameof(IEvent.CommandId))!.SetValue(source, Guid.NewGuid());
        var actual = (MessagePackSerializerOptions)typeof(NatsJSDurableReplayQueue)
            .GetField("MessagePackOptions", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;
        var standard = MessagePackSerializerOptions.Standard.WithCompression(MessagePackCompression.None);
        var plain = MessagePackSerializer.Serialize(type, source, standard);
        var reader = new MessagePackReader(plain);
        Assert.Equal(slots, reader.ReadArrayHeader());
        Assert.Equal(plain, MessagePackSerializer.Serialize(type, source, actual.WithCompression(MessagePackCompression.None)));
        var roundtrip = (IEvent)MessagePackSerializer.Deserialize(type, MessagePackSerializer.Serialize(type, source, actual), actual)!;
        Assert.Equal(source.Id, roundtrip.Id);
        Assert.Equal(source.CommandId, roundtrip.CommandId);
        var required = Assert.IsAssignableFrom<IRequireDurableProjection>(roundtrip);
        Assert.True(required.RequiresDurableProjection);
        Assert.Equal(new("EsDailyStrategySessionCommandActor", "EsDailySessionEventProjector", EventProjectorStageType.ApplyProjection), required.RequiredProjection);
        Assert.Equal(plain, MessagePackSerializer.Serialize(type, roundtrip, standard));
    }

    [Fact]
    public void History_completion_is_not_silently_added_to_the_required_source_contract()
        => Assert.False(typeof(IRequireDurableProjection).IsAssignableFrom(typeof(EsDailySessionHistoryCompletedEvent)));

    [Fact]
    public void Current_recovery_state_is_not_dropped_to_match_a_historical_array_shape()
    {
        var recovery = new EsDailyInputRecovery(1, 100, 200, 300, 400, true);
        var source = new EsDailySessionStateSnapshottedEvent
        {
            Id = Guid.NewGuid(), CommandId = Guid.NewGuid(),
            Definition = new() { InputRecovery = recovery }
        };
        var codec = new EventLogMessagePackCodec(compressed: false);
        var payload = codec.Serialize(source);
        var restored = codec.Deserialize<EsDailySessionStateSnapshottedEvent>(0, payload);
        Assert.Equal(recovery, restored.Definition.InputRecovery);
        Assert.Equal(payload, codec.Serialize(restored));
    }

    [Fact]
    public void Actual_frozen_v10_event_log_payloads_remain_byte_identical_with_new_required_metadata()
    {
        using var fixture = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,
            "Fixtures", "es-session-v10-original-wire-v1.json")));
        // These exact retained originals were written without compression.
        var codec = new EventLogMessagePackCodec(compressed: false);
        foreach (var row in fixture.RootElement.GetProperty("Sources").EnumerateArray())
        {
            var payload = Convert.FromBase64String(row.GetProperty("PayloadBase64").GetString()!);
            Assert.Equal(row.GetProperty("PayloadSha256").GetString(), Convert.ToHexStringLower(SHA256.HashData(payload)));
            // Original event-log bodies carry EventId=0. Restore that same value here;
            // authoritative storage-id restoration is independently covered by owning reader tests.
            var source = codec.Deserialize(row.GetProperty("EventTypeName").GetString()!, 0, payload);
            Assert.True(Assert.IsAssignableFrom<IRequireDurableProjection>(source).RequiresDurableProjection);
            Assert.Equal(payload, codec.Serialize(source));
        }
    }
}
