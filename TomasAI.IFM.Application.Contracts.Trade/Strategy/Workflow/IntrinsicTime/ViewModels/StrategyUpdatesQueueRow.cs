namespace TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.ViewModels;
/// <summary>A projected strategy update queue entry.</summary>
public sealed record StrategyUpdatesQueueRow(Guid WorkflowId, long Revision, DateTime OrderAtUtc, long Sequence, bool LegacyUnassigned);
