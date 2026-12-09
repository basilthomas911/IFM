using MessagePack;

namespace TomasAI.IFM.Domain.SystemAdmin.Shared.Backtesting.Run.Contracts;

public enum BacktestingRunStage { Accepted, Quiesced, Reset, Prepared, Replaying, Stopping, Stopped, Completed, Failed }

/// <summary>Minimal operational receipt retained outside reset-owned trading stores. Contains no trade/results state.</summary>
[MessagePackObject]
public sealed record BacktestingRun
{
    [Key(0)] public BacktestingRunId Id { get; init; }
    [Key(1)] public long Revision { get; init; }
    [Key(2)] public long Generation { get; init; }
    [Key(3)] public Guid OperationId { get; init; }
    [Key(4)] public string RequestSha256 { get; init; } = "";
    [Key(5)] public string InfrastructureInstance { get; init; } = "";
    [Key(6)] public string TargetRegistrySha256 { get; init; } = "";
    [Key(7)] public BacktestingRunStage Stage { get; init; }
    [Key(8)] public string EvidenceSha256 { get; init; } = "";
    [Key(9)] public string Detail { get; init; } = "";
    [Key(10)] public Guid LastCommandId { get; init; }
    [Key(11)] public DateTimeOffset AcceptedAtUtc { get; init; }
    [Key(12)] public DateTimeOffset UpdatedAtUtc { get; init; }
    [Key(13)] public bool PredecessorFenceRequired { get; init; }
    [Key(14)] public Guid? PreviousRunId { get; init; }
    [Key(15)] public string PreviousTargetSha256 { get; init; } = "";
    [IgnoreMember] public bool IsTerminal => Stage is BacktestingRunStage.Stopped or BacktestingRunStage.Completed or BacktestingRunStage.Failed;
}
