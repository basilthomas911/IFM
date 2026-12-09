using TomasAI.IFM.Application.MarketData.OperationsHealth;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using TomasAI.IFM.Application.MarketData.MarketOutlook;
using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Events;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.ViewModels;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;

namespace TomasAI.IFM.Domain.MarketData.Analytics.MarketOutlookSnapshot.Model.Processing;

/// <summary>
/// Publishes the newest Market Outlook to realtime consumers immediately and periodically replaces
/// the single durable row used to hydrate the next process. Intermediate display snapshots are
/// intentionally coalesced and are never replayed.
/// </summary>
public sealed class LatestMarketOutlookSnapshotPublisher(
    IDbContextFactory dbFactory,
    IActorSupervisor supervisor,
    MarketOutlookSnapshotPersistencePolicy persistencePolicy,
    ILogger<LatestMarketOutlookSnapshotPublisher> logger, LivePipelineEvidence? healthEvidence = null,
    IReplayClockBinding? replayBinding = null, IReplayDurableEffectTracker? replayEffects = null)
    : BackgroundService, IMarketOutlookSnapshotPublisher
{
    sealed record PendingSnapshot(MarketOutlookReadModel Snapshot, long Sequence);

    readonly System.Threading.Lock gate = new();
    readonly Dictionary<MarketOutlookEntityId, PendingSnapshot> pending = [];
    readonly SemaphoreSlim flushGate = new(1, 1);
    IActorProducer? producer;
    long sequence;
    int disposed;

    /// <summary>Releases the flush gate after the host has awaited StopAsync and its final bounded flush.</summary>
    public override void Dispose()
    {
        if (Interlocked.Exchange(ref disposed, 1) != 0) return;
        base.Dispose();
        flushGate.Dispose();
    }

    internal int PendingCount
    {
        get
        {
            lock (gate)
                return pending.Count;
        }
    }

    public async ValueTask PublishAsync(
        MarketOutlookUpdate update,
        MarketOutlookReadModel snapshot,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(update);
        ArgumentNullException.ThrowIfNull(snapshot);
        cancellationToken.ThrowIfCancellationRequested();

        var latest = snapshot with { SnapshotSource = persistencePolicy.SnapshotSource };
        if (replayBinding is null) QueueLatest(update.EntityId, latest);
        else
        {
            if (replayEffects is null) throw new InvalidOperationException("REPLAY.OUTLOOK.DURABLE_TRACKER_REQUIRED");
            // Replay cannot wait for a future physical timer while its frame is
            // draining. Persist the actual composed row inside this update's lease.
            var payload = MessagePack.MessagePackSerializer.Serialize(latest,
                MessagePack.MessagePackSerializerOptions.Standard.WithResolver(MessagePack.Resolvers.ContractlessStandardResolver.Instance)
                    .WithCompression(MessagePack.MessagePackCompression.Lz4BlockArray), cancellationToken: cancellationToken);
            var origin = MessageOrigins.ForPublication(latest, replayBinding.BusinessClock);
            var effect = replayEffects.PrepareEffect(origin, "MarketOutlookSnapshot/" + update.UpdateId.ToString("N"),
                Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(payload)));
            await dbFactory.MarketDataDb.UpsertMarketOutlookSnapshotAsync(latest, Interlocked.Increment(ref sequence), cancellationToken).ConfigureAwait(false);
            effect?.ConfirmCommitted();
            effect?.ConfirmDispatched();
            healthEvidence?.Record("Market Outlook storage", "ES", "Healthy", "Latest restart snapshot persisted.", latest.UpdatedAtUtc);
        }

        var commandId = update.UpdateId == Guid.Empty ? Guid.NewGuid() : update.UpdateId;
        var notification = new MarketOutlookSnapshotInsertedEvent
        {
            Subject = new ActorSubject(
                ActorType.Realtime,
                MarketOutlookSnapshotInsertedEvent.Actor,
                MarketOutlookSnapshotInsertedEvent.Verb,
                update.EntityId.Format()),
            Id = Guid.NewGuid(),
            EntityId = update.EntityId,
            CommandId = commandId,
            AggregateId = string.IsNullOrWhiteSpace(update.AggregateId)
                ? update.EntityId.Format()
                : update.AggregateId,
            EventSource = string.IsNullOrWhiteSpace(update.EventSource)
                ? nameof(LatestMarketOutlookSnapshotPublisher)
                : update.EventSource,

            MarketOutlook = latest
        };
        if (!notification.IsValid)
            throw new InvalidOperationException(
                $"Latest Market Outlook notification for {update.EntityId.Format()} is invalid.");

        if (replayBinding is not null) MessageOrigins.ForPublication(notification, replayBinding.BusinessClock);

        producer ??= supervisor.GetProducer(notification.Subject.ActorId);
        await producer.SendAsync<MarketOutlookSnapshotInsertedEvent, MarketOutlookEntityId>(
            notification.Subject,
            notification,
            cancellationToken).ConfigureAwait(false);
        healthEvidence?.Record("Market Outlook inputs", "ES", string.IsNullOrWhiteSpace(latest.MissingInputs) ? "Healthy" : "Degraded",
            string.IsNullOrWhiteSpace(latest.MissingInputs) ? "Required snapshot inputs are available." : latest.MissingInputs, latest.UpdatedAtUtc);
        healthEvidence?.Record("Market Outlook publication", "ES", "Healthy", "Latest composed snapshot published.", latest.UpdatedAtUtc);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (replayBinding is not null)
        {
            try { await Task.Delay(Timeout.InfiniteTimeSpan, TimeProvider.System, stoppingToken).ConfigureAwait(false); }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
            return;
        }
        var interval = persistencePolicy.PersistenceInterval;
        if (interval <= TimeSpan.Zero)
            throw new InvalidOperationException("Market Outlook persistence interval must be positive.");

        using var timer = new PeriodicTimer(interval);
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false))
                await FlushPendingAsync(stoppingToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Normal host shutdown. StopAsync performs one final bounded flush.
        }
    }

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        // Failed host startup can dispose services before a later rollback StopAsync.
        if (Volatile.Read(ref disposed) != 0) return;
        await base.StopAsync(cancellationToken).ConfigureAwait(false);
        using var finalFlush = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        finalFlush.CancelAfter(TimeSpan.FromSeconds(5));
        try
        {
            await FlushPendingAsync(finalFlush.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (finalFlush.IsCancellationRequested)
        {
            global::TomasAI.IFM.Domain.MarketData.Analytics.ActorLifecycleDiagnosticLog.Write23(logger, null, PendingCount);
        }
    }
[System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1031", Justification = "This actor/service boundary records the exception and contains the failure according to its existing lifecycle or message contract.")] 
    internal async Task FlushPendingAsync(CancellationToken cancellationToken = default)
    {
        await flushGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            PendingSnapshot[] batch;
            lock (gate)
            {
                batch = pending.Values.ToArray();
                pending.Clear();
            }

            foreach (var item in batch)
            {
                try
                {
                    await dbFactory.MarketDataDb.UpsertMarketOutlookSnapshotAsync(
                        item.Snapshot,
                        item.Sequence,
                        cancellationToken).ConfigureAwait(false);
                    healthEvidence?.Record("Market Outlook storage", "ES", "Healthy", "Latest restart snapshot persisted.", item.Snapshot.UpdatedAtUtc);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    Requeue(item);
                    throw;
                }
                catch (Exception exception)
                {
                    healthEvidence?.Record("Market Outlook storage", "ES", "Degraded", exception.Message);
                    Requeue(item);
                    global::TomasAI.IFM.Domain.MarketData.Analytics.ActorLifecycleDiagnosticLog.Write22(logger, exception, item.Snapshot.ContractId, item.Snapshot.ValueDate);
                }
            }
        }
        finally
        {
            flushGate.Release();
        }
    }

    void QueueLatest(MarketOutlookEntityId entityId, MarketOutlookReadModel snapshot)
    {
        var item = new PendingSnapshot(snapshot, Interlocked.Increment(ref sequence));
        lock (gate)
        {
            if (!pending.TryGetValue(entityId, out var existing)
                || snapshot.UpdatedAtUtc >= existing.Snapshot.UpdatedAtUtc)
                pending[entityId] = item;
        }
    }

    void Requeue(PendingSnapshot item)
    {
        var entityId = new MarketOutlookEntityId(item.Snapshot.ContractId, item.Snapshot.ValueDate);
        lock (gate)
        {
            if (!pending.TryGetValue(entityId, out var existing)
                || item.Sequence > existing.Sequence)
                pending[entityId] = item;
        }
    }
}
