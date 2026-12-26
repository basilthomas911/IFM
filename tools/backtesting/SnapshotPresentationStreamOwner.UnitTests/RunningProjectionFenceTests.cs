using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Ifm.SnapshotPresentationStreamOwner;
using TomasAI.IFM.Application.Backtesting.CaseControl;
using TomasAI.IFM.Application.Backtesting.CaseControl.Persistence;
using TomasAI.IFM.Application.Backtesting.CaseSupervision;
public sealed class RunningProjectionFenceTests
{
 sealed class Fixture:IAsyncDisposable
 {
  public readonly string Parent=Path.GetFullPath(Path.GetTempPath()).TrimEnd(Path.DirectorySeparatorChar);public readonly string Root;public readonly Guid Run=Guid.NewGuid();public readonly VersionedControlStore Store;public readonly ControlStoreOwnerLease Lease;public readonly AttemptSupervisor Owner;public ControlAttempt Attempt;public readonly ControlAttemptAddress Address;
  public Fixture(){Root=Path.Combine(Parent,"ifm-presentation-running-fence-"+Guid.NewGuid().ToString("N"));var h=new string('a',64);var inventory=LegacyControlInventory.Parse(JsonSerializer.SerializeToUtf8Bytes(new{schema="IFM.Backtesting.LegacyControlInventory.v1",version=1,scope="ControlledProjectionFenceOnly",coverage="Complete",exportRevision="1",sourceSchemaSha256=h,sourceSnapshotSha256=h,writerAdmissionClosed=true,operations=Array.Empty<object>()}));Store=VersionedControlStore.Open(Root,inventory);Lease=Store.AcquireOwner(Guid.NewGuid(),0);var p=new SupervisionProfile(h,"ControlledProjectionOnly",120,30,10,20,10,10,10,10,32,1048576,4,268435456,2,104857600,10485760,10485760,10485760,100,1048576,100,new(1,1,100,1000,2,2,100,200,1048576,65536),100,100);Owner=new(p,AttemptBudgetIdentity.Create(Guid.NewGuid(),h,DateTimeOffset.UtcNow,p),_=>{});Owner.BindRun(Run,7);Address=new(Run,7,h,new('b',64),Lease.Epoch);Attempt=new(Run,7,Owner.Identity.StartOperationId,h,new('b',64),new('c',64),0,Lease.Epoch,ControlPhase.Running,ControlOutcome.None,ControlReconciliation.NotRequired,ControlWorkerState.Running,ControlEvidenceState.Pending,DateTimeOffset.UtcNow,DateTimeOffset.UtcNow,DateTimeOffset.UtcNow.AddHours(1),new JsonObject(),AdmissionClosed:false);Commit();}
  public void Commit(){var json=JsonSerializer.SerializeToNode(new CaseControlState(Current:Attempt),new JsonSerializerOptions{Converters={new JsonStringEnumConverter()}})!.AsObject();Store.Commit(Lease,Store.ReadCurrent(Lease).Revision,json);}
  public void Require()=>new PresentationRunningProjectionFence(Store,Lease,Address,Owner).Require();
  public async ValueTask DisposeAsync(){Lease.Dispose();await Owner.JoinAsync();Owner.Dispose();if(!Path.GetFullPath(Root).StartsWith(Parent+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))throw new InvalidOperationException();if(Directory.Exists(Root))Directory.Delete(Root,true);}
 }
 [Fact]public async Task Actual_owned_store_and_original_budget_allow_only_current_running_projection_scope(){await using var f=new Fixture();f.Require();f.Require();Assert.True(f.Store.CurrentReadMeasurements.Succeeded>=2);}
 [Theory][InlineData("stop")][InlineData("sealed")][InlineData("phase")][InlineData("failure")][InlineData("run")][InlineData("generation")][InlineData("request")][InlineData("originalStart")]
 public async Task Changed_authoritative_head_rejects_without_reusing_prior_running_decision(string fault){await using var f=new Fixture();f.Require();f.Attempt=fault switch{"stop"=>f.Attempt with{UserStopRequested=true},"sealed"=>f.Attempt with{AdmissionClosed=true},"phase"=>f.Attempt with{Phase=ControlPhase.Finalizing},"failure"=>f.Attempt with{MandatoryFailure="ControlledActualFailure"},"run"=>f.Attempt with{RunId=Guid.NewGuid()},"generation"=>f.Attempt with{Generation=8},"request"=>f.Attempt with{SubmittedRequestSha256=new('d',64)},_=>f.Attempt with{StartOperationId=Guid.NewGuid()}};f.Commit();Assert.Throws<InvalidDataException>(f.Require);}
 [Fact]public async Task Losing_actual_owner_lease_never_authorizes_restore_from_retained_previous_head(){await using var f=new Fixture();f.Require();f.Lease.Dispose();Assert.Throws<ControlStoreException>(f.Require);}
}
