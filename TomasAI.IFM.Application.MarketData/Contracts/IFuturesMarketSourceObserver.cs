using TomasAI.IFM.Domain.MarketData.Feed.Shared.FuturesMarketPrice.Events;
namespace TomasAI.IFM.Application.MarketData.Contracts;

/// <summary>Immutable accepted API-host publication. This is observed data, never an executable strategy trigger.</summary>
public sealed record FuturesMarketSourceObservation(string ContractId,DateOnly? ValueDate,string Generation,
 long PublicationSequence,DateTimeOffset ObservedAtUtc,DateTimeOffset AvailableAtUtc,
 FuturesMarketPriceSnapshot? CurrentPrice,FuturesMarketHealthSnapshot Health,string SourceId,
 Guid? OriginalEventId=null,string? OriginalPayloadSha256=null)
{
 // Existing callers supplied the required health snapshot explicitly. Native quote/trade
 // publications can now state its absence without inventing a healthy/unhealthy observation.
 // An additive init property preserves the original constructor/deconstruction ABI.
 public bool HealthObserved { get; init; } = true;
 public string SourceVersion { get; init; } = "AcceptedApiHostSource.v1";
}
public interface IFuturesMarketSourceObserver
{
 void Observe(FuturesMarketSourceObservation observation);
}
