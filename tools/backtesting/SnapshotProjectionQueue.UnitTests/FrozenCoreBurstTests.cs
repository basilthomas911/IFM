using System.Text.Json;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
using TomasAI.IFM.Application.Storage.EsDailySnapshot;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
public sealed class FrozenCoreBurstTests
{
 [Fact]public async Task ThreeLargestH2GroupsUseTwoDeclared256MiBPoolsWithoutProjectionOwningAppendDeadline()
 {
  var root=Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,"../../../../../../"));
  var path=Path.Combine(root,".artifacts/sp10/provenance-rebound-v11/20261219T225815870546Z/matrix12/AfternoonBullFade.StatefulOneShot/case.json");
  Assert.Equal("3ed4846799aabad32d924773ab5b0d0d6141220a3d8864c5fad97a5e36817b8d",Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(path))));
  using var document=JsonDocument.Parse(File.ReadAllBytes(path));var limits=new EsDailyCanonicalLimits(128,1048576,100000);
  var snapshots=document.RootElement.GetProperty("snapshots").EnumerateArray().Select(v=>JsonSerializer.Deserialize<EsDailyStrategySnapshot>(v,EsDailySnapshotJson.CreateOptions())!).ToArray();Assert.Equal(12,snapshots.Length);
  var release=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);var entered=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
  await using var projection=new SnapshotBoundedAuditDelivery(new(1024,268435456,1048576,30000),async(_,ct)=>{entered.TrySetResult();await release.Task.WaitAsync(ct);},TimeProvider.System);await projection.StartAsync();
  await using var audit=new EsDailyBoundedAuditSink(async(value,token)=>{await projection.PublishAsync(new([value]),token);return new EsDailyAuditAppendReceipt(true,null,null);},new(1024,268435456,256,67108864,128,TimeSpan.FromSeconds(1),TimeSpan.FromSeconds(1),TimeSpan.FromSeconds(30)),limits);await audit.StartAsync();
  try{
   foreach(var snapshot in snapshots){await audit.RecordSnapshotAsync(snapshot,default);foreach(var stage in Enum.GetValues<EsDailyOperator>())await audit.RecordAsync(snapshot,new(){DecisionId=Guid.NewGuid().ToString("D"),Identity=snapshot.Identity,SnapshotHash=snapshot.SnapshotHash!,Operator=stage,ExecutionStatus=EsDailyExecutionStatus.Evaluated,BusinessDecision=EsDailyBusinessDecision.NotApplicable,RecordingIdentity=EsDailyRecordingIdentity.Actor,EvaluatorVersion="ProjectionBurst.NotStrategyQualification",ReasonCode="RECORDER.FIXTURE",Explanation="Controlled recording tuple; no strategy evaluated."},default);}
   await entered.Task;await audit.DrainAsync();Assert.Equal(84,audit.Status.Committed);Assert.Equal(12,audit.Status.Finalized);Assert.Equal(0,audit.Status.Dropped);Assert.Equal(0,audit.Status.AppendUnconfirmed);Assert.Equal(84,projection.Status.Accepted);Assert.Equal(0,projection.Status.Projected);Assert.InRange(projection.Status.RetainedBytes,1,268435456);
  }finally{release.TrySetResult();await audit.StopAsync();await projection.DrainAsync();await projection.StopAsync();}
  Assert.Equal(84,projection.Status.Projected);Assert.Equal(0,projection.Status.Failed);Assert.Equal(0,projection.Status.Rejected);
 }
}

