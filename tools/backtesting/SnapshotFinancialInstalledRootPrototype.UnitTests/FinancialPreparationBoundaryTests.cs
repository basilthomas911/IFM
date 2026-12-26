using Ifm.SnapshotFinancialNormalRoot;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
public sealed class FinancialPreparationBoundaryTests
{
 [Theory][InlineData(1000,1000)][InlineData(1001,1100)][InlineData(1099,1100)][InlineData(1100,1100)][InlineData(1101,1200)]
 public void Exact_raw_boundary_maps_only_to_same_original_TIM03_instant(long raw,long logical){var b=FinancialPreparationClockBoundary.FromOriginal(raw);Assert.Equal(raw,b.OriginalRawNanoseconds);Assert.Equal(logical,b.LogicalUtcNanoseconds);Assert.InRange(b.LogicalUtcNanoseconds-raw,0,99);}
 [Fact]public async Task Actual_fractional_financial_clock_publication_is_read_at_mapped_UTC_cut_without_raw_rewrite_or_future_tolerance()
 {
  EsDailyNumber N(string n,string u)=>new(EsDailyNumericType.Int64,u,"ControlledBoundaryTest",n);
  await using var clock=new SnapshotFinancialClock(new("Identity","1","Original.UTC","Scenario.UTC","Physical.Monotonic",N("0","ns"),N("0","ns"),N("1","ratio"),N("1","ratio")),Guid.NewGuid(),Guid.NewGuid(),new(4,4),_=>ValueTask.CompletedTask,1001);
  var available=checked((clock.GetUtcNow().UtcTicks-DateTime.UnixEpoch.Ticks)*100);var mapped=FinancialPreparationClockBoundary.FromOriginal(clock.GetTimestamp());Assert.Equal(1100,available);var memory=new EsDailySnapshotPreparationMemory();var date=new DateOnly(2026,11,4);var projection=new EsDailyAuthorizedSnapshotProjection("ES20261218",date,"ControlledAuthorityInputOnly",available,EsDailyField<EsDailyResolvedConfiguration>.Missing("No configuration or Ready is fabricated by this clock test"),null,"ControlledBoundaryOnly");memory.Publish(projection);Assert.Null(memory.Read("ES20261218",date,clock.GetTimestamp()));Assert.Same(projection,memory.Read("ES20261218",date,mapped.LogicalUtcNanoseconds));memory.Publish(projection with{AvailableNs=1101});Assert.Same(projection,memory.Read("ES20261218",date,mapped.LogicalUtcNanoseconds));Assert.Equal(1001,clock.GetTimestamp());Assert.Throws<InvalidDataException>(()=>FinancialPreparationClockBoundary.FromOriginal(0));
 }
}
