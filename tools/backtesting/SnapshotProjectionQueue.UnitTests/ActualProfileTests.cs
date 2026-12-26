using System.Text.Json;
using TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
public sealed class ActualProfileTests
{
 [Theory][InlineData("SnapshotDecision")][InlineData("StatefulSnapshotSequence")][InlineData("SnapshotWorkflowResearchComparison")]
 public void ExactNewRoleProfilesBindFiniteSplitAndMissingProjectionCannotInvoke(string name)
 {
  var root=Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,"../../../../../../.artifacts/sp11a/bootstrap-candidate-v12-20261219T2340102984619Z/worker"));
  using var manifest=JsonDocument.Parse(File.ReadAllBytes(Path.Combine(root,"runtime-bootstrap-"+name+".json")));
  var path=Path.Combine(root,"profiles",name,"profile.json");var pin=manifest.RootElement.GetProperty("Files").EnumerateArray().Single(p=>p.GetProperty("Path").GetString()==path);
  var profile=JsonSerializer.Deserialize<WorkerPinnedFile>(pin)!;var policy=JsonSerializer.Deserialize<EsDailyEffectPolicy>(File.ReadAllBytes(Path.Combine(root,"profiles",name,"effect-policy.json")),EsDailySnapshotJson.CreateOptions())!;
  var bound=SnapshotRuntimeProfiles.Resolve(profile,Enum.Parse<EsDailyProfile>(name),policy,new(128,1048576,100000));SnapshotRuntimeProfiles.RequireRuntimeReadiness(bound);
  Assert.Equal(268435456,bound.Manifest.Audit!.MaximumBytes);Assert.Equal(268435456,bound.Manifest.Projection!.MaximumBytes);Assert.Equal(1048576,bound.Manifest.Projection.MaximumEventBytes);Assert.Equal(1000,bound.Manifest.Audit.AppendTimeoutMilliseconds);Assert.Equal(30000,bound.Manifest.Projection.ShutdownTimeoutMilliseconds);
  Assert.Throws<NotSupportedException>(()=>SnapshotRuntimeProfiles.RequireRuntimeReadiness(bound with{Manifest=bound.Manifest with{Projection=null}}));
 }
}
