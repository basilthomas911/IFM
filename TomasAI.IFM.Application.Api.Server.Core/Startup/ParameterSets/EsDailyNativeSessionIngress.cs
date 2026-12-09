using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Commands;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;

namespace TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;

/// <summary>Awaited handoff of original, frozen native trades to an explicitly activated session owner.</summary>
public sealed class EsDailyNativeSessionIngress(IActorSupervisor supervisor, IActorService actors, EsDailyIndicatorReceiptReader indicators, TimeProvider clock)
{
    public async Task<ObserveEsDailyFramesCommand> ForwardAsync(EsDailySessionEntityId session, Guid sourceEpoch,
        IReadOnlyList<GenerateFuturesItiSignalCommand> sources, CancellationToken token, bool entriesEnabled = true)
    {
        if (!ActorSystemBootstrap.For(supervisor).BusinessIsActive)
            throw new InvalidOperationException("ES_DAILY.APPLICATION_NOT_ACTIVE");
        if (sources.Count is < 1 or > 64) throw new ArgumentException("ES_DAILY.NATIVE_BATCH_INVALID", nameof(sources));
        var unavailable = sources.Any(source => (source.EsDailyInputs?.Observation ?? source.MorningObservation) is not { EmaObservationId: var id }
            || id == Guid.Empty || (source.EsDailyInputs?.Atr ?? source.DailyAtr) is null);
        var evidence = new EsDailyIndicatorEvidence[sources.Count];
        for (var index = 0; index < sources.Count; index++)
            evidence[index] = unavailable ? new() : await indicators.ReadAsync(sources[index], token).ConfigureAwait(false);
        var command = EsDailyNativeCommandFactory.Create(session, sourceEpoch, sources, evidence);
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
        var result = await actors.RequestAsync<ObserveEsDailyFramesCommand, EsDailySessionEntityId>(command, token).ConfigureAwait(false);
        if (!result.Success) throw new InvalidOperationException($"ES_DAILY.NATIVE_HANDOFF_REJECTED: {result.ErrorMessage}");
        return command;
    }
}
