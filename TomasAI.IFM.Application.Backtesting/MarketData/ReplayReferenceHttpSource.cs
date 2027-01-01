using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Shared.EventModelActor.Contracts;

namespace TomasAI.IFM.Application.Backtesting.MarketData;

/// <summary>An exact public-reference response, with acquisition availability distinct from its observation date.</summary>
public sealed record ReplayReferenceHttpInput(string Target,ReplayLocalFile Body,string ContentType,
    DateTimeOffset AvailableAtUtc,DateTimeOffset ExclusiveEndUtc);

/// <summary>Run-owned loopback I/O adapter. The ordinary native HTTP client/parser consumes original response bytes.
/// It performs no rate conversion, context preparation, readiness calculation or online forwarding.</summary>
public sealed class ReplayReferenceHttpSource : IAsyncDisposable,IReplayClockBinding
{
    sealed record Input(byte[] Body,string ContentType,DateTimeOffset AvailableAtUtc,DateTimeOffset ExclusiveEndUtc);
    readonly Dictionary<string,Input> inputs;
    readonly ReplayTimeProvider clock;
    readonly TcpListener listener=new(IPAddress.Loopback,0);
    readonly CancellationTokenSource stopping=new();
    readonly Task serving;
    readonly object disposalGate=new();Task? disposal;
    long delivered,rejected;
    public TimeProvider BusinessClock=>clock;
    public Uri BaseAddress {get;}
    public long DeliveredResponses=>Interlocked.Read(ref delivered);
    public long RejectedRequests=>Interlocked.Read(ref rejected);

    public ReplayReferenceHttpSource(ReplayTimeProvider clock,IReadOnlyList<ReplayReferenceHttpInput> sources)
    {
        this.clock=clock??throw new ArgumentNullException(nameof(clock));
        if(sources.Count is <1 or >64)throw new InvalidDataException("REPLAY.REFERENCE_HTTP.BOUNDED_INPUTS_REQUIRED");
        inputs=new(StringComparer.Ordinal);
        foreach(var source in sources)
        {
            if(source.Target.Length is <1 or >2048||source.Target[0]!='/'||source.Target.StartsWith("//",StringComparison.Ordinal)
                ||source.Target.Any(character=>char.IsControl(character)||character==' '||character=='#')
                ||source.AvailableAtUtc.Offset!=TimeSpan.Zero||source.ExclusiveEndUtc.Offset!=TimeSpan.Zero||source.ExclusiveEndUtc<=source.AvailableAtUtc
                ||source.ContentType is not ("application/xml" or "application/json")||!Path.IsPathFullyQualified(source.Body.Path)
                ||source.Body.Bytes is <1 or >16*1024*1024||new FileInfo(source.Body.Path).Length!=source.Body.Bytes)
                throw new InvalidDataException("REPLAY.REFERENCE_HTTP.INVALID_SOURCE");
            var body=File.ReadAllBytes(source.Body.Path);
            if(body.LongLength!=source.Body.Bytes||!string.Equals(Convert.ToHexStringLower(SHA256.HashData(body)),source.Body.Sha256,StringComparison.Ordinal))
                throw new InvalidDataException("REPLAY.REFERENCE_HTTP.ORIGINAL_BYTES_MISMATCH");
            if(!inputs.TryAdd(source.Target,new(body,source.ContentType,source.AvailableAtUtc,source.ExclusiveEndUtc)))
                throw new InvalidDataException("REPLAY.REFERENCE_HTTP.DUPLICATE_TARGET");
        }
        listener.Start(8);
        BaseAddress=new Uri($"http://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}/");
        serving=ServeAsync();
    }

    async Task ServeAsync()
    {
        try
        {
            while(!stopping.IsCancellationRequested)
            {
                using var client=await listener.AcceptTcpClientAsync(stopping.Token).ConfigureAwait(false);
                using var deadline=CancellationTokenSource.CreateLinkedTokenSource(stopping.Token);
                deadline.CancelAfter(TimeSpan.FromSeconds(3)); // Transport supervision, never a business clock.
                try {await ReplyAsync(client,deadline.Token).ConfigureAwait(false);}
                catch(OperationCanceledException)when(deadline.IsCancellationRequested){}
                catch(IOException){} // A cancelled native request may close its own socket first.
            }
        }
        catch(OperationCanceledException)when(stopping.IsCancellationRequested){}
        catch(SocketException)when(stopping.IsCancellationRequested){}
    }

    async Task ReplyAsync(TcpClient client,CancellationToken token)
    {
        var stream=client.GetStream();var header=new byte[8192];var length=0;
        // Do not use a read-ahead text reader: bounded header admission owns every byte.
        while(length<header.Length)
        {
            if(await stream.ReadAsync(header.AsMemory(length,1),token).ConfigureAwait(false)==0)return;
            length++;
            if(length>=4&&header[length-4]==13&&header[length-3]==10&&header[length-2]==13&&header[length-1]==10)break;
        }
        var line=Encoding.ASCII.GetString(header,0,length).Split("\r\n",2)[0].Split(' ');
        var now=clock.GetUtcNow();Input? input=null;
        var accepted=length<header.Length&&line.Length==3&&line[0]=="GET"&&line[2]=="HTTP/1.1"
            &&inputs.TryGetValue(line[1],out input)&&input.AvailableAtUtc<=now&&now<input.ExclusiveEndUtc;
        // Every absent/future/expired input fails closed. There is no provider fallback.
        var body=accepted?input!.Body:Encoding.ASCII.GetBytes("REPLAY.NO_COVERAGE: OriginalReferenceResponse");
        var response=Encoding.ASCII.GetBytes($"HTTP/1.1 {(accepted?"200 OK":"503 Service Unavailable")}\r\nContent-Type: {(accepted?input!.ContentType:"text/plain")}\r\nContent-Length: {body.Length}\r\nConnection: close\r\n\r\n");
        await stream.WriteAsync(response,token).ConfigureAwait(false);
        await stream.WriteAsync(body,token).ConfigureAwait(false);
        if(accepted)Interlocked.Increment(ref delivered);else Interlocked.Increment(ref rejected);
    }

    public ValueTask DisposeAsync(){lock(disposalGate)return new(disposal??=DisposeCoreAsync());}
    async Task DisposeCoreAsync()
    {
        await stopping.CancelAsync().ConfigureAwait(false);listener.Stop();
        try{await serving.ConfigureAwait(false);}finally{stopping.Dispose();}
    }
}
