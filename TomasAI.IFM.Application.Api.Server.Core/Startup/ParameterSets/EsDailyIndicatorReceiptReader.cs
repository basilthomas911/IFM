using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Commands;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Common;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Events;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.FuturesTradeSessionBarSignal;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventSourcing;

namespace TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;

/// <summary>Read-only incremental receipt cache. Source actor admission independently verifies each copied receipt.</summary>
public sealed class EsDailyIndicatorReceiptReader(IEventSourceActorDbContext source) : IDisposable
{
    sealed record Receipt(long EventId, long StreamVersion, IEvent Fact);
    sealed class StreamCache { public long Head; public long LastRead; public readonly List<Receipt> Receipts = []; }
    readonly Dictionary<string, StreamCache> streams = new(StringComparer.Ordinal);
    sealed record ProvenCohort(EsDailyIndicatorEvidence Evidence, EsDailyIndicatorLineage.Proof Proof);
    readonly Dictionary<(string Contract, DateOnly Date, Guid Ema, long Atr), ProvenCohort> cohorts = [];
    public EsDailyIndicatorLineage.Proof? LastQualifiedLineage { get; private set; }
    readonly SemaphoreSlim serial = new(1, 1);
    long reads;
    bool disposed;
    public void Dispose() { if (disposed) return; disposed = true; serial.Dispose(); }
    static long Ns(DateTimeOffset time) => (time.UtcTicks - DateTime.UnixEpoch.Ticks) * 100;
    static long Ns(DateTime time) => (time.Ticks - DateTime.UnixEpoch.Ticks) * 100;

