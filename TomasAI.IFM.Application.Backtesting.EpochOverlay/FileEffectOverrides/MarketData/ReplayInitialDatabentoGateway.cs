using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Buffers.Binary;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Shared.EventModelActor.Contracts;

namespace TomasAI.IFM.Application.Backtesting.MarketData;

/// <summary>Explicit startup transcript. Wire contains original SDK DBN metadata/ACKs/records, not decoded replacement prices.</summary>
public sealed record ReplayInitialDatabentoSession(string Dataset,string[] SubscriptionLines,ReplayLocalFile Wire,
    DateTimeOffset AvailableAtUtc,DateTimeOffset CutUtc);

public sealed record ReplayOptionsSourceFrame(ulong Sequence,string Nonce,DateTimeOffset AvailableAtUtc,
    DateTimeOffset CutUtc,ReplayLocalFile? Records,ReplayLocalFile Marker);

/// <summary>Loopback source for the ordinary pinned SDK and native options factory. Only one declared startup session
/// can connect. Business replay, reconnect/recovery and later-source ACKs require separate qualified adapters.</summary>
public sealed class ReplayInitialDatabentoGateway : IAsyncDisposable,IReplayClockBinding
{
    readonly ReplayTimeProvider clock;
    readonly byte[] wire;
    readonly string dataset;
    readonly string[] subscriptions;
    readonly DateTimeOffset cut;
    readonly TcpListener listener=new(IPAddress.Loopback,0);
    readonly CancellationTokenSource stopping=new();
    readonly Task serving;
    readonly TaskCompletionSource sent=new(TaskCreationOptions.RunContinuationsAsynchronously);
    readonly TaskCompletionSource<NetworkStream> connection=new(TaskCreationOptions.RunContinuationsAsynchronously);
    readonly SemaphoreSlim writes=new(1,1);
    DateTimeOffset lastSentCut;ulong lastSentSequence;
    public TimeProvider BusinessClock=>clock;
    public ushort Port {get;}
    public Task InitialBytesSent=>sent.Task;

    public ReplayInitialDatabentoGateway(ReplayTimeProvider clock,ReplayInitialDatabentoSession source)
    {
        this.clock=clock??throw new ArgumentNullException(nameof(clock));
        if(source.Dataset!="GLBX.MDP3"||source.CutUtc.Offset!=TimeSpan.Zero||source.CutUtc!=clock.GetUtcNow()||source.AvailableAtUtc.Offset!=TimeSpan.Zero
            ||source.AvailableAtUtc>source.CutUtc||source.SubscriptionLines.Length is <1 or >64
            ||source.SubscriptionLines.Any(line=>line.Length is <1 or >4096||line.Any(char.IsControl)||!line.StartsWith("schema=",StringComparison.Ordinal))
            ||source.Wire.Bytes is <1 or >16*1024*1024||!Path.IsPathFullyQualified(source.Wire.Path)
            ||new FileInfo(source.Wire.Path).Length!=source.Wire.Bytes)
            throw new InvalidDataException("REPLAY.INITIAL_GATEWAY.INVALID_SOURCE");
        wire=File.ReadAllBytes(source.Wire.Path);
        if(!string.Equals(Convert.ToHexStringLower(SHA256.HashData(wire)),source.Wire.Sha256,StringComparison.Ordinal))
            throw new InvalidDataException("REPLAY.INITIAL_GATEWAY.ORIGINAL_BYTES_MISMATCH");
        RequireStartupCut(wire,source.CutUtc);
        subscriptions=source.SubscriptionLines.ToArray();dataset=source.Dataset;cut=source.CutUtc;lastSentCut=cut;
        listener.Start(1);Port=checked((ushort)((IPEndPoint)listener.LocalEndpoint).Port);serving=ServeAsync();
    }

