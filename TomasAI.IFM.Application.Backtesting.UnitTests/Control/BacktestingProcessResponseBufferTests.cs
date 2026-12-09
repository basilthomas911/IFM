using System.Buffers;
using System.Text;
using System.Text.Json;
using TomasAI.IFM.Application.Backtesting.Control;

namespace TomasAI.IFM.Application.Backtesting.UnitTests.Control;

public sealed class BacktestingProcessResponseBufferTests
{
    static Task<byte[]> Read(Stream source, byte[] scratch, ArrayBufferWriter<byte> output, CancellationToken token = default)
        => BacktestingFileReplayProcess.ReadResponseAsync(source, token, scratch, output);

    [Fact]
    public async Task FragmentedRepliesReuseScratchButPriorOwnedReplyAndDocumentRemainUnchanged()
    {
        var scratch = new byte[16]; var output = new ArrayBufferWriter<byte>();
        using var first = new Fragments(Encoding.UTF8.GetBytes("{\"Payload\":{\"Value\":123456}}\n"), 3);
        var original = await Read(first, scratch, output);
        using var parsed = JsonDocument.Parse(original);
        var cloned = parsed.RootElement.GetProperty("Payload").Clone();
        using var second = new Fragments(Encoding.UTF8.GetBytes("{\"Payload\":{\"Value\":999999}}\n"), 2);
        var current = await Read(second, scratch, output);
        Assert.Equal("{\"Payload\":{\"Value\":123456}}", Encoding.UTF8.GetString(original));
        Assert.Equal(123456, parsed.RootElement.GetProperty("Payload").GetProperty("Value").GetInt32());
        Assert.Equal(123456, cloned.GetProperty("Value").GetInt32());
        Assert.Contains("999999", Encoding.UTF8.GetString(current));
    }

    [Theory]
    [InlineData("{}\n{}\n")]
    [InlineData("{}\nx")]
    public async Task UnsolicitedTrailingBytesStillReject(string value)
    {
        using var source = new MemoryStream(Encoding.UTF8.GetBytes(value));
        var failure = await Assert.ThrowsAsync<InvalidDataException>(() => Read(source, new byte[16384], new()));
        Assert.Equal("REPLAY.PROCESS.UNSOLICITED_RESPONSE", failure.Message);
    }

    [Fact]
    public async Task ExactMaximumResponseAcceptedAndOneByteMoreRejectedAcrossFragments()
    {
        var scratch = new byte[16384]; var output = new ArrayBufferWriter<byte>();
        using var exact = new Fragments(Encoding.UTF8.GetBytes(new string('x', 1_048_576) + "\n"), 16384);
        Assert.Equal(1_048_576, (await Read(exact, scratch, output)).Length);
        using var tooLarge = new Fragments(Encoding.UTF8.GetBytes(new string('x', 1_048_577) + "\n"), 16384);
        var failure = await Assert.ThrowsAsync<InvalidDataException>(() => Read(tooLarge, scratch, output));
        Assert.Equal("REPLAY.PROCESS.RESPONSE_BOUND", failure.Message);
    }

    [Fact]
    public async Task EofAndCancellationStillRejectAndNextStandaloneReadClearsPartialBytes()
    {
        var scratch = new byte[32]; var output = new ArrayBufferWriter<byte>();
        using var incomplete = new MemoryStream(Encoding.UTF8.GetBytes("partial"));
        await Assert.ThrowsAsync<EndOfStreamException>(() => Read(incomplete, scratch, output));
        using var cancelled = new CancellationTokenSource(); cancelled.Cancel();
        using var source = new MemoryStream(Encoding.UTF8.GetBytes("{}\n"));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Read(source, scratch, output, cancelled.Token));
        using var fresh = new MemoryStream(Encoding.UTF8.GetBytes("{}\n"));
        Assert.Equal("{}", Encoding.UTF8.GetString(await Read(fresh, scratch, output)));
        // A real failed RPC still retires its child; this checks framing storage only.
    }

    sealed class Fragments(byte[] data, int maximum) : MemoryStream(data)
    {
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
            => base.ReadAsync(buffer[..Math.Min(maximum, buffer.Length)], cancellationToken);
    }
}
