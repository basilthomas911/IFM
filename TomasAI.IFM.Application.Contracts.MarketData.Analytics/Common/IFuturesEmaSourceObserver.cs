using TomasAI.IFM.Domain.MarketData.Analytics.Shared.FuturesEmaSignal;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.FuturesTradeSessionBarSignal;
namespace TomasAI.IFM.Domain.MarketData.Analytics.Shared.Common;
public enum FuturesEmaSourceObservationKind{GeneratedCachePublication=1,ColdExactReceiptRead=2}
public sealed record FuturesEmaSourceObservation(Guid OriginalEventId,long OriginalEventLogId,FuturesEmaSignalReadModel Signal,
 FuturesTradeSessionBarReadModel Observation,DateTime OriginalReceivedOn,DateTimeOffset? PublishedAtUtc,
 DateTimeOffset AvailableAtUtc,FuturesEmaSourceObservationKind Kind);
public interface IFuturesEmaSourceObserver{void Observe(FuturesEmaSourceObservation observation);}