    // Framing and availability admission only. The ordinary pinned SDK still decodes every record and price.
    // This deliberately supports only the uncompressed v3 startup transcript with MBP-1/trade/control records.
    internal static void RequireStartupCut(ReadOnlySpan<byte> bytes,DateTimeOffset cut)
    {
        if(bytes.Length<8||!bytes[..4].SequenceEqual("DBN\u0003"u8))
            throw new InvalidDataException("REPLAY.INITIAL_GATEWAY.V3_TRANSCRIPT_REQUIRED");
        var metadata=BinaryPrimitives.ReadUInt32LittleEndian(bytes[4..8]);
        if(metadata is <96 or >16*1024*1024||metadata>bytes.Length-8)
            throw new InvalidDataException("REPLAY.INITIAL_GATEWAY.METADATA_BOUND");
        var cutNs=checked((ulong)(cut.UtcTicks-DateTime.UnixEpoch.Ticks)*100);
        var offset=checked((int)metadata+8);var marketRecords=0;
        while(offset<bytes.Length)
        {
            var length=bytes[offset]*4;
            if(length<16||length>bytes.Length-offset)throw new InvalidDataException("REPLAY.INITIAL_GATEWAY.TRUNCATED_RECORD");
            var record=bytes.Slice(offset,length);var type=record[1];
            if(type is not (0x00 or 0x01 or 0x16 or 0x17))
                throw new ReplayNoCoverageException("InitialOptionsTranscriptRecordType:"+type);
            if(BinaryPrimitives.ReadUInt64LittleEndian(record[8..16])>cutNs)
                throw new ReplayNoCoverageException("InitialOptionsTranscriptFutureEvent");
            if(type is 0x00 or 0x01)
            {
                if(length<(type==0x01?80:48))throw new InvalidDataException("REPLAY.INITIAL_GATEWAY.TRUNCATED_MARKET_RECORD");
                if(BinaryPrimitives.ReadUInt64LittleEndian(record[32..40])>cutNs)
                    throw new ReplayNoCoverageException("InitialOptionsTranscriptFutureReception");
                marketRecords++;
            }
            offset+=length;
        }
        if(marketRecords==0)throw new ReplayNoCoverageException("InitialOptionsTranscriptMarketRecords");
    }

    async Task ServeAsync()
    {
        try
        {
            using var client=await listener.AcceptTcpClientAsync(stopping.Token).ConfigureAwait(false);
            // No second connection can silently replay startup executions into another physical generation.
            listener.Stop();
            var stream=client.GetStream();
            using var setup=CancellationTokenSource.CreateLinkedTokenSource(stopping.Token);setup.CancelAfter(TimeSpan.FromSeconds(5));
            await stream.WriteAsync("lsg-file-replay\ncram=IFMFileReplayOriginalSource000001\n"u8.ToArray(),setup.Token).ConfigureAwait(false);
            var auth=await ReadLineAsync(stream,setup.Token).ConfigureAwait(false);
            if(!auth.StartsWith("auth=",StringComparison.Ordinal)||!auth.Split('|').Contains("dataset="+dataset,StringComparer.Ordinal))
                throw new InvalidDataException("REPLAY.INITIAL_GATEWAY.DATASET_FENCED");
            await stream.WriteAsync("success=1|session_id=1\n"u8.ToArray(),setup.Token).ConfigureAwait(false);
            foreach(var expected in subscriptions)
            {
                var observed=await ReadLineAsync(stream,setup.Token).ConfigureAwait(false);
                if(observed!=expected)
                    throw new InvalidDataException($"REPLAY.INITIAL_GATEWAY.SUBSCRIPTION_FENCED: expected [{expected}]; observed [{observed}]");
            }
            if(await ReadLineAsync(stream,setup.Token).ConfigureAwait(false)!="start_session"||clock.GetUtcNow()!=cut)
                throw new InvalidDataException("REPLAY.INITIAL_GATEWAY.CUT_OR_START_FENCED");
            await stream.WriteAsync(wire,setup.Token).ConfigureAwait(false);
            sent.TrySetResult(); // Transport write only; never an acknowledgement of native/application processing.
            connection.TrySetResult(stream);
            // An original quiet source stays connected. Do not turn EOF into a fabricated normal shutdown/recovery.
            var buffer=new byte[256];
            while(await stream.ReadAsync(buffer,stopping.Token).ConfigureAwait(false)>0){}
        }
        catch(OperationCanceledException)when(stopping.IsCancellationRequested){sent.TrySetCanceled(stopping.Token);connection.TrySetCanceled(stopping.Token);}
        catch(Exception error){sent.TrySetException(error);connection.TrySetException(error);throw;}
    }

