using System.Threading.Channels;
using MessagePack;
using MessagePack.Resolvers;
using TomasAI.IFM.Shared.EventSourcing;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.TickAggregation;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.TickAggregation.Events;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.FuturesMarketPrice.Events;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.Events;
using TomasAI.IFM.Domain.MarketData.Feed.Shared;
using TomasAI.IFM.Shared.MarketData.Contracts.TickAggregation;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;

namespace TomasAI.IFM.Framework.MarketData.TickAggregation;

public sealed class TickAggregationEventPublisher : IReplayTickAggregationEventPublisher, ITickAggregationPublisherDiagnostics, IRecoveredFuturesItiPublisher, IDurableTickPublicationBatch
{
    private readonly IActorSupervisor _supervisor;
    private readonly int _capacity;
    private IActorProducer? _realtimeProducer;
    private Channel<Publication>? _channel;
    private readonly SemaphoreSlim _lifecycle = new(1, 1);
    private Task? _worker;
    private int _running;
    private long _pending;
    private readonly BoundedRealtimeTickPublisher? _bounded;
    private readonly IRealtimePublicationCapture? _capture;
    private readonly TimeProvider _clock;
    private readonly bool _joinedReplay;
    private readonly SemaphoreSlim _joinedDelivery = new(1, 1);
    TimeProvider IReplayClockBinding.BusinessClock => _clock;
    public bool JoinsSourceFrame => _joinedReplay;
    private long _captured;
    private static readonly MessagePackSerializerOptions CaptureWire=MessagePackSerializerOptions.Standard.WithResolver(ContractlessStandardResolver.Instance).WithCompression(MessagePackCompression.Lz4BlockArray);
    public bool ConfirmsDurableCapture=>_capture is {Enabled:true};

    /// <summary>Creates an ordered realtime publisher with bounded queue admission.</summary>
    /// <param name="supervisor">The actor supervisor providing the realtime producer.</param>
    /// <param name="capacity">The legacy queue capacity; defaults to 1,024 events when no policy is supplied.</param>
    /// <param name="policy">The optional bounded delivery policy; null selects the legacy waiting channel.</param>
    /// <param name="timeProvider">The clock used by bounded delivery; null selects the system clock.</param>
    public TickAggregationEventPublisher(IActorSupervisor supervisor, int capacity = 1024,
        RealtimeTickPublisherPolicy? policy = null, TimeProvider? timeProvider = null, IRealtimePublicationCapture? capture = null,
        IReplayClockBinding? replayBinding = null)
    {
        ArgumentNullException.ThrowIfNull(supervisor);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(capacity);
        _supervisor = supervisor;
        _capacity = capacity;
        _clock = timeProvider ?? TimeProvider.System;
        if (replayBinding is not null)
        {
            if (!ReferenceEquals(replayBinding.BusinessClock, _clock) || _clock is not TomasAI.IFM.Shared.Time.IMessageFrameClockIdentity
                || policy is not null || capture is { Enabled: true })
                throw new ArgumentException("Joined replay requires its exact frame clock and no detached policy/capture owner.", nameof(replayBinding));
            _joinedReplay = true;
        }
        _capture=capture is {Enabled:true}?capture:null;
        if (policy is not null&&_capture is null)
            _bounded = new BoundedRealtimeTickPublisher(supervisor, policy.Validate(), timeProvider ?? TimeProvider.System);
    }

    public bool IsRunning => _bounded?.IsRunning ?? Volatile.Read(ref _running) != 0;

