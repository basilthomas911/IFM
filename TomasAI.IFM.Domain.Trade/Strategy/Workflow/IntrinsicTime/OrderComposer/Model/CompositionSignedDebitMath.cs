using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
namespace TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.OrderComposer.Model;
public sealed record CompositionSignedDebitPrice(decimal Natural,decimal Best,decimal Midpoint,decimal Raw,decimal Tick,decimal Limit,decimal RawWorst);
/// <summary>Original composer's arithmetic and tick-callback order, shared with snapshot consumers.</summary>
public static class CompositionSignedDebitMath
{
 public static CompositionSignedDebitPrice Calculate(decimal natural,decimal best,decimal midpointToNaturalFraction,decimal maximumAdverseMoveTicks,Func<decimal,decimal> tickAtPrice)
 {
  var mid=(natural+best)/2;var raw=mid+midpointToNaturalFraction*(natural-mid);
  decimal resolvedTick=0;decimal Tick(decimal price){resolvedTick=tickAtPrice(price);return resolvedTick;}
  var limit=EsDailyCompositionRoundingPolicy.FloorTwice(raw,Tick);
  return new(natural,best,mid,raw,resolvedTick,limit,limit+maximumAdverseMoveTicks*resolvedTick);
 }
 public static decimal Worst(decimal rawWorst,Func<decimal,decimal> tickAtPrice){var tick=tickAtPrice(rawWorst);return decimal.Floor(rawWorst/tick)*tick;}
}
