using System.Collections.Immutable;
using Ifm.SnapshotWorker;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
public sealed class WorkerEvidenceTests
{
 static EsDailySnapshotOpeningReceipt Receipt(byte[] bytes,string evaluation="evaluation")=>new(evaluation,new('a',64),Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(bytes)),"NotDispatchedByProfile",bytes.ToImmutableArray(),null);
 [Fact]public async Task ActualPreparedBytesAreRetainedBeforeLaterDrainFailureAndDuplicateIsNotWrittenAgain()
 {
  var originals=new Dictionary<string,byte[]>();var writer=new SnapshotPreparedEvidenceWriter(2,100,(name,bytes,_)=>originals.Add(name,bytes));var receipt=Receipt([1,2,3]);
  writer.Persist([receipt]);await Assert.ThrowsAsync<TimeoutException>(async()=>{await Task.Yield();throw new TimeoutException("Actual drain failed");});
  Assert.Equal(new byte[]{1,2,3},Assert.Single(originals).Value);writer.Persist([receipt]);Assert.Single(originals);Assert.Equal(3,writer.Bytes);Assert.Equal(1,writer.Count);
 }
 [Fact]public void PreparedEvidenceRejectsChangedBytesAndExplicitFiniteBounds()
 {
  var writes=0;var writer=new SnapshotPreparedEvidenceWriter(1,3,(_,_,_)=>writes++);var receipt=Receipt([1,2,3]);writer.Persist([receipt]);
  Assert.Throws<InvalidDataException>(()=>writer.Persist([Receipt([4],"other")]));Assert.Equal(1,writes);
  Assert.Throws<InvalidDataException>(()=>new SnapshotPreparedEvidenceWriter(2,2,(_,_,_)=>writes++).Persist([receipt]));
  Assert.Throws<InvalidDataException>(()=>writer.Persist([receipt with{PreparedRequest=ImmutableArray.Create<byte>(4)}]));Assert.Equal(1,writes);
 }
 sealed class Clock:TimeProvider{long now;public override long TimestampFrequency=>TimeSpan.TicksPerSecond;public override long GetTimestamp()=>now;public void Advance(int milliseconds)=>now+=TimeSpan.FromMilliseconds(milliseconds).Ticks;}
 [Fact]public async Task SourceCommitAndProjectionAdmissionRemainSeparate()
 {
  var metrics=new SnapshotAuditDelegateMetrics(TimeProvider.System);
  foreach(var receipt in new TomasAI.IFM.Application.Storage.EsDailySnapshot.EsDailyAuditAppendReceipt[]{new(true,null,null),new(true,"ProjectionRejected","Committed source retained"),new(null,"AppendUncertain","Unknown commitment")})await metrics.ObserveAsync(()=>Task.FromResult(receipt),r=>r.Committed!=true||r.FailureCategory is not null);
  var actual=metrics.Snapshot();Assert.Equal(2,actual.SourceCommitConfirmed);Assert.Equal(1,actual.SourceCommitUnconfirmed);Assert.Equal(1,actual.ProjectionAdmissionFailed);Assert.Equal(2,actual.FailedResults);
 }
 [Fact]public async Task ActualDelegateMetricsRetainConstantSpaceMonotonicTotalsAndSeparateFailureKinds()
 {
  var clock=new Clock();var metrics=new SnapshotAuditDelegateMetrics(clock);
  Assert.True(await metrics.ObserveAsync(()=>{clock.Advance(2);return Task.FromResult(true);},result=>!result));
  Assert.False(await metrics.ObserveAsync(()=>{clock.Advance(3);return Task.FromResult(false);},result=>!result));
  await Assert.ThrowsAsync<IOException>(()=>metrics.ObserveAsync<bool>(()=>{clock.Advance(4);throw new IOException("append failed");},result=>!result));
  var actual=metrics.Snapshot();Assert.Equal(3,actual.Calls);Assert.Equal(2,actual.Completed);Assert.Equal(1,actual.FailedResults);Assert.Equal(1,actual.Thrown);Assert.Equal(0,actual.InFlight);Assert.Equal(9000000,actual.TotalElapsedNanoseconds);Assert.Equal(4000000,actual.MaximumElapsedNanoseconds);Assert.Equal("PhysicalMonotonic",actual.DurationAuthority);
 }
}
