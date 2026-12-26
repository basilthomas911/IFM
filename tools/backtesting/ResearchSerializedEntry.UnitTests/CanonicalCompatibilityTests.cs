using System.Text.Json;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily;
public sealed class CanonicalCompatibilityTests
{
 [Fact]public async Task ExistingSnapshotHashAndStrictEnumsRemainStableWithIndependentConcurrentOptions()
 {
  using var document=JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory,"Fixtures/group.json")));var snapshots=document.RootElement.GetProperty("snapshots").EnumerateArray().Select(e=>JsonSerializer.Deserialize<EsDailyStrategySnapshot>(e,EsDailySnapshotJson.CreateOptions())!).ToArray();var limits=new EsDailyCanonicalLimits(128,4*1024*1024,100000);
  await Task.WhenAll(Enumerable.Range(0,16).Select(i=>Task.Run(()=>{foreach(var snapshot in snapshots){Assert.Equal(snapshot.SnapshotHash,EsDailySnapshotWire.Hash(snapshot,limits));var options=EsDailySnapshotJson.CreateOptions();var wire=JsonSerializer.Serialize(snapshot,options);var restored=JsonSerializer.Deserialize<EsDailyStrategySnapshot>(wire,options)!;Assert.Equal(snapshot.SnapshotHash,EsDailySnapshotWire.Hash(restored,limits));}})));
  var modified=EsDailySnapshotJson.CreateOptions();var independent=EsDailySnapshotJson.CreateOptions();modified.PropertyNamingPolicy=null;modified.Converters.Clear();Assert.NotNull(independent.PropertyNamingPolicy);Assert.Single(independent.Converters);Assert.Equal("\"MorningBull\"",JsonSerializer.Serialize(EsDailyStrategyCode.MorningBull,independent));Assert.Throws<JsonException>(()=>JsonSerializer.Deserialize<EsDailyStrategyCode>("0",independent));Assert.Throws<JsonException>(()=>JsonSerializer.Deserialize<EsDailyStrategyCode>("\"999\"",independent));
 }
 [Theory][InlineData(6083.75,10,6094)][InlineData(5944.75,10,5955)][InlineData(6000,10.125,6010.25)][InlineData(6000,10.25,6010.5)]
 public void MorningBullCapPreservesOriginalStrictNextGridOperation(double dc,double threshold,double expected)
 {
  var original=(decimal)((Math.Floor((dc+threshold)*4+1e-8)+1)/4);var actual=EsDailyCalculations.MorningBullLogicalEntryCap((decimal)dc,threshold);Assert.Equal(original,actual);Assert.Equal((decimal)expected,actual);Assert.True(actual>(decimal)(dc+threshold));
 }
}
