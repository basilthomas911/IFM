using System.Collections.Immutable;
using System.Globalization;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Runtime;

namespace TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;

/// <summary>Cold persistence descriptor. Raw coordinates and genuine native association are distinct immutable facts.
/// It supplies no authority and is never materialized by snapshot capture/evaluation.</summary>
public sealed record EsDailyTypedPreparedOriginAudit(EsDailyTypedPreparedSourceCoordinate Prepared,
    EsDailyTypedNativeOrigin? Origin, string? FinancialBlockReason, EsDailyTypedRamOrigin? RamOrigin = null) : IEsDailyRuntimeSourceAudit
{
    public string ExtensionKey => RamOrigin is null ? "ES.Daily.PreparedNativeSourceBinding.v1" : "ES.Daily.PreparedSourceBinding.v2";
    public EsDailyCanonicalValue MaterializeValue()
    {
        EsDailyRuntimeHotPathScope.RequireBoundary("Runtime.PreparedOriginAudit");
        static EsDailyCanonicalValue S(string? value) => value is null ? new EsDailyCanonicalValue.Null() : new EsDailyCanonicalValue.String(value);
        static EsDailyCanonicalValue N(long? value) => value is null ? new EsDailyCanonicalValue.Null() : new EsDailyCanonicalValue.Integer(value.Value.ToString(CultureInfo.InvariantCulture));
        var c = Origin?.Committed;
        return new EsDailyCanonicalValue.Map(new Dictionary<string, EsDailyCanonicalValue>
        {
            ["sourceKind"] = S(RamOrigin?.Observation.Identity.Kind.ToString() ?? "NativeJournal.v1"),
            ["ramSourceEpoch"] = S(RamOrigin?.Observation.Identity.SourceEpoch.ToString("D")),
            ["ramObservationSequence"] = N(RamOrigin?.Observation.Sequence),
            ["calculationSourceOrdinal"] = N(RamOrigin?.CalculationSourceOrdinal),
            ["residentSourceEpoch"] = S(Prepared.ResidentSourceEpoch.ToString("D")),
            ["preparedRowOrdinal"] = N(Prepared.PreparedRowOrdinal), ["originalRawOrdinal"] = N(Prepared.OriginalRawOrdinal),
            ["originalEventNs"] = N(Prepared.EventNs), ["originalReceiveNs"] = N(Prepared.ReceiveNs), ["originalAvailableNs"] = N(Prepared.AvailableNs),
            ["originalPrice"] = S(Prepared.Price.ToString(CultureInfo.InvariantCulture)),
            ["sourceSha256"] = S(Prepared.SourceSha256), ["originalRowSha256"] = S(Prepared.OriginalRowSha256),
            ["originStatus"] = S(Origin?.Status.ToString() ?? "NotCaptured"), ["originReason"] = S(Origin?.Reason),
            ["financialBlockReason"] = S(FinancialBlockReason), ["runId"] = S(Origin?.RunId.ToString("D")),
            ["actualApplySequence"] = S(Origin?.ActualApplySequence.ToString(CultureInfo.InvariantCulture)),
            ["actualSourceFrameId"] = S(Origin?.ActualSourceCausalFrameId.ToString("D")),
            ["nativeTradeEpoch"] = S(Origin?.NativeTradeEpoch.ToString("D")), ["nativeOrdinal"] = N(Origin?.NativeOrdinal),
            ["originalCommandId"] = S(Origin?.OriginalCommandId?.ToString("D")), ["originalCommandSha256"] = S(Origin?.OriginalCommandSha256),
            ["journalEpoch"] = S(c?.JournalEpoch.ToString("D")), ["journalOrdinal"] = N(c?.Frame.Ordinal),
            ["committedOwnerStream"] = S(c?.Session.CommandStream), ["framesObservedId"] = S(c?.FramesObservedId.ToString("D")),
            ["framesObservedRevision"] = N(c?.FramesObservedRevision)
        }.ToImmutableArray());
    }
}
