using System.Buffers.Binary;
using System.Reflection;
using System.Text.Json;
using TomasAI.IFM.Application.ServerManager.Contracts;
using TomasAI.IFM.Application.ServerManager.SchedulerHost;

namespace TomasAI.IFM.Application.ServerManager.SchedulerHost.PortableTests;

public sealed class SchedulerPipeFrameTests
{
    [Theory]
    [InlineData(109)] [InlineData(232)] [InlineData(233)]
    public async Task Client_cancellation_while_writing_a_response_is_not_a_host_failure(int error)
    {
        var request = new SchedulerPipeRequest(-1, Guid.NewGuid(), SchedulerProtocol.GetDashboardOperation, DateTimeOffset.UtcNow);
        var payload = JsonSerializer.SerializeToUtf8Bytes(request, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        var bytes = new byte[4 + payload.Length]; BinaryPrimitives.WriteInt32LittleEndian(bytes, payload.Length); payload.CopyTo(bytes, 4);
        using var stream = new DisconnectedResponseStream(bytes, error);
        var server = new SchedulerPipeServer(new SchedulerHostOptions(), null!, Microsoft.Extensions.Logging.Abstractions.NullLogger<SchedulerPipeServer>.Instance);
        await (Task)typeof(SchedulerPipeServer).GetMethod("ProcessConnectionAsync", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(server, [stream, CancellationToken.None])!;
    }

    sealed class DisconnectedResponseStream(byte[] input, int error) : MemoryStream(input)
    {
        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
            => ValueTask.FromException(new IOException("Client disconnected", unchecked((int)0x80070000) | error));
    }
    static Task<SchedulerPipeRequest?> Read(Stream stream) => (Task<SchedulerPipeRequest?>)typeof(SchedulerPipeServer)
        .GetMethod("ReadFrameAsync",BindingFlags.NonPublic|BindingFlags.Static)!.MakeGenericMethod(typeof(SchedulerPipeRequest))
        .Invoke(null,[stream,CancellationToken.None])!;

    [Fact]
    public async Task Client_disconnect_before_first_frame_is_a_normal_empty_connection()
        => Assert.Null(await Read(Stream.Null));

    [Theory]
    [InlineData(1)] [InlineData(2)] [InlineData(3)]
    public async Task Disconnect_during_header_remains_a_protocol_error(int bytes)
    {
        using var stream=new MemoryStream(new byte[bytes]);
        await Assert.ThrowsAsync<EndOfStreamException>(()=>Read(stream));
    }

    [Fact]
    public async Task Disconnect_during_payload_remains_a_protocol_error()
    {
        var bytes=new byte[5];BinaryPrimitives.WriteInt32LittleEndian(bytes,10);bytes[4]=(byte)'{';
        using var stream=new MemoryStream(bytes);
        await Assert.ThrowsAsync<EndOfStreamException>(()=>Read(stream));
    }

    [Theory]
    [InlineData(0)] [InlineData(1048577)]
    public async Task Invalid_lengths_remain_rejected(int length)
    {
        var bytes=new byte[4];BinaryPrimitives.WriteInt32LittleEndian(bytes,length);
        using var stream=new MemoryStream(bytes);
        await Assert.ThrowsAsync<InvalidDataException>(()=>Read(stream));
    }

    [Fact]
    public async Task Complete_dashboard_request_remains_readable()
    {
        var request=new SchedulerPipeRequest(1,Guid.NewGuid(),SchedulerProtocol.GetDashboardOperation,DateTimeOffset.UtcNow);
        var payload=JsonSerializer.SerializeToUtf8Bytes(request,new JsonSerializerOptions(JsonSerializerDefaults.Web));
        var bytes=new byte[4+payload.Length];BinaryPrimitives.WriteInt32LittleEndian(bytes,payload.Length);payload.CopyTo(bytes,4);
        using var stream=new MemoryStream(bytes);
        Assert.Equal(request,await Read(stream));
    }
}
