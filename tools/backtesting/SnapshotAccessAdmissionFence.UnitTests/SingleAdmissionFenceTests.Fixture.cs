using System.Text.Json;
using System.Text.Json.Serialization;
using TomasAI.IFM.Application.Backtesting.CaseAccess;
using TomasAI.IFM.Application.Backtesting.CaseControl;
using TomasAI.IFM.Application.Backtesting.CaseControl.Persistence;
public sealed partial class SingleAdmissionFenceTests
{
 sealed class Fixture:IDisposable
 {
  public readonly string Root=Path.Combine(Path.GetTempPath(),"ifm-single-auth-"+Guid.NewGuid().ToString("N"));public readonly VersionedControlStore Store;public readonly ControlStoreOwnerLease Owner;public readonly ControllerEffectFence Fence;public readonly ControlAttemptAddress Address;public CaseControlState State;public long Calls;
  public Fixture(){var h=new string('a',64);var inventory=LegacyControlInventory.Parse(JsonSerializer.SerializeToUtf8Bytes(new{schema="IFM.Backtesting.LegacyControlInventory.v1",version=1,scope="SingleAdmission.FileComponent",coverage="Complete",exportRevision="Controlled",sourceSchemaSha256=h,sourceSnapshotSha256=h,writerAdmissionClosed=true,operations=Array.Empty<object>()}));Store=VersionedControlStore.Open(Root,inventory);Owner=Store.AcquireOwner(Guid.NewGuid(),0);var run=Guid.NewGuid();var now=DateTimeOffset.UtcNow;State=new(Current:new(run,1,Guid.NewGuid(),h,h,h,1,Owner.Epoch,ControlPhase.Preparing,ControlOutcome.None,ControlReconciliation.NotRequired,ControlWorkerState.NotCreated,ControlEvidenceState.Pending,now,now,now.AddMinutes(1),new()),Effects:[new(Guid.NewGuid(),run,1,Owner.Epoch,"Prepare","Pending",now)]);Commit();Address=new(run,1,h,h,Owner.Epoch,Guid.NewGuid());Fence=new(Store,Owner);}
  public void Commit()=>Store.Commit(Owner,Store.Read().Revision,JsonSerializer.SerializeToNode(State,new JsonSerializerOptions{Converters={new JsonStringEnumConverter()}})!.AsObject());
  public void Stop(){State=State with{Current=State.Current! with{UserStopRequested=true}};Commit();}
  public CaseAccessSession Access()=>new(new(1,new(Address.RunId,1,Owner.Epoch,Address.SubmittedRequestSha256,Address.ResolvedCaseSha256),[new("owned-file","write",Root,true),new("owned-file","read",Root,true)],NatsRules:[new("nats://127.0.0.1:14222/owned","publish","CASE.owned")]),()=>{Calls++;Fence.Require(Address,"Prepare");});
  public void Dispose(){Owner.Dispose();Directory.Delete(Root,true);}
 }
}
