using System.Collections.Immutable;
using Microsoft.Extensions.Logging;
using TomasAI.IFM.Application.EventProjector.Realtime;
using TomasAI.IFM.Application.EventProjector.Realtime.Contracts;
using TomasAI.IFM.Application.MarketData.OperationsHealth;
using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.TickAggregation;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.TickAggregation.Events;
using TomasAI.IFM.Domain.MarketData.Feed.TickAggregation.Realtime.Actor;

namespace TomasAI.IFM.Domain.MarketData.Feed.TickAggregation.Realtime.Projector;

/// <summary>
/// Stores normalized Databento trade and quote observations once and publishes
/// their realtime source/complete/fail lifecycle.
/// </summary>
public sealed class TickAggregationRealtimeProjector
    : BaseRealtimeProjector<TickAggregationRealtimeActor>
{
    TickStorageGenerationEvidence? generationEvidence;
    readonly object writerGate=new();
    INormalizedFuturesTickProjectionWriter? selectedWriter;
    bool writerSelectionSealed;
    readonly ImmutableArray<RealtimeProjectionDescriptor> _descriptors;

    /// <summary>Creates the production projector without opt-in recovery evidence.</summary>
    public TickAggregationRealtimeProjector(IDbContextFactory dbFactory,
        ILogger<TickAggregationRealtimeProjector> logger, LivePipelineEvidence healthEvidence)
        : this(dbFactory, logger, healthEvidence, null) { }

    /// <summary>Injects bounded generation evidence for isolated recovery qualification only.</summary>
    internal TickAggregationRealtimeProjector(IDbContextFactory dbFactory,
        ILogger<TickAggregationRealtimeProjector> logger, LivePipelineEvidence healthEvidence,
        TickStorageGenerationEvidence? generationEvidence) : base(logger)
    {
        ArgumentNullException.ThrowIfNull(dbFactory);
        ArgumentNullException.ThrowIfNull(healthEvidence);
        this.generationEvidence = generationEvidence;
        _descriptors =
        [
        Describe<
            FuturesTickTradeDataInsertedEvent,
            FuturesTickTradeDataInsertedCompleteEvent,
            FuturesTickTradeDataInsertedFailEvent,
            TickDataEntityId>((e, token) => PersistTradeAsync(e, dbFactory, healthEvidence,token)),
        Describe<
            FuturesTickQuoteDataInsertedEvent,
            FuturesTickQuoteDataInsertedCompleteEvent,
            FuturesTickQuoteDataInsertedFailEvent,
            TickDataEntityId>((e, token) => PersistQuoteAsync(e, dbFactory, healthEvidence,token))
        ];
    }

    /// <summary>Persists a normalized trade observation directly to TradeTickQuoteDb and records recovery evidence only after the write succeeds.</summary>
    async ValueTask PersistTradeAsync(FuturesTickTradeDataInsertedEvent e, IDbContextFactory dbFactory, LivePipelineEvidence healthEvidence,CancellationToken token)
    {
                try
                {
                    var writer=WriterForWrite();
                    if(writer is null)await dbFactory.TradeTickQuoteDb.InsertTickTradeDataAsync(e).ConfigureAwait(false);
                    else await writer.WriteTradeAsync(e,token).ConfigureAwait(false);
                    if (string.Equals(e.SourceDataset,e.Dataset,StringComparison.Ordinal) && e.SourceGenerationId != Guid.Empty)
                        Volatile.Read(ref this.generationEvidence)?.Record(e.SourceDataset, e.SourceGenerationId);
                    healthEvidence.Record(
                        "Tick storage",
                        e.EntityId.ContractId,
                        "Healthy",
                        "Durable trade tick write completed.",
                        DateTime.UtcNow);
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception exception)
                {
                    healthEvidence.Record(
                        "Tick storage",
                        e.EntityId.ContractId,
                        "Unhealthy",
                        $"Durable trade tick write failed ({exception.GetType().Name}).");
                    throw;
                }
    }

    /// <summary>Persists a normalized quote observation directly to TradeTickQuoteDb and records recovery evidence only after the write succeeds.</summary>
    async ValueTask PersistQuoteAsync(FuturesTickQuoteDataInsertedEvent e, IDbContextFactory dbFactory, LivePipelineEvidence healthEvidence,CancellationToken token)
    {
                try
                {
                    var writer=WriterForWrite();
                    if(writer is null)await dbFactory.TradeTickQuoteDb.InsertTickQuoteDataAsync(e).ConfigureAwait(false);
                    else await writer.WriteQuoteAsync(e,token).ConfigureAwait(false);
                    if (string.Equals(e.SourceDataset,e.Dataset,StringComparison.Ordinal) && e.SourceGenerationId != Guid.Empty)
                        Volatile.Read(ref this.generationEvidence)?.Record(e.SourceDataset, e.SourceGenerationId);
                    healthEvidence.Record(
                        "Tick storage",
                        e.EntityId.ContractId,
                        "Healthy",
                        "Durable quote tick write completed.",
                        DateTime.UtcNow);
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception exception)
                {
                    healthEvidence.Record(
                        "Tick storage",
                        e.EntityId.ContractId,
                        "Unhealthy",
                        $"Durable quote tick write failed ({exception.GetType().Name}).");
                    throw;
                }
    }

    public override string ActorName => TickAggregationRealtimeActor.ActorName;
    public override string ProjectorName => nameof(TickAggregationRealtimeProjector);

    /// <summary>Optional explicit owning-store binding before actor startup. Omission preserves the
    /// existing normal Scylla writer; replacement cannot redirect an already running source family.</summary>
    public void BindWriterBeforeStart(INormalizedFuturesTickProjectionWriter writer)
    {
        ArgumentNullException.ThrowIfNull(writer);
        lock(writerGate){if(writerSelectionSealed||selectedWriter is not null)throw new InvalidOperationException("TICK_STORAGE.WRITER_ALREADY_SELECTED_OR_STARTED");selectedWriter=writer;}
    }
    INormalizedFuturesTickProjectionWriter? WriterForWrite()
    {
        if(!Volatile.Read(ref writerSelectionSealed))lock(writerGate)writerSelectionSealed=true;
        return Volatile.Read(ref selectedWriter);
    }
    public override ValueTask StartAsync(TomasAI.IFM.Shared.EventModelActor.Contracts.IEventActorContext context,CancellationToken cancellationToken=default)
    {
        lock(writerGate)writerSelectionSealed=true;
        return base.StartAsync(context,cancellationToken);
    }

    /// <summary>Attaches one bounded recovery observer before candidate qualification starts.</summary>
    public void AttachRecoveryEvidence(TickStorageGenerationEvidence evidence)
    {
        ArgumentNullException.ThrowIfNull(evidence);
        if (Interlocked.CompareExchange(ref generationEvidence, evidence, null) is { } existing
            && !ReferenceEquals(existing, evidence))
            throw new InvalidOperationException("Tick-storage recovery evidence is already owned by another observer.");
    }
    public override IReadOnlyCollection<RealtimeProjectionDescriptor> ProjectionDescriptors =>
        _descriptors;
}