    /// <summary>Captures the current publisher state and admission diagnostics.</summary>
    /// <returns>The current queue, delivery, and failure diagnostics.</returns>
    public RealtimeTickPublisherSnapshot GetSnapshot() => _capture is not null
        ? new(true,IsRunning,false,false,false,0,(int)Math.Min(int.MaxValue,Interlocked.Read(ref _pending)),0,TimeSpan.Zero,TimeSpan.Zero,
            Interlocked.Read(ref _captured),Interlocked.Read(ref _captured),0,0,0,0,0,0,RealtimeTickPublisherFailure.None,"Confirmed durable source capture; no local volatile publication queue.")
        : _joinedReplay ? new(true, IsRunning, false, false, false, 0,
            (int)Math.Min(int.MaxValue, Math.Max(0, Interlocked.Read(ref _pending))), 0,
            TimeSpan.Zero, TimeSpan.Zero, 0, 0, 0, 0, 0, 0, 0, 0, RealtimeTickPublisherFailure.None,
            "Joined replay actor delivery; no detached publication queue.")
        : _bounded?.GetSnapshot()
        ?? new(false, IsRunning, false, false, false, _capacity,
            (int)Math.Min(int.MaxValue, Math.Max(0, Interlocked.Read(ref _pending))), 0,
            TimeSpan.Zero, TimeSpan.Zero, 0, 0, 0, 0, 0, 0, 0, 0,
            RealtimeTickPublisherFailure.None,
            "Live publisher has a bounded, waiting channel; Stage 3 policy is disabled.");

    /// <summary>Resolves the realtime actor producer and starts the publication worker.</summary>
    /// <returns>An awaitable that completes when the operation finishes.</returns>
    public ValueTask StartAsync() => StartAsync(CancellationToken.None);

