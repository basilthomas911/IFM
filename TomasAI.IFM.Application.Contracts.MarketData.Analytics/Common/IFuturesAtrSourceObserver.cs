using TomasAI.IFM.Domain.MarketData.Analytics.Shared.ViewModels;
namespace TomasAI.IFM.Domain.MarketData.Analytics.Shared.Common;
/// <summary>Actual generated-event cache publication, independent of strategy readiness.</summary>
public sealed record FuturesAtrSourceObservation(Guid OriginalEventId,long OriginalEventLogId,
 FuturesAtrSignalReadModel Signal,DateTimeOffset? OriginalBarEndUtc,DateTime OriginalCreatedOn,
 DateTime OriginalReceivedOn,DateTimeOffset PublishedAtUtc,DateTimeOffset AvailableAtUtc);
public interface IFuturesAtrSourceObserver{void Observe(FuturesAtrSourceObservation observation);}
