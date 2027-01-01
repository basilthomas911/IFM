namespace TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Runtime;

/// <summary>Immutable same-wave handoff fact, separate from captured position input and operator decisions.
/// Pending means queued under owned financial admission, never broker acceptance or a fill.</summary>
public sealed record EsDailyWaveHandoffOutcome(string Phase,Guid GroupId,string? Reason=null);
