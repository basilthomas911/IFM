using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily;
namespace TomasAI.IFM.Domain.Trade.UnitTests.Strategy.Workflow.IntrinsicTime.EsDaily;
public sealed class EsDailyPressureWindowFactsTests
{
 const long Second=1_000_000_000;
 [Fact]public void SameSecondCachePreservesExactOldAscendingSumsAndFractionalCoverage()
 {
  EsDailyPriceVolumeState? state=null;
  for(var i=1;i<=1831;i++)state=EsDailyPriceVolume.Append(state,i*Second,6000+i*.17,1+i%7*.1);
  foreach(var offset in new[]{0L,1L,500_000_000L,999_999_999L,1_000_000_000L}){
   var at=1831*Second+offset;var start=at-30*Second;var baseline=at-1830*Second;
   var window=state!.Bars.Where(b=>b.EndNs>start&&b.EndNs<=at).ToArray();var preceding=state.Bars.LastOrDefault(b=>b.EndNs<=start)??state.Bars[0];
   var coverage=Math.Max(0d,(start-Math.Max(baseline,state.FirstSourceEndNs-Second))/(double)Second);var baselineVolume=state.Bars.Where(b=>b.EndNs>baseline&&b.EndNs<=start).Sum(b=>b.Volume);var volume=window.Sum(b=>b.Volume);var variation=window.Sum(b=>b.AbsoluteChange);
   var measured=EsDailyPriceVolume.Measure(state,at);Assert.Equal(BitConverter.DoubleToInt64Bits(baselineVolume),BitConverter.DoubleToInt64Bits(measured.BaselineVolume));Assert.Equal(BitConverter.DoubleToInt64Bits(coverage),BitConverter.DoubleToInt64Bits(measured.BaselineCoverageSeconds));
   var expectedActivity=volume/30/(baselineVolume/coverage);var expectedEfficiency=(window[^1].Close-preceding.Close)/variation;
   var result=EsDailyPriceVolume.Evaluate(measured,1);Assert.Equal(BitConverter.DoubleToInt64Bits(expectedActivity),BitConverter.DoubleToInt64Bits(result.Activity!.Value));Assert.Equal(BitConverter.DoubleToInt64Bits(expectedEfficiency),BitConverter.DoubleToInt64Bits(result.Efficiency));Assert.Equal(EsDailyPriceVolume.Evaluate(state,at,1),result);
  }
 }
 [Fact]public void NewOwnerStateCannotReusePriorCachedWindow()
 {
  var first=EsDailyPriceVolume.Append(null,Second,6000,10);var second=EsDailyPriceVolume.Append(first,2*Second,6001,100);
  Assert.Equal(10,EsDailyPriceVolume.Measure(first,2*Second).RecentVolume);Assert.Equal(110,EsDailyPriceVolume.Measure(second,2*Second).RecentVolume);
 }
}
