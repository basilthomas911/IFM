using MessagePack;

namespace TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;

/// <summary>Frozen committed session decision carried through preparation, authorization and actual fills.</summary>
[MessagePackObject]
public sealed record EsDailyEntryEvidence
{
    [Key(0)] public long DecisionEventLogId { get; init; }
    [Key(1)] public long DecisionStreamVersion { get; init; }
    [Key(2)] public Guid DecisionSourceEventId { get; init; }
    [Key(3)] public EsDailySessionEntityId SessionId { get; init; }
    [Key(4)] public EsDailyEntryDecision Decision { get; init; } = default!;
    [Key(5)] public DateTime EntryWindowEndUtc { get; init; }
    [Key(6)] public DateTime FlattenAtUtc { get; init; }
    [Key(7)] public EsDailyParameterReference Portfolio { get; init; } = default!;
    [Key(8)] public Guid AssignmentId { get; init; }
    [Key(9)] public long AssignmentRevision { get; init; }
    [Key(10)] public string CalendarVersion { get; init; } = "";
    [Key(11)] public string DetectorPolicy { get; init; } = "ES.ITI.OriginalAsymmetric.v1";
    [Key(12)] public Guid SourceEpoch { get; init; }
}

/// <summary>Ordered full-threshold monitoring checkpoint; exit intent is latched until actual closure settles.</summary>
[MessagePackObject]
[MessagePackFormatter(typeof(TomasAI.IFM.Framework.Serialization.NullableTailArrayFormatter<EsDailyPositionMonitoring>), 21)]
public sealed record EsDailyPositionMonitoring
{
    [Key(0)] public Guid DecisionId { get; init; }
    [Key(1)] public string Policy { get; init; } = "";
    [Key(2)] public string Contract { get; init; } = "";
    [Key(3)] public DateOnly Date { get; init; }
    [Key(4)] public int Direction { get; init; }
    [Key(5)] public Guid ExecutionId { get; init; }
    [Key(6)] public long FillNs { get; init; }
    [Key(7)] public decimal FillPrice { get; init; }
    [Key(8)] public decimal TrailDistance { get; init; }
    [Key(9)] public decimal Extreme { get; init; }
    [Key(10)] public decimal Stop { get; init; }
    [Key(11)] public decimal? Target { get; init; }
    [Key(12)] public long LastOrdinal { get; init; }
    [Key(13)] public long LastNs { get; init; }
    [Key(14)] public decimal LastPrice { get; init; }
    [Key(15)] public string LastFrameHash { get; init; } = "";
    [Key(16)] public string? ExitReason { get; init; }
    [Key(17)] public long? ExitOrdinal { get; init; }
    [Key(18)] public long? ExitNs { get; init; }
    [Key(19)] public DateTime FlattenUtc { get; init; }
    [Key(20)] public Guid SourceEpoch { get; init; }
    [Key(21)]
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public EsDailyCashDrawdown? CashDrawdown { get; init; }
    [Key(22)]
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? ExitPolicyVersion { get; init; }
    [Key(23)]
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public EsDailyMorningBullDualStop? MorningBullDualStop { get; init; }
    [Key(24)]
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public long? LastObservationAvailableNs {get;init;}
    [Key(25),System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? SourceAvailabilityBasis {get;init;}
}