    /// <summary>Transmits one authenticated source fragment and SDK marker on the original connection.
    /// Completion is a transport write only; the caller must await the native armed-frame/effect receipt.</summary>
    public async Task SendFrameAsync(ReplayOptionsSourceFrame frame,CancellationToken token)
    {
        ObjectDisposedException.ThrowIf(disposal is not null,this);
        using var linked=CancellationTokenSource.CreateLinkedTokenSource(token,stopping.Token);
        await writes.WaitAsync(linked.Token).ConfigureAwait(false);
        try
        {
            if(frame.Sequence<=lastSentSequence||frame.CutUtc.Offset!=TimeSpan.Zero||frame.AvailableAtUtc.Offset!=TimeSpan.Zero
                ||frame.AvailableAtUtc>frame.CutUtc||frame.CutUtc<lastSentCut||frame.CutUtc!=clock.GetUtcNow()
                ||frame.Nonce is not {Length:32}||!frame.Nonce.All(char.IsAsciiHexDigitLower))
                throw new InvalidDataException("REPLAY.OPTIONS_FRAME.SOURCE_IDENTITY_FENCED");
            var marker=ReadPinned(frame.Marker,1024);RequireMarker(marker,frame);
            byte[] records=[];
            if(frame.Records is {} input)
            {
                var transcript=ReadPinned(input,16*1024*1024);RequireStartupCut(transcript,frame.CutUtc);
                var offset=checked((int)BinaryPrimitives.ReadUInt32LittleEndian(transcript.AsSpan(4,4))+8);
                records=transcript[offset..];var previousNs=checked((ulong)(lastSentCut.UtcTicks-DateTime.UnixEpoch.Ticks)*100);
                for(var index=0;index<records.Length;index+=records[index]*4)
                    if(records[index+1] is 0x00 or 0x01
                        &&BinaryPrimitives.ReadUInt64LittleEndian(records.AsSpan(index+32,8))<=previousNs)
                        throw new ReplayNoCoverageException("OptionsFramePreviouslyAvailableMarketRecord");
            }
            var stream=await connection.Task.WaitAsync(linked.Token).ConfigureAwait(false);
            if(clock.GetUtcNow()!=frame.CutUtc)throw new InvalidOperationException("REPLAY.OPTIONS_FRAME.CLOCK_ADVANCED_DURING_ADMISSION");
            if(records.Length>0)await stream.WriteAsync(records,linked.Token).ConfigureAwait(false);
            await stream.WriteAsync(marker,linked.Token).ConfigureAwait(false);
            lastSentCut=frame.CutUtc;lastSentSequence=frame.Sequence;
        }
        finally{writes.Release();}
    }
    static byte[] ReadPinned(ReplayLocalFile file,int bound)
    {
        if(!Path.IsPathFullyQualified(file.Path)||file.Bytes<1||file.Bytes>bound)throw new InvalidDataException("REPLAY.OPTIONS_FRAME.FILE_BOUND");
        using var input=TomasAI.IFM.Application.Backtesting.CaseAccess.NormalFileEffects.OpenStream(file.Path,FileMode.Open,FileAccess.Read,FileShare.Read);
        if(input.Length!=file.Bytes)throw new InvalidDataException("REPLAY.OPTIONS_FRAME.FILE_LENGTH");
        var bytes=new byte[checked((int)file.Bytes)];input.ReadExactly(bytes);
        if(Convert.ToHexStringLower(SHA256.HashData(bytes))!=file.Sha256)throw new InvalidDataException("REPLAY.OPTIONS_FRAME.FILE_HASH");
        return bytes;
    }
    internal static void RequireMarker(ReadOnlySpan<byte> bytes,ReplayOptionsSourceFrame frame)
    {
        var ns=checked((ulong)(frame.CutUtc.UtcTicks-DateTime.UnixEpoch.Ticks)*100);
        var text=Encoding.ASCII.GetBytes($"IFM.Replay.Frame.v1/{frame.Nonce}/{frame.Sequence.ToString(System.Globalization.CultureInfo.InvariantCulture)}");
        if(bytes.Length!=320||bytes[0]!=80||bytes[1]!=0x17||BinaryPrimitives.ReadUInt64LittleEndian(bytes[8..16])!=ns
            ||!bytes.Slice(16,text.Length).SequenceEqual(text)||bytes[16+text.Length]!=0
            ||bytes.Slice(17+text.Length,302-text.Length).IndexOfAnyExcept((byte)0)>=0)
            throw new InvalidDataException("REPLAY.OPTIONS_FRAME.SDK_MARKER_FENCED");
    }

    static async Task<string> ReadLineAsync(NetworkStream stream,CancellationToken token)
    {
        var bytes=new byte[4096];var length=0;
        while(length<bytes.Length)
        {
            if(await stream.ReadAsync(bytes.AsMemory(length,1),token).ConfigureAwait(false)==0)throw new EndOfStreamException();
            if(bytes[length++]==10)return Encoding.ASCII.GetString(bytes,0,length-1);
        }
        throw new InvalidDataException("REPLAY.INITIAL_GATEWAY.PROTOCOL_LINE_BOUND");
    }

    readonly object disposalGate=new();Task? disposal;
    public ValueTask DisposeAsync(){lock(disposalGate)return new(disposal??=DisposeCoreAsync());}
    async Task DisposeCoreAsync()
    {
        await stopping.CancelAsync().ConfigureAwait(false);listener.Stop();
        try{await serving.ConfigureAwait(false);}
        finally{await writes.WaitAsync().ConfigureAwait(false);writes.Release();stopping.Dispose();}
    }
}
