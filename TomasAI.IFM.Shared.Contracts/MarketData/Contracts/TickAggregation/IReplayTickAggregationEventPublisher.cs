using TomasAI.IFM.Shared.EventModelActor.Contracts;

namespace TomasAI.IFM.Shared.MarketData.Contracts.TickAggregation;

/// <summary>Explicit capability for a publisher that joins source-frame
/// delivery. A default/live implementation must report false.</summary>
public interface IReplayTickAggregationEventPublisher : ITickAggregationEventPublisher, IReplayClockBinding
{
    bool JoinsSourceFrame { get; }
}
