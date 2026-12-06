using MessagePack;

namespace TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;

/// <summary>Original ordered trade identities, independent of the session's journal ordinal and command revision.</summary>
[MessagePackObject]
public sealed record EsDailyNativeSourceCursor(
    [property: Key(0)] string Dataset, [property: Key(1)] ushort PublisherId,
    [property: Key(2)] uint InstrumentId, [property: Key(3)] Guid Epoch,
    [property: Key(4)] long FirstOrdinal, [property: Key(5)] long LastOrdinal,
    [property: Key(6)] Guid[] SourceIds)
{
    /// <summary>Backend admission may replay authentic stale sources for monitoring/history, without opening historical trades.</summary>
    [Key(7)] public bool EntryAllowed { get; init; } = true;
    [Key(8)] public bool IndicatorsUnavailable { get; init; }
}
