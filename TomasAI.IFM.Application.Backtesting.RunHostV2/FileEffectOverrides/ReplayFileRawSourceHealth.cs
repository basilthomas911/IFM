using System.Security.Cryptography;
using TomasAI.IFM.Application.Backtesting.MarketData;
using TomasAI.IFM.Application.MarketData.Storage;
namespace TomasAI.IFM.Application.Backtesting.RunHost;

/// <summary>Admits authenticated immutable source bytes and observed live replay children, independently of later trading activation.</summary>
public sealed class ReplayFileRawSourceHealth(Func<ReplayEsMarketDataOwner> owner,ReplayEsDataset dataset):IRawFuturesStorageSourceHealth,IAsyncDisposable
{
    readonly object gate=new();
    readonly CancellationTokenSource lifetime=new();
    Task<FileStream[]>? authentication;bool disposed;
    long authenticationBytes;int authenticationPasses;TimeSpan authenticationDuration;
    public object AuthenticationEvidence=>new{Passes=Volatile.Read(ref authenticationPasses),Bytes=Interlocked.Read(ref authenticationBytes),
        Duration=authenticationDuration,ImmutableReadLeasesHeld=authentication?.IsCompletedSuccessfully==true&&!disposed};
    public async Task<bool> IsHealthyAsync(CancellationToken token)
    {
        var market=owner();
        if(dataset.ReplayExecutable is null||!market.ApplicationAdapter.AuthenticatedNativeChildrenAlive)return false;
        Task<FileStream[]> pending;
        lock(gate){ObjectDisposedException.ThrowIf(disposed,this);pending=authentication??=AuthenticateAsync(lifetime.Token);}
        var leases=await pending.WaitAsync(token).ConfigureAwait(false);
        return !disposed&&leases.All(lease=>lease.CanRead)&&market.ApplicationAdapter.AuthenticatedNativeChildrenAlive;
    }
    async Task<FileStream[]> AuthenticateAsync(CancellationToken token)
    {
        var watch=System.Diagnostics.Stopwatch.StartNew();
        Interlocked.Increment(ref authenticationPasses);
        var archives=dataset.MarketArchives.Concat((dataset.CompanionFutures??[]).SelectMany(future=>future.MarketArchives)).ToArray();
        if(archives.Length==0)throw new InvalidDataException("Authenticated raw source archives are required.");
        List<FileStream> leases=[];
        try
        {
            foreach(var archive in archives)
            {
                var source=TomasAI.IFM.Application.Backtesting.CaseAccess.NormalFileEffects.OpenStream(archive.Path,FileMode.Open,FileAccess.Read,FileShare.Read,128*1024,FileOptions.Asynchronous|FileOptions.SequentialScan);
                leases.Add(source);
                if(source.Length!=archive.Bytes||Convert.ToHexStringLower(await SHA256.HashDataAsync(source,token).ConfigureAwait(false))!=archive.Sha256)
                    throw new InvalidDataException("Authenticated raw source archive identity changed.");
                Interlocked.Add(ref authenticationBytes,source.Length);
            }
            authenticationDuration=watch.Elapsed;
            return leases.ToArray();
        }
        catch{foreach(var lease in leases)await lease.DisposeAsync().ConfigureAwait(false);throw;}
    }
    public async ValueTask DisposeAsync()
    {
        Task<FileStream[]>? pending;
        lock(gate){if(disposed)return;disposed=true;pending=authentication;}
        await lifetime.CancelAsync().ConfigureAwait(false);
        try{if(pending is not null)foreach(var lease in await pending.ConfigureAwait(false))await lease.DisposeAsync().ConfigureAwait(false);}
        catch(OperationCanceledException)when(lifetime.IsCancellationRequested){}
        finally{lifetime.Dispose();}
    }
}