    public async Task<EsDailyIndicatorEvidence> ReadAsync(GenerateFuturesItiSignalCommand original, CancellationToken token)
    {
        if (!original.InputsFrozen || (original.EsDailyInputs?.Observation ?? original.MorningObservation) is not { EmaObservationId: var emaObservation } frozen
            || emaObservation == Guid.Empty || (original.EsDailyInputs?.Atr ?? original.DailyAtr) is not { } frozenAtr)
            throw new InvalidOperationException("ES_DAILY.ORIGINAL_CAUSAL_INDICATORS_REQUIRED");
        var contract = original.ContractId; var date = original.ValueDate; var eventNs = frozen.EventTimestampNanoseconds;
        var atrDate = original.EsDailyInputs?.AtrValueDate is { } owner && owner != default ? owner : date;
        var key = (contract, date, emaObservation, frozenAtr.SourceSequence);
        await serial.WaitAsync(token).ConfigureAwait(false);
        try
        {
            if (cohorts.TryGetValue(key, out var cached))
            {
                var current = cached.Evidence;
                if (current.PublishedNs > eventNs || frozen.EmaBarEndUtc is not { } frozenEnd
                    || frozen.EmaPublishedAtUtc is not { } frozenPublished || current.BarEndNs != Ns(frozenEnd)
                    || !SameCapturedNanoseconds(current.PublishedNs, Math.Max(Ns(frozenPublished), Ns(frozenAtr.CalculatedAtUtc)))
                    || current.Ema20 != (double?)frozen.Ema20 || current.Ema50 != (double?)frozen.Ema50
                    || current.Ema200 != (double?)frozen.Ema200 || current.Atr14 != frozenAtr.Value)
                    throw new InvalidOperationException("ES_DAILY.ORIGINAL_CAUSAL_INDICATORS_CHANGED");
                LastQualifiedLineage = cached.Proof;
                return current;
            }
            var atrStream = new ActorSubject(ActorType.Command, GenerateFuturesAtrSignalCommand.Actor, GenerateFuturesAtrSignalCommand.Verb,
                new FuturesAtrSignalEntityId(contract, atrDate, TimeFrameType.FiveMinutes, 14).Format()).StreamId;
            var ema = new List<Receipt>();
            foreach (var emaOwner in EmaOwnerCandidates(contract))
            {
                var stream = new ActorSubject(ActorType.Command, GenerateFuturesEmaSignalCommand.Actor, GenerateFuturesEmaSignalCommand.Verb, emaOwner.Format()).StreamId;
                var cache = await RefreshAsync(stream, token).ConfigureAwait(false);
                if (!cache.Receipts.Any(value => value.Fact is FuturesEmaSignalGeneratedEvent e
                    && e.FuturesEmaSignal.Metadata.ObservationId.Value == emaObservation))
                    await RestoreExactAsync(stream, cache, fact => fact is FuturesEmaSignalGeneratedEvent e
                        && e.FuturesEmaSignal.Metadata.ObservationId.Value == emaObservation, token).ConfigureAwait(false);
                ema.AddRange(cache.Receipts);
            }
            var atr = await RefreshAsync(atrStream, token).ConfigureAwait(false);
            if (!atr.Receipts.Any(value => value.Fact is FuturesAtrSignalGeneratedEvent a
                && a.FuturesAtrSignal.Metadata?.SourceSequence == frozenAtr.SourceSequence))
                await RestoreExactAsync(atrStream, atr, fact => fact is FuturesAtrSignalGeneratedEvent a
                    && a.FuturesAtrSignal.Metadata?.SourceSequence == frozenAtr.SourceSequence, token).ConfigureAwait(false);
            foreach (var er in ema.OrderByDescending(value => value.StreamVersion))
            {
                if (er.Fact is not FuturesEmaSignalGeneratedEvent e || e.FuturesEmaSignal is not { IsWarm: true, IsProvisional: false } stack
                    || stack.Metadata is not { IsValid: true } em || stack.Ema20 is not { } e20 || stack.Ema50 is not { } e50
                    || stack.Ema200 is not { } e200 || !e.Observation.IsComplete || !e.Observation.IsValid
                    || em.ContractId != contract || em.TimeFrame != TimeFrameType.FiveMinutes || Ns(e.Observation.IntervalEndUtc) > eventNs
                    || em.ObservationId.Value != emaObservation || e.Observation.IntervalEndUtc.UtcDateTime != frozen.EmaBarEndUtc
                    || frozen.EmaPublishedAtUtc is not { } publishedAt || !SameCapturedTime(em.CalculatedAtUtc.UtcDateTime, publishedAt)
                    || e20 != frozen.Ema20 || e50 != frozen.Ema50 || e200 != frozen.Ema200) continue;
                foreach (var ar in atr.Receipts.OrderByDescending(value => value.StreamVersion))
                {
                    if (ar.Fact is not FuturesAtrSignalGeneratedEvent a || a.FuturesAtrSignal is not
                        { IsWarm: true, PeriodLength: 14, TimePeriod: TimeFrameType.FiveMinutes, AtrValue: > 0 } range
                        || range.ContractId != contract || range.Metadata is not { IsValid: true } am
                        || range.AtrValue != frozenAtr.Value || am.SourceSequence != frozenAtr.SourceSequence
                        || !SameCapturedTime(am.MarketDataAsOfUtc.UtcDateTime, frozenAtr.ObservedAtUtc)
                        || !SameCapturedTime(am.CalculatedAtUtc.UtcDateTime, frozenAtr.CalculatedAtUtc)) continue;
                    var published = Math.Max(Ns(em.CalculatedAtUtc), Ns(am.CalculatedAtUtc));
                    var end = Ns(e.Observation.IntervalEndUtc);
                    if (published > eventNs || published < end || end <= 0 || !double.IsFinite(range.AtrValue)) continue;
                    var lineage = await EsDailyIndicatorLineage.ReadAsync(source, e, a, token).ConfigureAwait(false);
                    if (lineage is null) continue;
                    var evidence = new EsDailyIndicatorEvidence { EmaEventId = e.Id, EmaEventLogId = er.EventId,
                        AtrEventId = a.Id, AtrEventLogId = ar.EventId, BarEndNs = end, PublishedNs = published,
                        Ema20 = (double)e20, Ema50 = (double)e50, Ema200 = (double)e200, Atr14 = range.AtrValue };
                    cohorts[key] = new(evidence, lineage); LastQualifiedLineage = lineage;
                    while (cohorts.Count > 64) cohorts.Remove(cohorts.Keys.OrderBy(value => value.Date).First());
                    return evidence;
                }
            }
            throw new InvalidOperationException("ES_DAILY.CAUSAL_INDICATOR_RECEIPTS_UNAVAILABLE");
        }
        finally { serial.Release(); }
    }

