using Ifm.SnapshotPresentationStreamNormalRoot;
using TomasAI.IFM.Application.Backtesting.MarketData;
using TomasAI.IFM.Application.MarketData.Contracts;
using TomasAI.IFM.Shared.Time;
namespace SnapshotPresentationStreamNormalRoot.UnitTests;
public class RecordedRunClockTests
{
 [Fact]public async Task ActualReplayClockConstructsFileReplayAdaptersWithoutAnyIoOrReadiness()
 {
  var run=Guid.NewGuid();const long ns=1793802780000000001;
  var clock=PresentationStreamQueryRoot.CreateRecordedRunClock(ns,run,3);
  var identity=(IMessageFrameClockIdentity)clock;
  Assert.Equal(run,identity.RunId);Assert.NotNull(identity.Generation);Assert.NotEqual(Guid.Empty,identity.Generation);
  Assert.Equal(DateTimeOffset.UnixEpoch.AddTicks(ns/100+1),clock.GetUtcNow());Assert.Equal(32,PresentationStreamQueryRoot.MaximumRecordedClockTimers);
  var frame=Guid.NewGuid();using(clock.EnterReplayFrame(run,identity.Generation!.Value,frame))
  {
   await using var noCoverage=new PresentationNoMarketDataCoverage(clock);
   Assert.Equal(MarketDataRecoveryOwnership.FileReplay,noCoverage.Api.DatasetRecoveryOwnership);
   Assert.Equal(frame,identity.ReplayFrameId);
   Assert.Throws<ReplayNoCoverageException>(()=>noCoverage.Api.TryGetLastTickPrice("ES20261218",out _));
   Assert.Throws<ReplayNoCoverageException>(()=>noCoverage.Api.GetFuturesMarketHealth("ES20261218"));
   Assert.Equal(frame,identity.ReplayFrameId);
  }
  Assert.Null(identity.ReplayFrameId);
 }
 [Fact]public void UnscopedSystemClockStillFailsTheActualRustFacadeGuard()
 {Assert.Throws<ArgumentException>(()=>new PresentationNoMarketDataCoverage(TimeProvider.System));}
 [Theory][InlineData(0,1)][InlineData(1,0)]public void MissingRecordedTimeOrGenerationIsRejected(long ns,long generation)
 {Assert.ThrowsAny<Exception>(()=>PresentationStreamQueryRoot.CreateRecordedRunClock(ns,Guid.NewGuid(),generation));}
}
