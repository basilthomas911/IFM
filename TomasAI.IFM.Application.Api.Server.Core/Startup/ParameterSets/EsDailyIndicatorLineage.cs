using System.Security.Cryptography;
using MessagePack;
using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Application.Storage.EventSourceDb;
using TomasAI.IFM.Application.Storage.EventSourceDb.CommandAudit;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Commands;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Common;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Events;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.FuturesTradeSessionBarSignal;
using TomasAI.IFM.Shared.EventModelActor;

namespace TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;

/// <summary>Proves two indicator identities name the same original bar. A
/// continuous unadjusted series and its current contract deliberately have
/// different UUID namespaces. They are not interchangeable without source proof.</summary>
public static class EsDailyIndicatorLineage
{
    public sealed record Proof(Guid EmaObservationId, Guid AtrObservationId, string SourceBarSha256);

    public static async Task<Proof?> ReadAsync(IEventSourceActorDbContext source,
        FuturesEmaSignalGeneratedEvent ema, FuturesAtrSignalGeneratedEvent atr, CancellationToken token)
    {
        var em = ema.FuturesEmaSignal.Metadata; var am = atr.FuturesAtrSignal.Metadata;
        if (am is null || em.ObservationId.Value == Guid.Empty || am.ObservationId.Value == Guid.Empty
            || em.ObservationId != ema.Observation.ObservationId) return null;
        if (em.ObservationId == am.ObservationId)
            return new(em.ObservationId.Value, am.ObservationId.Value, Hash(ema.Observation));
        if (atr.CommandId == Guid.Empty) return null;
        token.ThrowIfCancellationRequested();
        // This established owning read has no token overload. Join its actual
        // provider-bounded operation rather than abandon an in-flight read.
        var audited = await source.GetCommandLogAsync(atr.CommandId).ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        if (audited is null || audited.CommandId != atr.CommandId || audited.CommandPayload is not { Length: > 0 and <= 4 * 1024 * 1024 } bytes
            || audited.CommandPayloadSha256 is not { Length: 32 } expected
            || !CryptographicOperations.FixedTimeEquals(SHA256.HashData(bytes), expected)
            || audited.CommandPayloadFormat is not 1 || audited.CommandPayloadVersion is not 1) return null;
        var codec = new CommandAuditMessagePackCodec();
        FuturesTradeSessionBarReadModel[] bars;
        if (audited.CommandName == nameof(StartFuturesAtrSignalCommand))
        {
            var command = (StartFuturesAtrSignalCommand)codec.Deserialize(typeof(StartFuturesAtrSignalCommand), bytes, 1, 1, audited.Origin);
            if (command.CommandId != atr.CommandId || command.EntityId != atr.EntityId || command.StreamId != audited.StreamId
                || command.HistoricalSeed is not { Length: > 0 and <= 512 }) return null;
            bars = command.HistoricalSeed.Where(bar => bar.ObservationId == am.ObservationId).ToArray();
        }
        else if (audited.CommandName == nameof(GenerateFuturesAtrSignalCommand))
        {
            var command = (GenerateFuturesAtrSignalCommand)codec.Deserialize(typeof(GenerateFuturesAtrSignalCommand), bytes, 1, 1, audited.Origin);
            if (command.CommandId != atr.CommandId || command.EntityId != atr.EntityId || command.StreamId != audited.StreamId || command.Observation is null) return null;
            bars = [command.Observation];
        }
        else return null;
        return bars.Length == 1 && SameUnderlyingBar(ema, atr, bars[0])
            ? new(em.ObservationId.Value, am.ObservationId.Value, Hash(bars[0])) : null;
    }

    internal static bool SameUnderlyingBar(FuturesEmaSignalGeneratedEvent ema, FuturesAtrSignalGeneratedEvent atr,
        FuturesTradeSessionBarReadModel contractBar)
    {
        var continuousBar = ema.Observation; var em = ema.FuturesEmaSignal.Metadata; var am = atr.FuturesAtrSignal.Metadata;
        var contract = atr.FuturesAtrSignal.ContractId;
        if (contract is not { Length: 10 } || !contract.StartsWith("ES", StringComparison.Ordinal) || am is null) return false;
        var canonical = MarketSeriesIdentity.ForContract(contract);
        var continuous = MarketSeriesIdentity.ForFuturesSeries(new("ES", "calendar-front", "unadjusted", 1));
        if (continuousBar.MarketSeriesIdentity != continuous || em.MarketSeriesIdentity != continuous
            || contractBar.MarketSeriesIdentity != canonical || am.MarketSeriesIdentity != canonical
            || !contractBar.IsComplete || !contractBar.IsValid || !continuousBar.IsComplete || !continuousBar.IsValid
            || contractBar.ContractId != contract || continuousBar.ContractId != contract || em.ContractId != contract || am.ContractId != contract
            || contractBar.TimeFrame != TimeFrameType.FiveMinutes || continuousBar.TimeFrame != TimeFrameType.FiveMinutes
            || em.TimeFrame != TimeFrameType.FiveMinutes || am.TimeFrame != TimeFrameType.FiveMinutes
            || contractBar.ObservationId != am.ObservationId || continuousBar.ObservationId != em.ObservationId
            || contractBar.ObservationId != FuturesTradeSessionBarId.Create(canonical, TimeFrameType.FiveMinutes, contractBar.IntervalEndUtc, contractBar.LastSourceSequence)
            || continuousBar.ObservationId != FuturesTradeSessionBarId.Create(continuous, TimeFrameType.FiveMinutes, continuousBar.IntervalEndUtc, continuousBar.LastSourceSequence)
            || am.SourceSequence != contractBar.LastSourceSequence || em.SourceSequence != continuousBar.LastSourceSequence
            || ema.FuturesEmaSignal.Price != continuousBar.Close || atr.FuturesAtrSignal.FuturesPrice != contractBar.Close
            || am.MarketDataAsOfUtc != contractBar.LastMarketEventUtc || em.MarketDataAsOfUtc != continuousBar.LastMarketEventUtc
            || atr.FuturesAtrCheckpoint is not { } checkpoint || checkpoint.LastObservationId != contractBar.ObservationId
            || checkpoint.LastIntervalEndUtc != contractBar.IntervalEndUtc || checkpoint.LastSourceSequence != contractBar.LastSourceSequence
            || checkpoint.LastMarketEventUtc != contractBar.LastMarketEventUtc || checkpoint.PreviousClose != contractBar.Close
            || !continuousBar.ValidationIssues.SequenceEqual(contractBar.ValidationIssues)) return false;
        // Calculation/processing time is independently checked on both immutable
        // indicator facts. It is not a source-price/bar identity component.
        return continuousBar with { MarketSeriesIdentity = canonical, ObservationId = contractBar.ObservationId,
            CalculatedAtUtc = contractBar.CalculatedAtUtc, ValidationIssues = contractBar.ValidationIssues } == contractBar;
    }
    static string Hash(FuturesTradeSessionBarReadModel bar) => Convert.ToHexStringLower(SHA256.HashData(
        MessagePackSerializer.Serialize(bar with { CalculatedAtUtc = default })));
}
