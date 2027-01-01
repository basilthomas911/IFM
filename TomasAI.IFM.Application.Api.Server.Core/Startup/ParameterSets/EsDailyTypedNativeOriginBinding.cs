using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Capture;

namespace TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;

/// <summary>Technical actual-origin binding before immutable capture. No strategy rule is evaluated here.
/// Failure keeps raw facts available for all five decisions but explicitly forbids financial handoff.</summary>
public static class EsDailyTypedNativeOriginBinding
{
    public static EsDailyTypedOriginCapture BindPreparedRam(Guid runId, EsDailySnapshotCaptureTrigger trigger,
        EsDailyTypedPreparedSourceCoordinate raw, EsDailyTypedRamOrigin? origin)
    {
        EsDailyTypedOriginCapture Missing(string reason) => new(trigger, null, null, "Prepared RAM source unavailable: " + reason) { RamOrigin = origin };
        if (origin is null) return Missing("NotCaptured");
        var observed = origin.Observation;
        var identity = observed.Identity;
        identity.Validate();
        if (identity.Kind != EsDailyRamSourceKind.PreparedHistorical || runId == Guid.Empty || identity.RunId != runId ||
            origin.RunId != runId || trigger.EvaluationScopeId != runId.ToString("D") || origin.ResidentSourceEpoch != raw.ResidentSourceEpoch ||
            identity.SourceEpoch != raw.ResidentSourceEpoch || trigger.SourceEpoch != identity.SourceEpoch.ToString("D") ||
            observed.Frame.SourceEpoch != identity.SourceEpoch || observed.Sequence != observed.Frame.Ordinal ||
            origin.CalculationSourceOrdinal != trigger.SourceOrdinal || raw.PreparedRowOrdinal <= 0 || raw.OriginalRawOrdinal <= 0 ||
            observed.Frame.EventNs != raw.EventNs || trigger.EventNs != raw.EventNs || observed.Frame.Price != raw.Price ||
            observed.AvailableNs != raw.AvailableNs || trigger.KnowledgeCutNs is not { } cut || cut < raw.AvailableNs || cut - raw.AvailableNs > 99)
            return Missing("ActualProducerCoordinateMismatch");
        // Keep the full Wave/observation domain chosen by the prepared producer. No three-field native rebasing.
        return new(trigger, null, null, null) { RamOrigin = origin };
    }

    public static EsDailyTypedOriginCapture Bind(Guid runId, EsDailySnapshotCaptureTrigger trigger,
        EsDailyTypedPreparedSourceCoordinate raw, EsDailyTypedNativeOrigin? origin,
        EsDailyFactOnlyNativePublication? publication)
    {
        EsDailyTypedOriginCapture Missing(string reason) => new(trigger, origin, null, "Native source association unavailable: " + reason);
        if (origin is null) return Missing("NotCaptured");
        if (origin.Status != EsDailyFieldStatus.Present) return Missing(origin.Reason ?? origin.Status.ToString());
        var committed = origin.Committed;
        if (runId == Guid.Empty || trigger.EvaluationScopeId != runId.ToString("D") || origin.RunId != runId ||
            raw.ResidentSourceEpoch == Guid.Empty || origin.ResidentSourceEpoch != raw.ResidentSourceEpoch ||
            !Guid.TryParse(trigger.SourceEpoch, out var rawEpoch) || rawEpoch != raw.ResidentSourceEpoch ||
            raw.OriginalRawOrdinal <= 0 || origin.OriginalRawOrdinal != raw.OriginalRawOrdinal ||
            origin.ActualApplySequence == 0 || origin.ActualAvailableNs != raw.AvailableNs ||
            origin.ActualSourceCausalFrameId == Guid.Empty || origin.NativeTradeEpoch == Guid.Empty || origin.NativeOrdinal is not > 0 ||
            origin.OriginalCommandId is null || origin.OriginalCommandId == Guid.Empty ||
            origin.OriginalCommandSha256 is not { Length: 64 } hash || !hash.All(char.IsAsciiHexDigitLower) ||
            committed is null || committed.Session.ScopeId != runId || committed.JournalEpoch == Guid.Empty ||
            committed.FramesObservedId == Guid.Empty || committed.FramesObservedRevision <= 0 ||
            committed.Frame.OriginalNativeEpoch != origin.NativeTradeEpoch || committed.Frame.OriginalNativeOrdinal != origin.NativeOrdinal ||
            committed.Frame.EventNs != raw.EventNs || trigger.EventNs != raw.EventNs || committed.Frame.Price != raw.Price)
            return Missing("OriginalRawRowAndCommittedNativeAssociationMismatch");
        // All wave tuples must remain in the actual native-coordinate domain; raw-row relabelling
        // would change first-crossing strategy comparisons when Book rows intervene.
        if (publication is null || publication.Contract != committed.Session.Contract || publication.Session != committed.Session.Date ||
            publication.Facts.SourceEpoch != origin.NativeTradeEpoch || publication.Facts.Frame.OriginalSourceOrdinal != origin.NativeOrdinal ||
            publication.Facts.Frame.EventNs != raw.EventNs || publication.Facts.Frame.Price != raw.Price ||
            publication.Facts.AvailableNs <= 0 || trigger.KnowledgeCutNs is not { } cut || publication.Facts.AvailableNs > cut)
            return Missing("ExactNativeCoordinateFactsUnavailable");
        return new(trigger with { SourceEpoch = origin.NativeTradeEpoch.ToString("D"), SourceOrdinal = origin.NativeOrdinal,
            EventNs = committed.Frame.EventNs }, origin, publication, null);
    }
}
