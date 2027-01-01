namespace TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Entry;
/// <summary>The shared workflow consumer seam. SP05 installs the actual five snapshot operators.</summary>
public interface IEsDailySnapshotCommandConsumer
{
    ValueTask EvaluateAsync(EvaluateEsDailyStrategySnapshotCommand command, CancellationToken cancellationToken = default);
}
