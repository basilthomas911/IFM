using System.Buffers;
using MessagePack;
using TomasAI.IFM.Application.MarketData.Subscriptions;

namespace TomasAI.IFM.Application.MarketData.UnitTests;

public sealed class DurableRealizationWireTests
{
    static readonly MessagePackSerializerOptions Options = MessagePackSerializerOptions.Standard
        .WithSecurity(MessagePackSecurity.UntrustedData);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Native_committed_acknowledgement_has_explicit_array_contract(bool ready)
    {
        // Independent wire construction matches Rust committed_state: revision,
        // canonical GUID string, readiness. Do not round-trip the C# serializer.
        var id = Guid.Parse("01234567-89ab-cdef-0123-456789abcdef");
        var bytes = new ArrayBufferWriter<byte>();
        var writer = new MessagePackWriter(bytes);
        writer.WriteArrayHeader(3);
        writer.Write(712L);
        writer.Write(id.ToString("D"));
        writer.Write(ready);
        writer.Flush();
        var result = MessagePackSerializer.Deserialize<DurableRealization?>(bytes.WrittenMemory, Options);
        Assert.Equal(new DurableRealization(712, id, ready), result);
    }

    [Fact]
    public void Absent_native_committed_intent_remains_null()
        => Assert.Null(MessagePackSerializer.Deserialize<DurableRealization?>(new byte[] { 0xc0 }, Options));
}
