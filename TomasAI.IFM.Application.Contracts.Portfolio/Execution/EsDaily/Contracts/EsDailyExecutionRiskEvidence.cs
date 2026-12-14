using MessagePack;

namespace TomasAI.IFM.Domain.Portfolio.Shared.Execution.EsDaily;

/// <summary>Owning calculator output, retained with the committed reservation; never a producer authorization.</summary>
[MessagePackObject]
public sealed record EsDailyExecutionRiskEvidence([property: Key(0)] Guid PolicyId,
    [property: Key(1)] long PolicyVersion, [property: Key(2)] string PolicyPayloadHash,
    [property: Key(3)] long PublishedSourceEventId, [property: Key(4)] string RequirementsHash);
