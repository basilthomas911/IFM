using MessagePack;

namespace TomasAI.IFM.Domain.Trade.Shared.Futures.Position;

/// <summary>Requests catch-up to an exact committed session journal row, never caller-authored prices or exits.</summary>
[MessagePackObject]
public sealed record AdvanceEsDailyPositionMonitoringCommand : FuturesPositionCommand
{
    public const string Verb = "AdvanceEsDailyPositionMonitoring";
    [Key(4)] public long SourceEventLogId { get; init; }
    [Key(5)] public long SourceStreamVersion { get; init; }
    [Key(6)] public Guid SourceEventId { get; init; }
}
