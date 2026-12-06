using MessagePack;
using TomasAI.IFM.Domain.Trade.Shared;
using TomasAI.IFM.Tests.Support;
using TomasAI.IFM.Domain.Trade.Persistence.Realtime;
using Xunit;

namespace TomasAI.IFM.Domain.Trade.UnitTests.Strategy.Workflow.IntrinsicTime.Morning;

public sealed class EsMorningWireCompatibilityTests
{
    [Fact]
    public void Historical_daily_arm_keeps_exact_original_twelve_field_bytes_and_hash_inputs()
    {
        var entry = DailyAtrFuturesScenario.Arm;
        var originalBytes = MessagePackSerializer.Serialize(OriginalDailyEntry.From(entry));
        Assert.Equal(originalBytes, MessagePackSerializer.Serialize(entry));
        Assert.Equal(TomasAI.IFM.Application.Serialization.MessagePackBinarySerializer.SerializeHistoricalContent(OriginalDailyEntry.From(entry)),
            TomasAI.IFM.Application.Serialization.MessagePackBinarySerializer.SerializeHistoricalContent(entry));
        Assert.Equal(entry, MessagePackSerializer.Deserialize<DailyFuturesEntryState>(originalBytes));
        var morning = entry with { Morning = new() { DetectorStreamId = "new-stream" } };
        var restored = MessagePackSerializer.Deserialize<DailyFuturesEntryState>(MessagePackSerializer.Serialize(morning));
        Assert.Equal("new-stream", restored.Morning!.DetectorStreamId);
    }

    [Fact]
    public void Historical_position_keeps_exact_original_twenty_eight_field_bytes_and_replay_hash_inputs()
    {
        var p = DailyAtrFuturesScenario.Position();
        var originalBytes = MessagePackSerializer.Serialize(OriginalPosition.From(p));
        Assert.Equal(originalBytes, MessagePackSerializer.Serialize(p));
        Assert.Equal(TomasAI.IFM.Application.Serialization.MessagePackBinarySerializer.SerializeHistoricalContent(OriginalPosition.From(p)),
            TomasAI.IFM.Application.Serialization.MessagePackBinarySerializer.SerializeHistoricalContent(p));
        var restored = MessagePackSerializer.Deserialize<StrategyPositionSnapshot>(originalBytes);
        Assert.Equal(originalBytes, MessagePackSerializer.Serialize(restored));
        Assert.Null(restored.MorningMonitoring);
        var morning = p with { MorningMonitoring = new() { PolicyId = "new-policy" } };
        Assert.Equal("new-policy", MessagePackSerializer.Deserialize<StrategyPositionSnapshot>(MessagePackSerializer.Serialize(morning)).MorningMonitoring!.PolicyId);
    }

    [Fact]
    public async Task Original_position_intent_reopens_with_identical_hash_and_frozen_request()
    {
        var root = Path.Combine(Path.GetTempPath(), "ifm-morning-wire-intent-" + Guid.NewGuid().ToString("N"));
        var position = DailyAtrFuturesScenario.Position();var key = Guid.NewGuid();
        var oldBytes = MessagePackSerializer.Serialize(OriginalPosition.From(position));
        var oldHash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(oldBytes));
        try
        {
            await using (var original = new PositionRealtimeIntents(root))
                await original.CaptureAsync(key, oldHash, () => new() { Kind = PositionIntentKind.FuturesPlan,
                    PositionId = position.Id, RouteGeneration = position.RouteGeneration, PositionSequence = position.PositionSequence, Request = oldBytes });
            await using var restarted = new PositionRealtimeIntents(root);
            var decoded = MessagePackSerializer.Deserialize<StrategyPositionSnapshot>(oldBytes);
            var receipt = await restarted.FindAsync(key, PositionRealtimeIntents.Hash(decoded));
            Assert.NotNull(receipt);Assert.Equal(oldBytes, receipt.Request);
        }
        finally { Directory.Delete(root, true); }
    }
}
