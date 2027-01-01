using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Commands;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;

namespace TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;

public sealed partial class EsDailyNativeSessionIngress
{
    /// <summary>Explicit replay source journal; never evaluates entries or invents indicator receipts.</summary>
    public async Task<ObserveEsDailyFramesCommand> ForwardFactsOnlyAsync(EsDailySessionDefinition owner,
        IReadOnlyList<GenerateFuturesItiSignalCommand> sources, IReadOnlyList<EsDailyIndicatorEvidence> calibration,
        string calibrationReceiptSha256, CancellationToken token)
    {
        if (clock is not TomasAI.IFM.Shared.Time.IMessageFrameClockIdentity
            || !ActorSystemBootstrap.For(supervisor).BusinessIsActive || !owner.Activation.CaptureOnly)
            throw new InvalidOperationException("ES_DAILY.FACT_JOURNAL_OWNED_REPLAY_SOURCE_REQUIRED");
        var command = EsDailyNativeCommandFactory.CreateFactsOnly(owner.Id, owner.Activation.SourceEpoch,
            sources, calibration, calibrationReceiptSha256, CaptureSelectedExitFacts);
        var origin = EsDailyFactsOnlyOrigin.Require(clock, sources);
        MessageOrigins.Restore(command, new MessageOrigin(origin.OriginatedAtUtc, origin.ClockDomainId,
            origin.RunId, origin.Generation, origin.CausationId, origin.ReplayFrameId, command.CommandId));
        var result = await actors.RequestAsync<ObserveEsDailyFramesCommand, EsDailySessionEntityId>(command, token).ConfigureAwait(false);
        if (!result.Success) throw new InvalidOperationException($"ES_DAILY.FACT_JOURNAL_HANDOFF_REJECTED: {result.ErrorMessage}");
        if (paper is not null) await paper.ObserveCommittedReplayFramesAsync(owner.Id, token).ConfigureAwait(false);
        return command;
    }
}

/// <summary>The original source must belong to the currently owned frame, not merely agree with its batch.</summary>
public static class EsDailyFactsOnlyOrigin
{
    public static MessageOrigin Require(TimeProvider clock, IReadOnlyList<GenerateFuturesItiSignalCommand> sources)
    {
        if (clock is not TomasAI.IFM.Shared.Time.IMessageFrameClockIdentity actual
            || actual.RunId is null || actual.RunId == Guid.Empty || actual.Generation is null || actual.Generation == Guid.Empty
            || actual.ReplayFrameId is null || actual.ReplayFrameId == Guid.Empty || sources.Count is < 1 or > 64)
            throw new InvalidDataException("ES_DAILY.FACT_JOURNAL_ACTUAL_REPLAY_ORIGIN_REQUIRED");
        var origin = MessageOrigins.Get(sources[0]) ?? throw new InvalidDataException("ES_DAILY.FACT_JOURNAL_ACTUAL_REPLAY_ORIGIN_REQUIRED");
        if (origin.RunId != actual.RunId || origin.Generation != actual.Generation || origin.ReplayFrameId != actual.ReplayFrameId
            || origin.ClockDomainId != actual.ClockDomainId || origin.OriginatedAtUtc != clock.GetUtcNow()
            || sources.Any(source => MessageOrigins.Get(source) is not { } other || other.RunId != origin.RunId
                || other.Generation != origin.Generation || other.ReplayFrameId != origin.ReplayFrameId
                || other.OriginatedAtUtc != origin.OriginatedAtUtc || other.ClockDomainId != origin.ClockDomainId
                || other.CausationId != origin.CausationId))
            throw new InvalidDataException("REPLAY.ES_DAILY_FOREIGN_SOURCE_ORIGIN");
        return origin;
    }
}
