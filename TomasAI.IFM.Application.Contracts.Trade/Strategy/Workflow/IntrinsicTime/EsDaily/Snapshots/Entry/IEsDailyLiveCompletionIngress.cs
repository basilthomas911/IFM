using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Events;
namespace TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Entry;
/// <summary>Normal transient completion adapter; read-model recovery must never invoke this live boundary.</summary>
public interface IEsDailyLiveCompletionIngress
{
    ValueTask<EsDailySnapshotIngressReceipt> ReceiveAsync(FuturesItiSignalGeneratedCompleteEvent completion,CancellationToken cancellationToken=default);
}
