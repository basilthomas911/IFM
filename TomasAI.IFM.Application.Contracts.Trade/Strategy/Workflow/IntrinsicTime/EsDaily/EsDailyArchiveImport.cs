using MessagePack;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.EventSourcing;

namespace TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;

[MessagePackObject]
public sealed record EsDailyArchiveProvenance(
    [property: Key(0)] string ManifestSha256, [property: Key(1)] string EntryKey,
    [property: Key(2)] string TradesSha256, [property: Key(3)] string WarmupSha256,
    [property: Key(4)] long OriginalRows, [property: Key(5)] long WarmupBars,
    [property: Key(6)] string CalculationVersion, [property: Key(7)] bool SimulatedPublicationTiming)
{
    [Key(8)] public string[] OriginalArchiveSha256s { get; init; } = [];
    [Key(9)] public string OriginalProofSha256 { get; init; } = "";
    [Key(10)] public string SourceFormat { get; init; } = "";
}

public sealed record EsDailyArchiveImportResult(EsDailyHistorySession Summary, EsDailyArchiveProvenance Provenance,
    DateTime RthOpenUtc, DateTime FlattenUtc);

/// <summary>Explicit local, historical-only acquisition. Implementations verify the operator-pinned archive manifest.</summary>
public interface IEsDailyArchiveImportReader
{
    Task<EsDailyArchiveImportResult> ReadAsync(ImportEsDailyArchiveSessionCommand command, CancellationToken token);
}

[MessagePackObject]
public sealed record ImportEsDailyArchiveSessionCommand : ICommand<EsDailySessionEntityId>
{
    public const string Verb = "ImportEsDailyArchiveSession";
    [Key(0)] public Guid CommandId { get; init; }
    [Key(1)] public ActorSubject Subject { get; init; }
    [Key(2)] public bool PostEvents { get; init; } = true;
    [Key(3)] public EsDailySessionEntityId EntityId { get; init; }
    [Key(4)] public int ErrorCode { get; init; } = 21920;
    [Key(5)] public BoundedContextName RouteTo { get; init; } = BoundedContextName.IntrinsicTimeStrategyWorkflowBoundedContext;
    [Key(6)] public string ManifestSha256 { get; init; } = "";
    [Key(7)] public string EntryKey { get; init; } = "";
    /// <summary>Explicit repair of an incomplete, historical session with no trading activity.
    /// Null retains the original create-only import contract.</summary>
    [Key(8)] public long? ExistingSessionRevision { get; init; }
    [IgnoreMember] public string CommandName => nameof(ImportEsDailyArchiveSessionCommand);
    [IgnoreMember] public string StreamId => Subject.StreamId;
    [IgnoreMember] public string EventSource => ActivateEsDailySessionCommand.Actor;
    [IgnoreMember] public DateTime OriginatedOn => MessageOrigins.Get(this)?.OriginatedAtUtc.UtcDateTime ?? default;
    [IgnoreMember] public string OriginatedBy => EventSource;
}
