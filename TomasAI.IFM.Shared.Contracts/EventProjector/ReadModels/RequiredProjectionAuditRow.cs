using TomasAI.IFM.Shared.EventSourcing.ViewModels;

namespace TomasAI.IFM.Shared.EventProjector.ReadModels;

/// <summary>Original source and its exact current owning projection disposition.</summary>
public sealed record RequiredProjectionAuditRow(EventLogReadModel Source, long SourceFence,
    string? ActorName, string? ProjectorName, string? Outcome, string? Stage,
    long? StateStreamId, long? StateStreamVersion, string? StateSourceName,
    long? Revision, string? BlockedReason, string? ErrorMessage, long UnpublishedOutbox);
