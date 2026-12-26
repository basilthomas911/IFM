using TomasAI.IFM.Application.Backtesting.Replay;
public sealed class ConsumedNativeClockContractTests
{
 [Fact]public void Actual_consumed_managed_clock_covers_original_non_tick_aligned_nanoseconds()
 {
  const long ns=1793822400000000099;var actual=ReplayInputMerge.ClockInstant(ns);var expected=DateTimeOffset.UnixEpoch.AddTicks(ns/100+1);Assert.Equal(expected,actual);Assert.True(checked((actual.UtcTicks-DateTimeOffset.UnixEpoch.UtcTicks)*100)>=ns);
 }
}
