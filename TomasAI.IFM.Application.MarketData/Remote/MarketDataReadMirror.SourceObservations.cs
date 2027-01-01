using System.Security.Cryptography;
using MessagePack;
using TomasAI.IFM.Application.MarketData.Contracts;
using TomasAI.IFM.Application.MarketData.Databento.Workers;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.FuturesMarketPrice.Events;
namespace TomasAI.IFM.Application.MarketData.Remote;

public sealed partial class MarketDataReadMirror
{
 readonly IFuturesMarketSourceObserver[] sourceObservers=observers?.ToArray()??[];
 long sourceObserverFailures;
 public long SourceObserverFailures=>Interlocked.Read(ref sourceObserverFailures);
 FuturesMarketSourceObservation? PriceObservation(DatasetPublicationEnvelope frame,long previousQuerySequence)
 {
  if(sourceObservers.Length==0||frame.Kind!=DatasetPublicationKind.MarketPrice||frame.PublicationSequence<=previousQuerySequence)return null;
  var original=MessagePackSerializer.Deserialize<FuturesMarketPriceUpdatedRealtimeEvent>(frame.Payload);
  if(original.VwapCheckpoint is not null)return null;
  var at=(clock??TimeProvider.System).GetUtcNow();var health=values.GetFuturesMarketHealth(original.Price.ContractId);
  return new(original.Price.ContractId,original.Price.ValueDate,health.Generation,frame.PublicationSequence,at,at,
   original.Price,health,"MarketDataReadMirror.AcceptedCurrentPrice.v1",original.Id==Guid.Empty?null:original.Id,Convert.ToHexStringLower(SHA256.HashData(frame.Payload)));
 }
 void PublishSource(FuturesMarketSourceObservation? observation)
 {
  if(observation is null)return;
  foreach(var observer in sourceObservers)try{observer.Observe(observation);}catch(Exception){Interlocked.Increment(ref sourceObserverFailures);}
 }
 void PublishHealthSources(IReadOnlyList<TomasAI.IFM.Domain.MarketData.Shared.ViewModels.FuturesContractV3ReadModel> contracts)
 {
  if(sourceObservers.Length==0)return;
  foreach(var contract in contracts){var at=(clock??TimeProvider.System).GetUtcNow();var health=values.GetFuturesMarketHealth(contract.ContractId);
   PublishSource(new(contract.ContractId,health.ValueDate,health.Generation,health.Sequence,at,at,null,health,"MarketDataReadMirror.BackendHealthProbe.v1"));}
 }
}