    /// <summary>Reads a genuine completed five-minute ATR available at the actual fill; never substitutes the entry signal ATR.</summary>
    public async Task<EsDailyIndicatorEvidence> ReadFillAtrAsync(string contract, DateOnly ownerDate, long actualFillNs, CancellationToken token)
    {
        if (string.IsNullOrWhiteSpace(contract) || ownerDate == default || actualFillNs <= 0)
            throw new InvalidDataException("ES_DAILY.FILL_ATR.EXPLICIT_CUT_REQUIRED");
        var owner = new FuturesAtrSignalEntityId(contract, ownerDate, TimeFrameType.FiveMinutes, 14);
        var stream = new ActorSubject(ActorType.Command, GenerateFuturesAtrSignalCommand.Actor, GenerateFuturesAtrSignalCommand.Verb, owner.Format()).StreamId;
        await serial.WaitAsync(token).ConfigureAwait(false);
        try
        {
            var cache = await RefreshAsync(stream, token).ConfigureAwait(false);
            EsDailyIndicatorEvidence? Select(IEnumerable<Receipt> rows) => rows
                .Select(row => row.Fact is FuturesAtrSignalGeneratedEvent fact ? CompletedFillAtr(fact, row.EventId, owner, actualFillNs) : null)
                .Where(value => value is not null).OrderByDescending(value => value!.BarEndNs)
                .ThenByDescending(value => value!.PublishedNs).ThenByDescending(value => value!.AtrEventLogId).FirstOrDefault();
            var candidate = Select(cache.Receipts);
            // Later monitoring may revisit an old fill after cache eviction. Read the original captured head, rather than latest data.
            if (candidate is null)
            {
                var original = await source.ReadAggregateCheckpointWindowAsync(stream, stream + ".EsDailyFillAtrRead", token,
                    through: cache.Head, maximumCheckpointRevision: 0, replayAfter: 0).ConfigureAwait(false);
                candidate = Select(original.Rows.Where(row => row.Event is not null)
                    .Select(row => new Receipt(row.Event!.EventVersion, row.Event.StreamVersion, row.Event.ToDomainEvent())));
            }
            return candidate ?? throw new InvalidOperationException("ES_DAILY.FILL_ATR.COMPLETED_RECEIPT_UNAVAILABLE");
        }
        finally { serial.Release(); }
    }

