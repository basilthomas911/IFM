using TomasAI.IFM.Application.TradeBroker.Contracts;
namespace TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
public sealed record EsDailyRamOpeningFacts(BrokerObservation Execution,BrokerObservation Commission);
/// <summary>Pending actual financial notifications never initialize guessed fees or suspend
/// ordered source progression. Multiple facts retain the normal unique-fact conflict semantics.</summary>
public static class EsDailyRamFillFacts
{
 public static bool TryRead(IReadOnlyList<BrokerObservation> observations,string brokerOrderId,out EsDailyRamOpeningFacts? facts)
 {
  ArgumentNullException.ThrowIfNull(observations);ArgumentException.ThrowIfNullOrWhiteSpace(brokerOrderId);
  var fill=observations.SingleOrDefault(x=>x.BrokerOrderId==brokerOrderId&&x.Kind==BrokerObservationKind.Execution);
  var fee=observations.SingleOrDefault(x=>x.BrokerOrderId==brokerOrderId&&x.Kind==BrokerObservationKind.Commission);
  facts=fill is null||fee is null?null:new(fill,fee);
  return facts is not null;
 }
}
