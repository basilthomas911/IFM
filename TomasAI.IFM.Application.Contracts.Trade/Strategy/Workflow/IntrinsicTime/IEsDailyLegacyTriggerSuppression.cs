using TomasAI.IFM.Domain.MarketData.Analytics.Shared;

namespace TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime;

/// <summary>Checks explicit ES/Daily ownership before the older automatic ITI workflow route is used.</summary>
public interface IEsDailyLegacyTriggerSuppression
{
    /// <summary>Suppresses legacy trade execution while retaining signal-triggered analysis workflows.</summary>
    ValueTask<bool> SuppressLegacyTriggerAsync(FuturesItiSignalEntityId signal, DateTime now, CancellationToken token = default);
}