    internal static EsDailyIndicatorEvidence? CompletedFillAtr(FuturesAtrSignalGeneratedEvent fact, long eventLogId,
        FuturesAtrSignalEntityId owner, long actualFillNs)
    {
        var range = fact.FuturesAtrSignal;
        // Normal ATR events carry their authoritative persisted numeric EventId; their optional payload Guid may be empty.
        if (eventLogId <= 0 || fact.EventId != eventLogId || fact.EntityId != owner || range is not
            { IsWarm: true, PeriodLength: 14, TimePeriod: TimeFrameType.FiveMinutes, AtrValue: > 0 }
            || range.EntityId != owner || !double.IsFinite(range.AtrValue) || range.Metadata is not { IsValid: true } metadata
            || metadata.ContractId != owner.ContractId || metadata.TimeFrame != TimeFrameType.FiveMinutes
            || metadata.MarketSeriesIdentity != MarketSeriesIdentity.ForContract(owner.ContractId)
            || fact.FuturesAtrCheckpoint is not { PeriodLength: 14, CurrentAtr: > 0 } checkpoint
            || checkpoint.LastObservationId.Value == Guid.Empty || checkpoint.LastObservationId != metadata.ObservationId
            || checkpoint.LastSourceSequence != metadata.SourceSequence || checkpoint.LastMarketEventUtc != metadata.MarketDataAsOfUtc
            || (double)checkpoint.CurrentAtr.Value != range.AtrValue || checkpoint.LastIntervalEndUtc.Offset != TimeSpan.Zero
            || checkpoint.LastObservationId != FuturesTradeSessionBarId.Create(metadata.MarketSeriesIdentity, TimeFrameType.FiveMinutes,
                checkpoint.LastIntervalEndUtc, checkpoint.LastSourceSequence)) return null;
        var origin=MessageOrigins.Get(fact);if(origin is null)return null;
        var end = Ns(checkpoint.LastIntervalEndUtc); var published = Math.Max(Ns(metadata.CalculatedAtUtc),Ns(origin.OriginatedAtUtc));
        if (end <= 0 || end % 300_000_000_000L != 0 || published < end || published > actualFillNs || end > actualFillNs
            || metadata.MarketDataAsOfUtc > checkpoint.LastIntervalEndUtc) return null;
        return new EsDailyIndicatorEvidence { AtrEventId = fact.Id, AtrEventLogId = eventLogId,
            BarEndNs = end, PublishedNs = published, Atr14 = range.AtrValue };
    }
    // PostgreSQL indicator projections retain microseconds; immutable event facts
    // retain CLR ticks. Compare that exact projection, never a general tolerance.
    internal static bool SameCapturedTime(DateTime actual, DateTime captured)
        => actual == captured || actual.Ticks - actual.Ticks % TimeSpan.TicksPerMicrosecond == captured.Ticks;
    static bool SameCapturedNanoseconds(long actual, long captured) => actual == captured || actual - actual % 1000 == captured;
    internal static IEnumerable<FuturesTradeSessionBarEntityId> EmaOwnerCandidates(string contract)
    {
        yield return new(MarketSeriesIdentity.ForContract(contract), TimeFrameType.FiveMinutes);
        if (contract.StartsWith("ES", StringComparison.Ordinal))
            yield return new(MarketSeriesIdentity.ForFuturesSeries(new("ES", "calendar-front", "unadjusted", 1)), TimeFrameType.FiveMinutes);
    }

    async Task RestoreExactAsync(string stream, StreamCache cache, Func<IEvent, bool> match, CancellationToken token)
    {
        // Cache eviction is not loss of historical authority. Look up the exact
        // frozen identity at the already captured head, never substitute latest.
        var window = await source.ReadAggregateCheckpointWindowAsync(stream, stream + ".EsDailyReceiptRead", token,
            through: cache.Head, maximumCheckpointRevision: 0, replayAfter: 0).ConfigureAwait(false);
        foreach (var row in window.Rows)
            if (row.Event is { } value && value.ToDomainEvent() is { } fact && match(fact))
                cache.Receipts.Add(new(value.EventVersion, value.StreamVersion, fact));
        if (cache.Receipts.Count > 66) cache.Receipts.RemoveRange(0, cache.Receipts.Count - 66);
    }

    async Task<StreamCache> RefreshAsync(string stream, CancellationToken token)
    {
        if (!streams.TryGetValue(stream, out var cache))
        {
            if (streams.Count >= 64) streams.Remove(streams.MinBy(value => value.Value.LastRead).Key);
            streams.Add(stream, cache = new());
        }
        cache.LastRead = ++reads;
        var window = await source.ReadAggregateCheckpointWindowAsync(stream, stream + ".EsDailyReceiptRead", token,
            maximumCheckpointRevision: 0, replayAfter: cache.Head).ConfigureAwait(false);
        if (window.Head < cache.Head) throw new InvalidDataException("ES_DAILY.INDICATOR_SOURCE_HEAD_REGRESSED");
        foreach (var row in window.Rows)
            if (row.Event is { } value && value.ToDomainEvent() is { } fact
                && fact is FuturesEmaSignalGeneratedEvent or FuturesAtrSignalGeneratedEvent)
                cache.Receipts.Add(new(value.EventVersion, value.StreamVersion, fact));
        if (cache.Receipts.Count > 64) cache.Receipts.RemoveRange(0, cache.Receipts.Count - 64);
        cache.Head = window.Head;
        return cache;
    }
}