    /// <summary>Resolves the realtime actor producer and starts the publication worker.</summary>
    /// <param name="cancellationToken">The token used to cancel the operation.</param>
    /// <returns>An awaitable that completes when the operation finishes.</returns>
    public async ValueTask StartAsync(CancellationToken cancellationToken)
    {
        if(_capture is not null){cancellationToken.ThrowIfCancellationRequested();Volatile.Write(ref _running,1);return;}
        if (_bounded is not null) { await _bounded.StartAsync(cancellationToken).ConfigureAwait(false); return; }
        await _lifecycle.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (IsRunning) return;
            // The primary realtime actor owns this Core NATS producer's lifecycle.
            // Resolve it only after actor-runtime registration has completed.
            _realtimeProducer = _supervisor.GetProducer(new ActorMailboxId(
                ActorType.Realtime,
                FuturesTickTradeDataChangedEvent.Actor));
            if (_joinedReplay) { Volatile.Write(ref _running, 1); return; }
            _channel = CreateChannel(_capacity);
            Interlocked.Exchange(ref _pending, 0);
            Volatile.Write(ref _running, 1);
            _worker = Task.Run(ProcessAsync, CancellationToken.None);
        }
        finally { _lifecycle.Release(); }
    }

    /// <summary>Admits the supplied event to the publication queue; completion does not imply downstream processing has finished.</summary>
    /// <param name="event">The market data event to publish.</param>
    /// <returns>An awaitable that completes when the event is admitted; downstream delivery and processing occur separately.</returns>
    public ValueTask PublishAsync(FuturesTickTradeDataChangedEvent @event)
        => PublishAsync(@event, CancellationToken.None);

    /// <summary>Admits the supplied event to the publication queue; completion does not imply downstream processing has finished.</summary>
    /// <param name="event">The market data event to publish.</param>
    /// <param name="cancellationToken">The token used to cancel the operation.</param>
    /// <returns>An awaitable that completes when the event is admitted; downstream delivery and processing occur separately.</returns>
    public ValueTask PublishAsync(
        FuturesTickTradeDataChangedEvent @event,
        CancellationToken cancellationToken)
    {
        PrepareJoinedOrigin(@event, cancellationToken);
        if(_capture is not null)return CaptureAsync(@event,cancellationToken);
        if (_bounded is not null) return _bounded.PublishAsync(@event, null, cancellationToken);
        EnsureRunning();
        return EnqueueAsync(
            new Publication(@event, null, cancellationToken), cancellationToken);
    }

    /// <summary>Admits the supplied event to the publication queue; completion does not imply downstream processing has finished.</summary>
    /// <param name="event">The market data event to publish.</param>
    /// <returns>An awaitable that completes when the event is admitted; downstream delivery and processing occur separately.</returns>
    public ValueTask PublishAsync(FuturesMarketPriceUpdatedRealtimeEvent @event)
        => PublishAsync(@event, CancellationToken.None);

    /// <summary>Admits the supplied event to the publication queue; completion does not imply downstream processing has finished.</summary>
    /// <param name="event">The market data event to publish.</param>
    /// <param name="cancellationToken">The token used to cancel the operation.</param>
    /// <returns>An awaitable that completes when the event is admitted; downstream delivery and processing occur separately.</returns>
    public async ValueTask PublishAsync(
        FuturesMarketPriceUpdatedRealtimeEvent @event,
        CancellationToken cancellationToken)
    {
        PrepareJoinedOrigin(@event, cancellationToken);
        if(_capture is not null){await FuturesItiOrderedIngress.PrepareSourceAsync(@event,cancellationToken).ConfigureAwait(false);await CaptureAsync(@event,cancellationToken).ConfigureAwait(false);await FuturesItiOrderedIngress.DeliverAsync(@event,cancellationToken).ConfigureAwait(false);return;}
        Exception? itiFailure = null;
        try { await FuturesItiOrderedIngress.DeliverAsync(@event, cancellationToken).ConfigureAwait(false); }
        catch (Exception error) when (!cancellationToken.IsCancellationRequested) { itiFailure = error; }
        if (_bounded is not null)
        {
            await _bounded.PublishAsync(@event, null, cancellationToken).ConfigureAwait(false);
        }
        else
        {
            EnsureRunning();
            ArgumentNullException.ThrowIfNull(@event);
            await EnqueueAsync(new Publication(@event, null, cancellationToken), cancellationToken).ConfigureAwait(false);
        }
        if (itiFailure is not null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(itiFailure).Throw();
    }

    /// <summary>Admits the supplied event to the publication queue; completion does not imply downstream processing has finished.</summary>
    /// <param name="event">The market data event to publish.</param>
    /// <returns>An awaitable that completes when the event is admitted; downstream delivery and processing occur separately.</returns>
    public ValueTask PublishAsync(FuturesTradeReplayBatchRealtimeEvent @event) =>
        PublishAsync(@event, CancellationToken.None);

    /// <summary>Admits the supplied event to the publication queue; completion does not imply downstream processing has finished.</summary>
    /// <param name="event">The market data event to publish.</param>
    /// <param name="cancellationToken">The token used to cancel the operation.</param>
    /// <returns>An awaitable that completes when the event is admitted; downstream delivery and processing occur separately.</returns>
    public async ValueTask PublishAsync(
        FuturesTradeReplayBatchRealtimeEvent @event,
        CancellationToken cancellationToken)
    {
        PrepareJoinedOrigin(@event, cancellationToken);
        if(_capture is not null){await FuturesItiOrderedIngress.PrepareSourceAsync(@event,cancellationToken).ConfigureAwait(false);await CaptureAsync(@event,cancellationToken).ConfigureAwait(false);await FuturesItiOrderedIngress.DeliverReplayAsync(@event,cancellationToken).ConfigureAwait(false);return;}
        Exception? itiFailure = null;
        try { await FuturesItiOrderedIngress.DeliverReplayAsync(@event, cancellationToken).ConfigureAwait(false); }
        catch (Exception error) when (!cancellationToken.IsCancellationRequested) { itiFailure = error; }
        if (_bounded is not null) await _bounded.PublishAsync(@event, null, cancellationToken).ConfigureAwait(false);
        else
        {
            EnsureRunning();
            ArgumentNullException.ThrowIfNull(@event);
            await EnqueueAsync(new Publication(@event, null, cancellationToken), cancellationToken).ConfigureAwait(false);
        }
        if (itiFailure is not null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(itiFailure).Throw();
    }

    /// <summary>Admits the supplied event to the publication queue; completion does not imply downstream processing has finished.</summary>
    /// <param name="event">The market data event to publish.</param>
    /// <returns>An awaitable that completes when the event is admitted; downstream delivery and processing occur separately.</returns>
    public ValueTask PublishAsync(FuturesSessionStatisticsUpdatedRealtimeEvent @event)
        => PublishAsync(@event, CancellationToken.None);

    /// <summary>Admits the supplied event to the publication queue; completion does not imply downstream processing has finished.</summary>
    /// <param name="event">The market data event to publish.</param>
    /// <param name="cancellationToken">The token used to cancel the operation.</param>
    /// <returns>An awaitable that completes when the event is admitted; downstream delivery and processing occur separately.</returns>
    public ValueTask PublishAsync(
        FuturesSessionStatisticsUpdatedRealtimeEvent @event,
        CancellationToken cancellationToken)
    {
        PrepareJoinedOrigin(@event, cancellationToken);
        if(_capture is not null)return CaptureAsync(@event,cancellationToken);
        if (_bounded is not null) return _bounded.PublishAsync(@event, null, cancellationToken);
        EnsureRunning();
        ArgumentNullException.ThrowIfNull(@event);
        return EnqueueAsync(
            new Publication(@event, null, cancellationToken), cancellationToken);
    }

    /// <summary>Admits the supplied event to the publication queue; completion does not imply downstream processing has finished.</summary>
    /// <param name="event">The market data event to publish.</param>
    /// <param name="lease">The buffer lease associated with the quote publication.</param>
    /// <returns>An awaitable that completes when the event is admitted; downstream delivery and processing occur separately.</returns>
    public async ValueTask PublishAsync(FuturesTickQuoteDataChangedEvent @event, ITickQuoteBufferLease lease)
        => await PublishAsync(@event, lease, CancellationToken.None).ConfigureAwait(false);

    /// <summary>Admits the supplied event to the publication queue; completion does not imply downstream processing has finished.</summary>
    /// <param name="event">The market data event to publish.</param>
    /// <param name="lease">The buffer lease associated with the quote publication.</param>
    /// <param name="cancellationToken">The token used to cancel the operation.</param>
    /// <returns>An awaitable that completes when the event is admitted; downstream delivery and processing occur separately.</returns>
    public async ValueTask PublishAsync(
        FuturesTickQuoteDataChangedEvent @event,
        ITickQuoteBufferLease lease,
        CancellationToken cancellationToken)
    {
        PrepareJoinedOrigin(@event, cancellationToken);
        ArgumentNullException.ThrowIfNull(@event);
        EnsureRunning();
        ArgumentNullException.ThrowIfNull(lease);
        if (!ReferenceEquals(@event.QuoteData.Buffer, lease.Buffer) ||
            @event.QuoteCount != @event.QuoteData.Count ||
            lease.Count != @event.QuoteCount ||
            @event.QuoteCount is 0 or > FuturesTickQuoteDataSegment.MaximumCount)
            throw new ArgumentException("The quote event does not describe the supplied active buffer lease.", nameof(@event));
        if(_capture is not null){await CaptureAsync(@event,cancellationToken).ConfigureAwait(false);lease.Dispose();return;}
        if (_bounded is not null)
        {
            await _bounded.PublishAsync(@event, lease, cancellationToken).ConfigureAwait(false);
            return;
        }
        await EnqueueAsync(
            new Publication(@event, lease, cancellationToken), cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Closes queue admission and waits for the publication worker to stop.</summary>
    /// <returns>An awaitable that completes when the operation finishes.</returns>
    public ValueTask StopAsync() => StopAsync(CancellationToken.None);

    /// <summary>Closes queue admission and waits for the publication worker to stop.</summary>
    /// <param name="cancellationToken">The token used to cancel the operation.</param>
    /// <returns>An awaitable that completes when the operation finishes.</returns>
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1031", Justification = "Realtime supervision boundary records every transport failure and preserves lease cleanup or retirement; arbitrary provider failures must be contained.")]
    public async ValueTask StopAsync(CancellationToken cancellationToken)
    {
        if(_capture is not null){Volatile.Write(ref _running,0);return;}
        if (_bounded is not null) { await _bounded.StopAsync(cancellationToken).ConfigureAwait(false); return; }
        await _lifecycle.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_joinedReplay)
            {
                Volatile.Write(ref _running, 0);
                await _joinedDelivery.WaitAsync(cancellationToken).ConfigureAwait(false);
                try { _realtimeProducer = null; }
                finally { _joinedDelivery.Release(); }
                return;
            }
            if (_channel is null) return;
            _channel.Writer.TryComplete();
            Exception? failure = null;
            try
            {
                if (_worker is not null)
                    await _worker.WaitAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (Exception exception)
            {
                failure = exception;
            }
            _worker = null;
            _channel = null;
            Interlocked.Exchange(ref _pending, 0);
            Volatile.Write(ref _running, 0);
            _realtimeProducer = null;
            if (failure is not null) throw failure;
        }
        finally { _lifecycle.Release(); }
    }

    private async Task ProcessAsync()
    {
        var channel = _channel!;
        try
        {
            await foreach (var publication in channel.Reader.ReadAllAsync().ConfigureAwait(false))
            {
                Interlocked.Decrement(ref _pending);
                try
                {
                    if (publication.CancellationToken.IsCancellationRequested)
                        continue;
                    await SendPublicationAsync(publication).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (publication.CancellationToken.IsCancellationRequested)
                {
                    // A fenced dataset generation must not fault the shared publisher worker.
                }
                finally
                {
                    publication.DisposeLease();
                }
            }
        }
        catch (Exception exception)
        {
            channel.Writer.TryComplete(exception);
            while (channel.Reader.TryRead(out var pending))
            {
                Interlocked.Decrement(ref _pending);
                pending.DisposeLease();
            }
            Volatile.Write(ref _running, 0);
            throw;
        }
    }

    private async ValueTask SendPublicationAsync(Publication publication)
    {
        switch (publication.Event)
        {
            case FuturesTickTradeDataChangedEvent trade:
                await _realtimeProducer!.SendAsync<FuturesTickTradeDataChangedEvent, TickDataEntityId>(trade.Subject, trade, publication.CancellationToken).ConfigureAwait(false); break;
            case FuturesTickQuoteDataChangedEvent quote:
                await _realtimeProducer!.SendAsync<FuturesTickQuoteDataChangedEvent, TickDataEntityId>(quote.Subject, quote, publication.CancellationToken).ConfigureAwait(false); break;
            case FuturesMarketPriceUpdatedRealtimeEvent price:
                await _realtimeProducer!.SendAsync<FuturesMarketPriceUpdatedRealtimeEvent, TickDataEntityId>(price.Subject, price, publication.CancellationToken).ConfigureAwait(false); break;
            case FuturesTradeReplayBatchRealtimeEvent replay:
                await _realtimeProducer!.SendAsync<FuturesTradeReplayBatchRealtimeEvent, TickDataEntityId>(replay.Subject, replay, publication.CancellationToken).ConfigureAwait(false); break;
            case FuturesSessionStatisticsUpdatedRealtimeEvent statistics:
                await _realtimeProducer!.SendAsync<FuturesSessionStatisticsUpdatedRealtimeEvent, FuturesEodDataId>(statistics.Subject, statistics, publication.CancellationToken).ConfigureAwait(false); break;
            default: throw new InvalidDataException("Unsupported tick publication type.");
        }
    }

    public async ValueTask PublishBatchAsync(IReadOnlyList<IEvent> sources,bool recovered,CancellationToken token)
    {
        EnsureRunning();if(_capture is null)throw new InvalidOperationException("Source groups require confirmed capture.");
        if(sources.Count is <1 or >64)throw new InvalidDataException("Source group is outside bounds.");
        var prices=sources.OfType<FuturesMarketPriceUpdatedRealtimeEvent>().ToArray();
        if(sources.Any(source=>source is FuturesTradeReplayBatchRealtimeEvent)||prices.Any(price=>price.VwapCheckpoint is not null))
            throw new InvalidDataException("Replay and checkpoint controls are ordered single-source barriers.");
        if(recovered){foreach(var price in prices)await FuturesItiOrderedIngress.ValidateRecoveredAsync(price,token).ConfigureAwait(false);}
        else await FuturesItiOrderedIngress.PrepareBatchAsync(prices,token).ConfigureAwait(false);
        var publications=new RealtimeSourcePublication[sources.Count];
        for(var index=0;index<sources.Count;index++)
        {
            var source=sources[index];var (dataset,generation)=source switch
            {
                FuturesMarketPriceUpdatedRealtimeEvent value=>(value.SourceDataset,value.SourceGenerationId),
                FuturesTickTradeDataChangedEvent value=>(value.SourceDataset,value.SourceGenerationId),
                FuturesTickQuoteDataChangedEvent value=>(value.SourceDataset,value.SourceGenerationId),
                FuturesSessionStatisticsUpdatedRealtimeEvent value=>(value.SourceDataset,value.SourceGenerationId),
                _=>throw new InvalidDataException("Unsupported source group event.")
            };
            publications[index]=new(source.Subject,source.Id,MessagePackSerializer.Serialize(source.GetType(),source,CaptureWire,token),MessageOrigins.Get(source),dataset,generation);
        }
        Interlocked.Add(ref _pending,sources.Count);
        try
        {
            var receipts=await _capture.CaptureBatchAsync(publications,token).ConfigureAwait(false);
            if(receipts.Count!=sources.Count||receipts.Where((receipt,index)=>receipt.SourceEventId!=sources[index].Id).Any())throw new InvalidDataException("Source group capture returned another identity/order.");
            Interlocked.Add(ref _captured,sources.Count);
            if(recovered){foreach(var price in prices)await FuturesItiOrderedIngress.DeliverRecoveredAsync(price,token).ConfigureAwait(false);}
            else await FuturesItiOrderedIngress.DeliverBatchAsync(prices,token).ConfigureAwait(false);
        }
        finally{Interlocked.Add(ref _pending,-sources.Count);}
    }

    public async ValueTask PublishRecoveredAsync(FuturesMarketPriceUpdatedRealtimeEvent source,CancellationToken token)
    {
        if(_capture is null)
        {
            if(!await FuturesItiOrderedIngress.ProveRecoveredAsync(source,token).ConfigureAwait(false))
                throw new IOException("Original retained ITI source has no exact committed input coverage; native ownership remains retained.");
            await PublishRecoveredCoreAsync(source,token).ConfigureAwait(false);return;
        }
        await FuturesItiOrderedIngress.ValidateRecoveredAsync(source,token).ConfigureAwait(false);
        await CaptureAsync(source,token).ConfigureAwait(false);
        await FuturesItiOrderedIngress.DeliverRecoveredAsync(source,token).ConfigureAwait(false);
    }
    public async ValueTask PublishRecoveredAsync(FuturesTradeReplayBatchRealtimeEvent source,CancellationToken token)
    {
        if(_capture is null)
        {
            if(!await FuturesItiOrderedIngress.ProveRecoveredAsync(source,token).ConfigureAwait(false))
                throw new IOException("Original retained replay source has no exact committed coverage; native ownership remains retained.");
            await PublishRecoveredCoreAsync(source,token).ConfigureAwait(false);return;
        }
        await FuturesItiOrderedIngress.ValidateRecoveredAsync(source,token).ConfigureAwait(false);
        await CaptureAsync(source,token).ConfigureAwait(false);
        await FuturesItiOrderedIngress.DeliverRecoveredReplayAsync(source,token).ConfigureAwait(false);
    }

    async ValueTask PublishRecoveredCoreAsync<TEvent>(TEvent source,CancellationToken token) where TEvent:class,IEvent
    {
        // The original ordered recipient is already positively proved. Never call normal
        // PublishAsync here: it samples current causal inputs and could regenerate a signal.
        EnsureRunning();
        if(_bounded is not null)await _bounded.PublishAsync(source,null,token).ConfigureAwait(false);
        else await EnqueueAsync(new Publication(source,null,token),token).ConfigureAwait(false);
    }

    private async ValueTask CaptureAsync<TEvent>(TEvent value,CancellationToken token) where TEvent:class,IEvent
    {
        EnsureRunning();ArgumentNullException.ThrowIfNull(value);
        var (dataset,generation)=(object)value switch
        {
            FuturesMarketPriceUpdatedRealtimeEvent c=>(c.SourceDataset,c.SourceGenerationId),
            FuturesTickTradeDataChangedEvent c=>(c.SourceDataset,c.SourceGenerationId),
            FuturesTickQuoteDataChangedEvent c=>(c.SourceDataset,c.SourceGenerationId),
            FuturesSessionStatisticsUpdatedRealtimeEvent c=>(c.SourceDataset,c.SourceGenerationId),
            FuturesTradeReplayBatchRealtimeEvent c=>(c.SourceDataset,c.SourceGenerationId),
            _=>(string.Empty,Guid.Empty)
        };
        // Legacy/native messages without an origin retain that absence across retries; never restamp retained bytes.
        var origin=MessageOrigins.Get(value);
        var payload=MessagePackSerializer.Serialize(value,CaptureWire,token);
        Interlocked.Increment(ref _pending);
        try
        {
            var receipt=await _capture!.CaptureAsync(new(value.Subject,value.Id,payload,origin,dataset,generation),token).ConfigureAwait(false);
            if(receipt.SourceEventId!=value.Id)throw new InvalidDataException("Durable realtime capture returned another source identity.");
            Interlocked.Increment(ref _captured);
        }
        finally {Interlocked.Decrement(ref _pending);}
    }

    private void EnsureRunning()
    {
        if (!IsRunning) throw new InvalidOperationException("The tick aggregation publisher is not running.");
    }

    private void PrepareJoinedOrigin(object value, CancellationToken token)
    {
        if (!_joinedReplay) return;
        EnsureRunning(); token.ThrowIfCancellationRequested();
        if (((TomasAI.IFM.Shared.Time.IMessageFrameClockIdentity)_clock).ReplayFrameId is null)
            throw new InvalidOperationException("REPLAY.TICK_PUBLICATION_REQUIRES_FRAME");
        MessageOrigins.Capture(value, _clock);
    }

    private async ValueTask EnqueueAsync(Publication publication, CancellationToken cancellationToken)
    {
        if (_joinedReplay)
        {
            if (((TomasAI.IFM.Shared.Time.IMessageFrameClockIdentity)_clock).ReplayFrameId is null)
                throw new InvalidOperationException("REPLAY.TICK_PUBLICATION_REQUIRES_FRAME");
            await _joinedDelivery.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                EnsureRunning(); cancellationToken.ThrowIfCancellationRequested();
                Interlocked.Increment(ref _pending);
                try
                {
                    MessageOrigins.Capture(publication.Event, _clock);
                    await SendPublicationAsync(publication).ConfigureAwait(false);
                    // A successful joined send transfers the buffer. On error
                    // the normal assembler retains its lease/identity for fencing.
                    publication.DisposeLease();
                }
                finally { Interlocked.Decrement(ref _pending); }
            }
            finally { _joinedDelivery.Release(); }
            return;
        }
        Interlocked.Increment(ref _pending);
        try
        {
            await _channel!.Writer.WriteAsync(publication, cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            Interlocked.Decrement(ref _pending);
            throw;
        }
    }

    private static Channel<Publication> CreateChannel(int capacity) =>
        Channel.CreateBounded<Publication>(new BoundedChannelOptions(capacity)
        {
            SingleReader = true,
            // One shared publisher receives ES and VX writes concurrently.
            SingleWriter = false,
            FullMode = BoundedChannelFullMode.Wait,
            AllowSynchronousContinuations = false
        });

    /// <summary>Asynchronously stops processing and releases the resources owned by this instance.</summary>
    /// <returns>An awaitable that completes when the operation finishes.</returns>
    public async ValueTask DisposeAsync()
    {
        if (_bounded is not null)
        {
            await _bounded.DisposeAsync().ConfigureAwait(false);
            _lifecycle.Dispose();
            return;
        }
        await StopAsync().ConfigureAwait(false);
        _lifecycle.Dispose();
    }

    /// <summary>Initializes a new Publication instance.</summary>
    /// <param name="event">The market data event to publish.</param>
    /// <param name="lease">The buffer lease associated with the quote publication.</param>
    /// <param name="cancellationToken">The token used to cancel the operation.</param>
    private sealed class Publication(
        object @event,
        ITickQuoteBufferLease? lease,
        CancellationToken cancellationToken)
    {
        private ITickQuoteBufferLease? _lease = lease;
        public object Event { get; } = @event;
        public CancellationToken CancellationToken { get; } = cancellationToken;
        /// <summary>Releases the publication&apos;s buffer lease once, preventing duplicate returns to the pool.</summary>
        public void DisposeLease() => Interlocked.Exchange(ref _lease, null)?.Dispose();
    }
}
