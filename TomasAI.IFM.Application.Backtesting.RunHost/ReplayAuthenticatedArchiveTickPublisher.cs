using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.Events;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.FuturesMarketPrice.Events;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.TickAggregation;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.TickAggregation.Events;
using TomasAI.IFM.Shared.EventSourcing;
using TomasAI.IFM.Shared.MarketData.Contracts.TickAggregation;

using TomasAI.IFM.Application.Backtesting.MarketData;
using TomasAI.IFM.Application.MarketData.Rust.Delivery;
using TomasAI.IFM.Shared.Workloads;

namespace TomasAI.IFM.Application.Backtesting.RunHost;

/// <summary>Mirrors the ordinary remote ingress's durable-raw-quote selection for the direct file assembler.
/// Authenticated original archives own these raw observations; all business publications still use the ordinary publisher.</summary>
public sealed class ReplayAuthenticatedArchiveTickPublisher : IReplayTickAggregationEventPublisher,
    IDurableTickPublicationBatch,IRecoveredFuturesItiPublisher,ITickAggregationPublisherDiagnostics
{
    readonly IReplayTickAggregationEventPublisher inner;
    readonly IDurableTickPublicationBatch batches;
    readonly IRecoveredFuturesItiPublisher recovered;
    readonly ITickAggregationPublisherDiagnostics diagnostics;
    readonly ReplayTimeProvider clock;readonly ReplayCausalBarrier barrier;readonly ReplayEsDataset dataset;
    readonly Func<ReplayFileRawSourceHealth> health;
    readonly Dictionary<string,(string Dataset,uint Instrument,ushort Publisher)> bindings;
    long packets,quotes,ordinary;
    public ReplayAuthenticatedArchiveTickPublisher(ITickAggregationEventPublisher publisher,ReplayTimeProvider clock,
        ReplayCausalBarrier barrier,TradingWorkloadPolicy workload,ReplayEsDataset dataset,Func<ReplayFileRawSourceHealth> health)
    {
        if(workload.Profile!=TradingWorkloadPolicy.DailyFuturesProfile||dataset.ReplayExecutable is null
            ||publisher is not IReplayTickAggregationEventPublisher replay||publisher is not IDurableTickPublicationBatch batch
            ||publisher is not IRecoveredFuturesItiPublisher recovery||publisher is not ITickAggregationPublisherDiagnostics diagnostic
            ||!ReferenceEquals(replay.BusinessClock,clock)||!replay.JoinsSourceFrame||barrier.Identity!=clock.Identity)
            throw new InvalidOperationException("REPLAY.RAW_QUOTE.AUTHENTICATED_DAILY_FILE_OWNER_REQUIRED");
        inner=replay;batches=batch;recovered=recovery;diagnostics=diagnostic;
        this.clock=clock;this.barrier=barrier;this.dataset=dataset;this.health=health;
        bindings=new(StringComparer.Ordinal){{dataset.Contract,("GLBX.MDP3",dataset.Instrument,dataset.Publisher)}};
        foreach(var companion in dataset.CompanionFutures??[])bindings.Add(companion.Contract,(companion.Definitions.Dataset,companion.Instrument,companion.Publisher));
    }
    public object Evidence=>new {clock.Identity.RunId,clock.Identity.Generation,SourceGenerationId=clock.WorkerGenerationId,
        Mode="AuthenticatedDailyFileReplay",NormalPolicy="DatasetPublicationIngress.Quote/IFM.RawFuturesDurableStorage",
        ArchiveOwnedRawQuotePackets=Interlocked.Read(ref packets),ArchiveOwnedRawQuoteItems=Interlocked.Read(ref quotes),
        DelegatedBusinessPublications=Interlocked.Read(ref ordinary),DelegatedPublisher=inner.GetType().FullName,
        Contracts=bindings.Keys.Order(StringComparer.Ordinal).ToArray(),ArchiveAuthentication=health().AuthenticationEvidence,
        ArchiveHashes=dataset.MarketArchives.Concat((dataset.CompanionFutures??[]).SelectMany(value=>value.MarketArchives)).Select(value=>value.Sha256).ToArray(),
        NewCqlWriteClaimed=false};
    public bool IsRunning=>inner.IsRunning;
    public bool JoinsSourceFrame=>inner.JoinsSourceFrame;
    public TimeProvider BusinessClock=>inner.BusinessClock;
    public RealtimeTickPublisherSnapshot GetSnapshot()=>diagnostics.GetSnapshot();
    public ValueTask StartAsync()=>inner.StartAsync();
    public ValueTask StartAsync(CancellationToken token)=>inner.StartAsync(token);
    public ValueTask StopAsync()=>inner.StopAsync();
    public ValueTask StopAsync(CancellationToken token)=>inner.StopAsync(token);
    // The ordinary publisher is borrowed; the application retains its lifecycle ownership.
    public ValueTask DisposeAsync()=>ValueTask.CompletedTask;
    async ValueTask Pass(Func<ValueTask> action){await action().ConfigureAwait(false);Interlocked.Increment(ref ordinary);}
    public ValueTask PublishAsync(FuturesMarketPriceUpdatedRealtimeEvent value)=>PublishAsync(value,default);
    public ValueTask PublishAsync(FuturesMarketPriceUpdatedRealtimeEvent value,CancellationToken token)=>Pass(()=>inner.PublishAsync(value,token));
    public ValueTask PublishAsync(FuturesTradeReplayBatchRealtimeEvent value)=>PublishAsync(value,default);
    public ValueTask PublishAsync(FuturesTradeReplayBatchRealtimeEvent value,CancellationToken token)=>Pass(()=>inner.PublishAsync(value,token));
    public ValueTask PublishAsync(FuturesSessionStatisticsUpdatedRealtimeEvent value)=>PublishAsync(value,default);
    public ValueTask PublishAsync(FuturesSessionStatisticsUpdatedRealtimeEvent value,CancellationToken token)=>Pass(()=>inner.PublishAsync(value,token));
    public ValueTask PublishAsync(FuturesTickTradeDataChangedEvent value)=>PublishAsync(value,default);
    public ValueTask PublishAsync(FuturesTickTradeDataChangedEvent value,CancellationToken token)=>Pass(()=>inner.PublishAsync(value,token));
    public ValueTask PublishAsync(FuturesTickQuoteDataChangedEvent value,ITickQuoteBufferLease lease)=>PublishAsync(value,lease,default);
    public async ValueTask PublishAsync(FuturesTickQuoteDataChangedEvent value,ITickQuoteBufferLease lease,CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if(clock.ReplayFrameId is not{} frame)throw new InvalidOperationException("REPLAY.RAW_QUOTE.FRAME_REQUIRED");
        barrier.RequireFrame(clock.Identity,frame);
        if(!AppContext.TryGetSwitch("IFM.RawFuturesDurableStorage",out var durable)||!durable
            ||!bindings.TryGetValue(value.EntityId.ContractId,out var binding)||value.Dataset!=binding.Dataset
            ||value.SourceDataset!=binding.Dataset||value.InstrumentId!=binding.Instrument||value.PublisherId!=binding.Publisher
            ||value.SourceGenerationId!=clock.WorkerGenerationId||value.EntityId.ValueDate!=dataset.ValueDate
            ||value.AssetTypeId!=AssetTypeId.Futures||value.QuoteCount==0||value.QuoteCount!=lease.Count
            ||!ReferenceEquals(value.QuoteData.Buffer,lease.Buffer)||!await health().IsHealthyAsync(token).ConfigureAwait(false))
            throw new InvalidDataException("REPLAY.RAW_QUOTE.ARCHIVE_OWNERSHIP_NOT_QUALIFIED");
        // Successful acceptance transfers this borrowed buffer, just like ordinary remote ingress.
        // On every failure the caller retains it for its normal cleanup/retry path.
        lease.Dispose();Interlocked.Increment(ref packets);Interlocked.Add(ref quotes,value.QuoteCount);
    }
    public ValueTask PublishBatchAsync(IReadOnlyList<IEvent> values,bool isRecovered,CancellationToken token)=>Pass(()=>batches.PublishBatchAsync(values,isRecovered,token));
    public ValueTask PublishRecoveredAsync(FuturesMarketPriceUpdatedRealtimeEvent value,CancellationToken token)=>Pass(()=>recovered.PublishRecoveredAsync(value,token));
    public ValueTask PublishRecoveredAsync(FuturesTradeReplayBatchRealtimeEvent value,CancellationToken token)=>Pass(()=>recovered.PublishRecoveredAsync(value,token));
}
