using System.Text.Json;
using TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
public sealed class OptionalArtifactWireTests
{
 [Theory][InlineData(false)][InlineData(true)]public void OptionalSourcePinRosterRoundTripsWithoutRequiringCallerInitialization(bool supplied)
 {
  using var f=new ProfileBindingTests.Fixture();var id=Guid.NewGuid();var hash=new string('a',64);var artifacts=new SnapshotPreflightArtifacts(f.Pin,f.Pin,f.Pin,f.Pin,f.Pin);if(supplied)artifacts=artifacts with{SourceArtifacts=[f.Pin]};
  var data=JsonSerializer.SerializeToUtf8Bytes(artifacts,WorkerV2Files.Json);var decoded=JsonSerializer.Deserialize<SnapshotPreflightArtifacts>(data,WorkerV2Files.Json)!;Assert.Equal(supplied?1:0,decoded.SourceArtifacts.IsDefault?0:decoded.SourceArtifacts.Length);
  var invocation=new SnapshotWorkerInvocation(1,"CaseSnapshotWorker.v1",new(id,1,Guid.NewGuid(),hash,hash,f.Root,hash,hash),Guid.NewGuid(),1,Guid.NewGuid(),new(1,1,"NotAnExecutableComponentDto",hash),EsDailyProfile.SnapshotDecision,f.Pin,f.Pin,f.Pin,f.Pin,f.Pin,f.Pin,f.Pin,f.Pin,f.Pin,f.Root,f.Root);if(supplied)invocation=invocation with{SourceArtifacts=[f.Pin]};
  data=JsonSerializer.SerializeToUtf8Bytes(invocation,WorkerV2Files.Json);var roundTrip=JsonSerializer.Deserialize<SnapshotWorkerInvocation>(data,WorkerV2Files.Json)!;Assert.Equal(supplied?1:0,roundTrip.SourceArtifacts.IsDefault?0:roundTrip.SourceArtifacts.Length);
 }
}