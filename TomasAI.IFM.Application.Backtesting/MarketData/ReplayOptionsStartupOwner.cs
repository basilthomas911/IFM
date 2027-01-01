using System.Security.Cryptography;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.MarketData.Rust.Delivery;
using TomasAI.IFM.Application.MarketData.Contracts;
using TomasAI.IFM.Shared.EventModelActor.Contracts;

namespace TomasAI.IFM.Application.Backtesting.MarketData;

/// <summary>Startup-only options dependency package. All financial/reference inputs are copied to the ordinary native factory.
/// Loopback endpoint mappings are transport configuration, not replacement health, pricing or strategy results.</summary>
public sealed record ReplayOptionsStartupInput(ReplayLocalFile NativeLibrary,DateOnly ValueDate,string Scope,
    ReplayInitialDatabentoSession MarketSource,ReplayReferenceHttpInput[] ReferenceSources,string TreasuryTarget,
    NativeSubscription[] Subscriptions,NativeRegistration[] Registrations,NativeReviewedScopeReferences Reviewed,
    uint[] Options,uint[] Monitored);

/// <summary>Owns a real ordinary native options resource group fed by authenticated local startup bytes.
/// Does not qualify subsequent option business frames, reconnects, application startup or a trading lifecycle.</summary>
public sealed class ReplayOptionsStartupOwner:IAsyncDisposable,IReplayClockBinding
{
    readonly ReplayTimeProvider clock;
    readonly ReplayInitialDatabentoGateway market;
    readonly ReplayReferenceHttpSource reference;
    readonly NativeMarketDataRuntime runtime;
    readonly FileStream libraryLease;
    readonly DateTimeOffset cut;
    readonly object disposalGate=new();Task? disposal;
    public TimeProvider BusinessClock=>clock;
    public NativeDatasetOwnerIdentity? Identity {get{RequireCut();return runtime.ReadDatasetOwnerIdentity(MarketDataLane.OptionsGlbx);}}
    public NativeDatasetOwnerHealth Health {get{RequireCut();return runtime.ReadDatasetOwnerHealth(MarketDataLane.OptionsGlbx);}}
    public MarketDataReadSnapshot ReadSnapshot(){RequireCut();return runtime.ReadDatasetOwnerSnapshot(hostReady:true);}
    void RequireCut()
    {
        ObjectDisposedException.ThrowIf(disposal is not null,this);
        if(clock.GetUtcNow()!=cut)throw new ReplayNoCoverageException("OptionsBusinessFramesNotQualified");
    }

    ReplayOptionsStartupOwner(ReplayTimeProvider clock,ReplayInitialDatabentoGateway market,ReplayReferenceHttpSource reference,
        NativeMarketDataRuntime runtime,FileStream libraryLease)
    {this.clock=clock;this.market=market;this.reference=reference;this.runtime=runtime;this.libraryLease=libraryLease;cut=clock.GetUtcNow();}

    public static async Task<ReplayOptionsStartupOwner> StartAsync(ReplayOptionsStartupInput input,ReplayTimeProvider clock,
        NativeOwnerBroker isolatedBroker,TimeSpan physicalBudget,CancellationToken token)
    {
        if(input.ValueDate==default||physicalBudget<=TimeSpan.Zero||physicalBudget>TimeSpan.FromMinutes(2)
            ||input.Options is not {Length:>0 and <=4096}||input.Monitored is not {Length:>0 and <=4096}
            ||string.IsNullOrWhiteSpace(input.Scope)||input.Scope.Length>128
            ||!Uri.TryCreate(isolatedBroker.Endpoint,UriKind.Absolute,out var broker)||broker.Scheme!="nats"
            ||broker.Host!="127.0.0.1"||broker.Port<=1024||broker.Port is 4222 or 14222
            ||!Path.IsPathFullyQualified(input.NativeLibrary.Path)||!input.TreasuryTarget.StartsWith("/",StringComparison.Ordinal)
            ||input.TreasuryTarget.StartsWith("//",StringComparison.Ordinal))
            throw new InvalidDataException("REPLAY.OPTIONS_STARTUP.ISOLATED_OWNERS_REQUIRED");
        FileStream? lease=null;ReplayInitialDatabentoGateway? market=null;ReplayReferenceHttpSource? reference=null;NativeMarketDataRuntime? runtime=null;
        try
        {
            lease=new(input.NativeLibrary.Path,FileMode.Open,FileAccess.Read,FileShare.Read);
            if(lease.Length!=input.NativeLibrary.Bytes||Convert.ToHexStringLower(SHA256.HashData(lease))!=input.NativeLibrary.Sha256)
                throw new InvalidDataException("REPLAY.OPTIONS_STARTUP.NATIVE_BINARY_MISMATCH");
            market=new(clock,input.MarketSource);reference=new(clock,input.ReferenceSources);
            runtime=new(input.NativeLibrary.Path);
            runtime.ConfigureApiClock(clock.GetUtcNow(),advanceClock:false);
            runtime.ConfigureTreasury(new Uri(reference.BaseAddress,input.TreasuryTarget).AbsoluteUri,["127.0.0.1:1"]);
            runtime.CreateDatasetOwner();
            var source=new NativeOwnerSource(new string('x',32),"127.0.0.1",market.Port,["127.0.0.1:1"],
                input.Subscriptions,input.Registrations,Observations:true);
            runtime.ConfigureDatasetOwnerCatalog(input.ValueDate,input.ValueDate,input.Scope,source,isolatedBroker,input.Reviewed);
            runtime.ConfigureDatasetOwnerScope(input.Scope,input.Options,input.Monitored,[]);
            runtime.ClaimDatasetOwnerScope(clock.Identity.RunId,input.Scope,input.Options,input.Monitored,[]);
            using var deadline=CancellationTokenSource.CreateLinkedTokenSource(token);deadline.CancelAfter(physicalBudget);
            // Native setup/proofs and caller cancellation own completion. BytesSent is only a transport check.
            var ready=runtime.WaitDatasetOwnerReadyAsync(MarketDataLane.OptionsGlbx,true,deadline.Token);
            var bytes=market.InitialBytesSent.WaitAsync(deadline.Token);
            await (await Task.WhenAny(ready,bytes).ConfigureAwait(false)).ConfigureAwait(false);
            await Task.WhenAll(ready,bytes).ConfigureAwait(false);
            // Native setup completion precedes pricing/publication proof. Observe the native facts;
            // this physical qualification watchdog performs no business callback or time advancement.
            while(runtime.ReadDatasetOwnerHealth(MarketDataLane.OptionsGlbx).MissingProofs!=0)
                await Task.Delay(TimeSpan.FromMilliseconds(10),TimeProvider.System,deadline.Token).ConfigureAwait(false);
            return new(clock,market,reference,runtime,lease);
        }
        catch
        {
            try {if(runtime is not null)await runtime.StopAndDisposeAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);}
            finally
            {
                try {if(market is not null)await market.DisposeAsync().ConfigureAwait(false);}
                finally {try {if(reference is not null)await reference.DisposeAsync().ConfigureAwait(false);}finally{lease?.Dispose();}}
            }
            throw;
        }
    }

    public ValueTask DisposeAsync(){lock(disposalGate)return new(disposal??=DisposeCoreAsync());}
    async Task DisposeCoreAsync()
    {
        try {runtime.StopDatasetOwnerFeeds();await runtime.StopAndDisposeAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);}
        finally
        {
            try {await market.DisposeAsync().ConfigureAwait(false);}
            finally {try {await reference.DisposeAsync().ConfigureAwait(false);}finally {libraryLease.Dispose();}}
        }
    }
}
