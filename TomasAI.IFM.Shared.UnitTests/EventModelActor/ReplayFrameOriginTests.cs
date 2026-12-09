using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.Time;
using Xunit;

namespace TomasAI.IFM.Shared.UnitTests.EventModelActor;

public sealed class ReplayFrameOriginTests
{
    static readonly DateTimeOffset At = new(2026, 11, 4, 14, 30, 0, TimeSpan.Zero);

    [Fact]
    public void Replay_frame_roundtrips_in_durable_json_and_V3_without_changing_causation()
    {
        var origin = new MessageOrigin(At, "backtesting/test", Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        var bytes = Convert.FromBase64String(MessageOriginBinary.Serialize(origin));
        Assert.Equal("IMO", System.Text.Encoding.ASCII.GetString(bytes[..3])); Assert.Equal(3, bytes[3]);
        Assert.Equal(origin, MessageOriginBinary.Deserialize(Convert.ToBase64String(bytes)));
        Assert.Equal(origin, MessageOriginJson.Deserialize(MessageOriginJson.Serialize(origin)));
        Assert.NotEqual(origin.CausationId, origin.ReplayFrameId);
        var forwarded = MessageOrigins.Restore(new object(), origin);
        Assert.Equal(origin, MessageOrigins.Get(MessageOrigins.Copy(forwarded, new object())));
    }

    [Fact]
    public void Absent_frame_preserves_original_V2_and_json_shape_and_old_json_stays_readable()
    {
        var origin = new MessageOrigin(At, "system");
        Assert.Equal(2, Convert.FromBase64String(MessageOriginBinary.Serialize(origin))[3]);
        Assert.DoesNotContain("ReplayFrameId", MessageOriginJson.Serialize(origin)!);
        Assert.DoesNotContain("ReplayMessageId", MessageOriginJson.Serialize(origin)!);
        Assert.Null(MessageOriginBinary.Deserialize(MessageOriginBinary.Serialize(origin)).ReplayFrameId);
        Assert.Null(MessageOriginJson.Deserialize(MessageOriginJson.Serialize(origin))!.ReplayFrameId);
        // Independent wire vector: IMO v2, .NET UTC ticks, UTF-8 domain and no GUIDs.
        var bytes = new byte[21]; "IMO\u0002"u8.CopyTo(bytes);
        System.Buffers.Binary.BinaryPrimitives.WriteInt64LittleEndian(bytes.AsSpan(4), At.UtcTicks);
        bytes[12] = 6; "system"u8.CopyTo(bytes.AsSpan(15));
        Assert.Equal(Convert.ToBase64String(bytes), MessageOriginBinary.Serialize(origin));
    }

    [Fact]
    public void Replay_frame_requires_complete_scope_and_unknown_wire_bits_remain_rejected()
    {
        Assert.Throws<ArgumentException>(() => new MessageOrigin(At, "test", replayFrameId: Guid.NewGuid()));
        Assert.Throws<ArgumentException>(() => new MessageOrigin(At, "test", Guid.NewGuid(), Guid.NewGuid(), replayFrameId: Guid.Empty));
        var origin = new MessageOrigin(At, "test", Guid.NewGuid(), Guid.NewGuid(), replayFrameId: Guid.NewGuid(), replayMessageId: Guid.NewGuid());
        var bytes = Convert.FromBase64String(MessageOriginBinary.Serialize(origin));
        bytes[14] |= 32;
        Assert.Throws<InvalidDataException>(() => MessageOriginBinary.Deserialize(Convert.ToBase64String(bytes)));
        bytes[14] &= unchecked((byte)~32); bytes[3] = 2;
        Assert.Throws<InvalidDataException>(() => MessageOriginBinary.Deserialize(Convert.ToBase64String(bytes)));
    }

    [Fact]
    public void Captured_frame_survives_retry_and_cannot_change_run_generation_or_creation_time()
    {
        var clock = new FrameClock();
        var message = new object();
        var origin = MessageOrigins.Capture(message, clock, causationId: Guid.NewGuid());
        var frame = clock.ReplayFrameId;
        clock.Frame = Guid.NewGuid();
        Assert.Same(origin, MessageOrigins.Capture(message, clock));
        Assert.Equal(frame, origin.ReplayFrameId);
        Assert.Throws<InvalidOperationException>(() => MessageOrigins.Capture(new object(), clock, runId: Guid.NewGuid()));
        var derived = MessageOrigins.Capture(new object(), clock);
        Assert.Equal(clock.Frame, derived.ReplayFrameId);
        Assert.NotNull(origin.ReplayMessageId); Assert.NotEqual(origin.ReplayMessageId, derived.ReplayMessageId);
    }

    sealed class FrameClock : TimeProvider, IMessageFrameClockIdentity
    {
        public string ClockDomainId => "backtesting/test";
        public Guid? RunId { get; } = Guid.NewGuid();
        public Guid? Generation { get; } = Guid.NewGuid();
        public Guid Frame = Guid.NewGuid();
        public Guid? ReplayFrameId => Frame;
        public IDisposable EnterReplayFrame(Guid runId, Guid generation, Guid frameId) => throw new NotSupportedException();
        public override DateTimeOffset GetUtcNow() => At;
    }
}
