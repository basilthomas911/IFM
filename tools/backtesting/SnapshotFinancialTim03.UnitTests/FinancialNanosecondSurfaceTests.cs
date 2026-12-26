using Ifm.SnapshotFinancialComposition;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Shared.EventModelActor;
public sealed class FinancialNanosecondSurfaceTests
{
 static EsDailyClockMapping Mapping()
 {
  EsDailyNumber N(string s,string unit)=>new(EsDailyNumericType.Int64,unit,"ControlledTIM03",s);
  return new("Identity","1","Original.UTC","Scenario.UTC","Physical.Monotonic",N("0","ns"),N("0","ns"),N("1","ratio"),N("1","ratio"));
 }
 [Theory][InlineData(1L)][InlineData(99L)][InlineData(100L)][InlineData(101L)][InlineData(1793802780000001001L)]
 public async Task Financial_datetime_emulator_and_origin_use_existing_ceiling_while_source_ns_remain_exact(long original)
 {
  var run=Guid.NewGuid();var generation=Guid.NewGuid();await using var clock=new SnapshotFinancialClock(Mapping(),run,generation,new(4,16),_=>ValueTask.CompletedTask,original);
  var expected=ReplayInputMerge.ClockInstant(original);Assert.Equal(expected,clock.GetUtcNow());Assert.Equal(original,clock.GetTimestamp());
  var emulator=new SnapshotFinancialEmulatorClock(clock,run,23,generation);Assert.Equal(expected.UtcDateTime,emulator.UtcNow);
  var frame=Guid.NewGuid();using var current=clock.EnterReplayFrame(run,generation,frame);var origin=MessageOrigins.Capture(new object(),clock);
  Assert.Equal(expected,origin.OriginatedAtUtc);Assert.Equal(frame,origin.ReplayFrameId);Assert.Equal(run,origin.RunId);Assert.Equal(generation,origin.Generation);
  await clock.AdvanceAndDrainAsync(original,0,default);Assert.Equal(original,clock.GetTimestamp());Assert.Equal(expected,clock.GetUtcNow());
  // Existing nonfinancial source/scenario implementation is deliberately unchanged.
  var scenario=new SnapshotScenarioClock(Mapping());scenario.Advance(original,0);Assert.Equal(DateTimeOffset.UnixEpoch.AddTicks(original/100),scenario.GetUtcNow());Assert.Equal(original,scenario.GetTimestamp());
 }
 [Fact]public async Task Nonaligned_relative_timer_keeps_exact_ns_order_and_uses_ceiling_on_every_public_callback_surface()
 {
  var run=Guid.NewGuid();var generation=Guid.NewGuid();var calls=0;await using var clock=new SnapshotFinancialClock(Mapping(),run,generation,new(4,16),_=>ValueTask.CompletedTask,1001);
  var emulator=new SnapshotFinancialEmulatorClock(clock,run,23,generation);using var frame=clock.EnterReplayFrame(run,generation,Guid.NewGuid());
  using var timer=clock.Schedule("ControlledCallback_NotBrokerOrStrategy",TimeSpan.FromTicks(1),Timeout.InfiniteTimeSpan,_=>
  {
   calls++;Assert.Equal(1101,clock.GetTimestamp());Assert.Equal(ReplayInputMerge.ClockInstant(1101),clock.GetUtcNow());Assert.Equal(clock.GetUtcNow().UtcDateTime,emulator.UtcNow);Assert.Equal(clock.GetUtcNow(),MessageOrigins.Capture(new object(),clock).OriginatedAtUtc);return ValueTask.CompletedTask;
  });
  await clock.AdvanceAndDrainAsync(1100,0,default);Assert.Equal(0,calls);await clock.AdvanceAndDrainAsync(1101,1,default);Assert.Equal(1,calls);Assert.Equal(1101,clock.GetTimestamp());
 }
}
