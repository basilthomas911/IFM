using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Commands;
using TomasAI.IFM.Domain.Trade.Model;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Shared.EventModelActor;

namespace TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily;

/// <summary>Copies original raw trades without deriving identities from a mutable session head.</summary>
public static class EsDailyNativeCommandFactory
{
    /// <summary>Copies authentic commands with explicit detector calibration; absent indicator receipts remain absent.</summary>
    public static ObserveEsDailyFramesCommand CreateFactsOnly(EsDailySessionEntityId id, Guid sourceEpoch,
        IReadOnlyList<GenerateFuturesItiSignalCommand> sources, IReadOnlyList<EsDailyIndicatorEvidence> calibration,
        string calibrationReceiptSha256)
        =>CreateFactsOnly(id,sourceEpoch,sources,calibration,calibrationReceiptSha256,false);
    public static ObserveEsDailyFramesCommand CreateFactsOnly(EsDailySessionEntityId id, Guid sourceEpoch,
        IReadOnlyList<GenerateFuturesItiSignalCommand> sources, IReadOnlyList<EsDailyIndicatorEvidence> calibration,
        string calibrationReceiptSha256,bool captureSelectedExitFacts)
    {
        if (calibrationReceiptSha256 is not { Length: 64 }
            || calibrationReceiptSha256.Any(c => c is not (>= '0' and <= '9') and not (>= 'a' and <= 'f'))
            || calibration.Any(x => x is null || !double.IsFinite(x.Atr14) || x.Atr14 <= 0))
            throw new ArgumentException("ES_DAILY.EXPLICIT_FACT_CALIBRATION_REQUIRED");
        var command = Create(id, sourceEpoch, sources, calibration,captureSelectedExitFacts);
        return command with { FactsOnly = true, FactCalibrationReceiptSha256 = calibrationReceiptSha256,
            NativeCursor = command.NativeCursor! with { EntryAllowed = false, IndicatorsUnavailable = true } };
    }
    public static Guid BatchIdentity(EsDailySessionEntityId id, FuturesItiSourceCursor first, FuturesItiSourceCursor last)
        => TradeHandoffIdentity.Create("es-daily-native-batch", id.Format(), first.Epoch.ToString("N"),
            first.Ordinal.ToString(System.Globalization.CultureInfo.InvariantCulture), last.Ordinal.ToString(System.Globalization.CultureInfo.InvariantCulture));
    public static Guid SourceIdentity(string contract, DateOnly date, FuturesItiSourceCursor cursor)
    {
        var text = FormattableString.Invariant($"ITI|{contract}|{date:yyyyMMdd}|{cursor.Dataset}|{cursor.PublisherId}|{cursor.InstrumentId}|{cursor.Epoch:N}|{cursor.Ordinal}");
        return new(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(text)).AsSpan(0, 16));
    }

    public static ObserveEsDailyFramesCommand Create(EsDailySessionEntityId id, Guid sourceEpoch,
        IReadOnlyList<GenerateFuturesItiSignalCommand> sources, IReadOnlyList<EsDailyIndicatorEvidence> indicators)
        =>Create(id,sourceEpoch,sources,indicators,false);

    /// <summary>Explicit complete-exit capture. Legacy callers retain their exact source frame bytes.</summary>
    public static ObserveEsDailyFramesCommand Create(EsDailySessionEntityId id, Guid sourceEpoch,
        IReadOnlyList<GenerateFuturesItiSignalCommand> sources, IReadOnlyList<EsDailyIndicatorEvidence> indicators,bool captureSelectedExitFacts)
    {
        if (sources.Count is < 1 or > 64 || indicators.Count != sources.Count || sourceEpoch == Guid.Empty)
            throw new ArgumentException("ES_DAILY.NATIVE_BATCH_INVALID");
        var first = sources[0].SourceCursor ?? throw new ArgumentException("ES_DAILY.NATIVE_CURSOR_REQUIRED");
        var frames = new EsDailySourceFrame[sources.Count];
        for (var index = 0; index < sources.Count; index++)
        {
            var source = sources[index]; var cursor = source.SourceCursor;
            if (!source.InputsFrozen || source.CommandId == Guid.Empty || source.ContractId != id.Contract || source.ValueDate != id.Date
                || source.TimePeriod != TimeFrameType.Daily || cursor is null || cursor.Dataset != first.Dataset
                || cursor.PublisherId != first.PublisherId || cursor.InstrumentId != first.InstrumentId || cursor.Epoch != first.Epoch
                || cursor.Ordinal != first.Ordinal + index || !double.IsFinite(source.FuturesPrice)
                || (source.EsDailyInputs?.Observation ?? source.MorningObservation) is not { TradeUsable: true, ContractVerified: true, Size: > 0, EventTimestampNanoseconds: > 0 } raw)
                throw new ArgumentException("ES_DAILY.ORIGINAL_RAW_TRADE_REQUIRED");
            if (source.CommandId != SourceIdentity(source.ContractId, source.ValueDate, cursor)
                || raw.SourceId == Guid.Empty || source.Timestamp.Kind != DateTimeKind.Utc
                || cursor.EventAtUtc != source.Timestamp
                || raw.EventTimestampNanoseconds / 100 != source.Timestamp.Ticks - DateTime.UnixEpoch.Ticks
                || cursor.Dataset != "GLBX.MDP3" || cursor.Epoch == Guid.Empty || cursor.Ordinal <= 0
                || cursor.PublisherId <= 0 || cursor.InstrumentId <= 0)
                throw new ArgumentException("ES_DAILY.ORIGINAL_RAW_IDENTITY_MISMATCH");
            frames[index] = new(cursor.Ordinal, raw.EventTimestampNanoseconds, (decimal)source.FuturesPrice, raw.Size, indicators[index])
            {ObservationAvailableNs=captureSelectedExitFacts&&cursor.ReceivedAtUtc.Kind==DateTimeKind.Utc&&cursor.ReceivedAtUtc>DateTime.UnixEpoch?checked((cursor.ReceivedAtUtc.Ticks-DateTime.UnixEpoch.Ticks)*100):null};
        }
        var last = sources[^1].SourceCursor!;
        var identity = BatchIdentity(id, first, last);
        return new()
        {
            CommandId = identity, EntityId = id, SourceEpoch = sourceEpoch, ExpectedRevision = 0, Frames = frames,
            VerifiedEpochStart = sources[0].VerifiedEpochStart,
            Subject = new(ActorType.Command, ObserveEsDailyFramesCommand.Actor, ObserveEsDailyFramesCommand.Verb, id.Format()),
            NativeCursor = new(first.Dataset, checked((ushort)first.PublisherId), checked((uint)first.InstrumentId),
                first.Epoch, first.Ordinal, last.Ordinal, sources.Select(value => value.CommandId).ToArray())
        };
    }
}
