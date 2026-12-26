using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Commands;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;

namespace TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;

/// <summary>Awaited handoff of original, frozen native trades to an explicitly activated session owner.</summary>
public sealed partial class EsDailyNativeSessionIngress(IActorSupervisor supervisor, IActorService actors, EsDailyIndicatorReceiptReader indicators, TimeProvider clock,
    EsDailyInputRecoveryJournal? recovery = null, EsDailySourceReadStore? sessions = null,EsDailyPaperOwner? paper = null)
{
    /// <summary>Explicit immutable opt-in; legacy source framing remains unchanged by default.</summary>
    public bool CaptureSelectedExitFacts { get; init; }
    readonly System.Collections.Concurrent.ConcurrentDictionary<(string Contract, DateOnly Date, Guid Ema, long Atr), string> unresolved = new();
    public async Task<ObserveEsDailyFramesCommand> ForwardAsync(EsDailySessionEntityId session, Guid sourceEpoch,
        IReadOnlyList<GenerateFuturesItiSignalCommand> sources, CancellationToken token, bool entriesEnabled = true,
        EsDailySessionDefinition? owner = null, bool hasExposure = false)
    {
        if (!ActorSystemBootstrap.For(supervisor).BusinessIsActive)
            throw new InvalidOperationException("ES_DAILY.APPLICATION_NOT_ACTIVE");
        if (sources.Count is < 1 or > 64) throw new ArgumentException("ES_DAILY.NATIVE_BATCH_INVALID", nameof(sources));
        var automatic = recovery?.Enabled == true && clock is not TomasAI.IFM.Shared.Time.IMessageClockIdentity;
        if (automatic && sessions is not null && owner?.NativeCursor is { } previous
            && sources[0].SourceCursor is { } incoming && previous.Epoch != incoming.Epoch)
        {
            var sourceOwner = TomasAI.IFM.Domain.MarketData.Analytics.FuturesItiSignal.Command.Actor.FuturesItiLocalCommandEndpoint.Current
                ?? throw new InvalidOperationException("ES_DAILY.NATIVE_SOURCE_OWNER_REQUIRED");
            var descriptor = new GenerateFuturesItiSignalCommand(session.Contract, session.Date,
                TomasAI.IFM.Domain.MarketData.Analytics.Shared.TimeFrameType.Daily, DateTime.UnixEpoch, 0, 0);
            var stream = new ActorSubject(ActorType.Command, GenerateFuturesItiSignalCommand.Actor,
                GenerateFuturesItiSignalCommand.Verb, descriptor.EntityId.Format()).StreamId;
            while (true)
            {
                var tail = await sourceOwner.ReadProcessedEpochTailAsync(stream, previous.Epoch, previous.LastOrdinal, incoming.Epoch, token).ConfigureAwait(false);
                if (tail.Count == 0) break;
                await ForwardAsync(session, sourceEpoch, tail, token, false, owner, hasExposure).ConfigureAwait(false);
                owner = await sessions.SessionAsync(session, token).ConfigureAwait(false)
                    ?? throw new InvalidOperationException("ES_DAILY.RECOVERY_SESSION_MISSING");
                if (owner.NativeCursor is not { } restored || restored.Epoch != previous.Epoch
                    || restored.LastOrdinal != tail[^1].SourceCursor!.Ordinal)
                    throw new InvalidOperationException("ES_DAILY.ORIGINAL_EPOCH_TAIL_NOT_COMMITTED");
                previous = restored;
            }
        }
        var committedOriginal = sources[0].SourceCursor is { } first && sources[^1].SourceCursor is { } last
            && owner?.Operations.Any(operation => operation.CommandId == EsDailyNativeCommandFactory.BatchIdentity(session, first, last)) == true;
        var catchup = CanCatchUpWithoutEntries(automatic, hasExposure || owner?.CapacityDecisionId is not null, committedOriginal,
            sources.Any(source => clock.GetUtcNow().UtcDateTime - source.Timestamp > TimeSpan.FromSeconds(15)));
        var unavailable = catchup || automatic && (recovery!.Contains(sources) || sources.Any(source => source.EsDailyInputs is null))
            || sources.Any(source => (source.EsDailyInputs?.Observation ?? source.MorningObservation) is not { EmaObservationId: var id }
            || id == Guid.Empty || (source.EsDailyInputs?.Atr ?? source.DailyAtr) is null);
        var evidence = new EsDailyIndicatorEvidence[sources.Count];
        for (var index = 0; index < sources.Count && !unavailable; index++)
        {
            var source = sources[index];
            var key = (source.ContractId, source.ValueDate, (source.EsDailyInputs?.Observation ?? source.MorningObservation)!.EmaObservationId,
                (source.EsDailyInputs?.Atr ?? source.DailyAtr)!.SourceSequence);
            try
            {
                if (automatic && unresolved.ContainsKey(key) && clock.GetUtcNow().UtcDateTime - source.Timestamp > TimeSpan.FromSeconds(30))
                { unavailable = true; break; }
                evidence[index] = await indicators.ReadAsync(source, token).ConfigureAwait(false);
            }
            catch (InvalidOperationException error) when (automatic && IsUnqualifiedReceipt(error.Message))
            {
                // Exact original indicator failures are not transient database
                // failures. Preserve the originals and continue price protection;
                // no substitute/latest indicator may authorize an entry.
                if (unresolved.Count >= 64) unresolved.TryRemove(unresolved.Keys.First(), out _);
                unresolved[key] = error.Message;
                recovery!.Preserve(sources, error.Message);
                unavailable = true;
            }
        }
        if (unavailable)
        {
            if (automatic) recovery!.Preserve(sources, catchup ? "ES_DAILY.CATCHUP_NO_RETROACTIVE_ENTRIES" : "ES_DAILY.ORIGINAL_INDICATOR_COHORT_UNAVAILABLE");
            evidence = Enumerable.Range(0, sources.Count).Select(_ => new EsDailyIndicatorEvidence()).ToArray();
        }
        var command = EsDailyNativeCommandFactory.Create(session, sourceEpoch, sources, evidence, CaptureSelectedExitFacts);
        if (automatic) command = command with { AllowInputRecovery = true };
        // This is a backend admission decision, not an original source field. A
        // retry of an accepted original batch never re-evaluates its decisions.
        if (unavailable || !entriesEnabled || sources.Any(source => clock.GetUtcNow().UtcDateTime - source.Timestamp > TimeSpan.FromSeconds(15)))
            command = command with { NativeCursor = command.NativeCursor! with { EntryAllowed = false, IndicatorsUnavailable = unavailable } };
        if (MessageOrigins.Get(sources[0]) is { ReplayFrameId: not null } origin)
        {
            if (sources.Any(source => MessageOrigins.Get(source) is not { } other || other.RunId != origin.RunId
                || other.Generation != origin.Generation || other.ReplayFrameId != origin.ReplayFrameId
                || other.OriginatedAtUtc != origin.OriginatedAtUtc || other.ClockDomainId != origin.ClockDomainId
                || other.CausationId != origin.CausationId))
                throw new InvalidDataException("REPLAY.ES_DAILY_MIXED_SOURCE_ORIGINS");
            MessageOrigins.Restore(command, new MessageOrigin(origin.OriginatedAtUtc, origin.ClockDomainId,
                origin.RunId, origin.Generation, origin.CausationId, origin.ReplayFrameId, command.CommandId));
        }
        if (owner?.Id == session && owner.Operations.SingleOrDefault(operation => operation.CommandId == command.CommandId) is { } committed)
        {
            // Legacy and current delivery policies can differ in wire shape.
            // The owning actor's immutable original fingerprint is sufficient
            // to ACK an already committed source; never resubmit a changed body
            // or recompute its prior accepted decisions after a process crash.
            if (committed.RequestHash != TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Session.EsDailySessionCommands.SourceFingerprint(command))
                throw new InvalidOperationException("ES_DAILY.SESSION_CONFLICTING_DUPLICATE");
            return command;
        }
        var result = await actors.RequestAsync<ObserveEsDailyFramesCommand, EsDailySessionEntityId>(command, token).ConfigureAwait(false);
        if (!result.Success) throw new InvalidOperationException($"ES_DAILY.NATIVE_HANDOFF_REJECTED: {result.ErrorMessage}");
        if(clock is TomasAI.IFM.Shared.Time.IMessageFrameClockIdentity && paper is not null)
            await paper.ObserveCommittedReplayFramesAsync(session,token).ConfigureAwait(false);
        return command;
    }

    internal static bool IsUnqualifiedReceipt(string reason) => reason is "ES_DAILY.CAUSAL_INDICATOR_RECEIPTS_UNAVAILABLE"
        or "ES_DAILY.ORIGINAL_CAUSAL_INDICATORS_REQUIRED" or "ES_DAILY.ORIGINAL_CAUSAL_INDICATORS_CHANGED";
    internal static bool CanCatchUpWithoutEntries(bool live, bool hasExposure, bool committed, bool stale)
        => live && !hasExposure && !committed && stale;
}
