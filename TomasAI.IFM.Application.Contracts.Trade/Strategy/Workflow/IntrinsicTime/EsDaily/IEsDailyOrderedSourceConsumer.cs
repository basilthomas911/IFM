using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Commands;

namespace TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;

/// <summary>Required ordered fan-out before the primary source journal advances its processed watermark.</summary>
public interface IEsDailyOrderedSourceConsumer
{
    ValueTask ConsumeAsync(IReadOnlyList<GenerateFuturesItiSignalCommand> sources, CancellationToken token);
}
