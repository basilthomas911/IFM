using System.Text.Json;
using System.Text.Json.Nodes;
using TomasAI.IFM.Application.Backtesting.CaseControl;
using TomasAI.IFM.Application.Backtesting.CaseControl.Persistence;
using TomasAI.IFM.Application.Backtesting.CaseContracts;
using TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
namespace Ifm.SnapshotWorkerIdentity.UnitTests;
public sealed class SnapshotIdentityIntegrationTests
{
 static readonly string Hash=new('a',64);static readonly DateTimeOffset At=new(2026,11,4,14,33,0,TimeSpan.Zero);
 static SnapshotWorkerOwnership Ownership()=>new(1,"CaseSnapshotWorker.v1",Guid.NewGuid(),1,Guid.NewGuid(),new(123,At.UtcTicks,"ControlledNoChild.exe",Hash),Hash,Hash,Hash,Hash);
 [Fact] public void MappingPreservesSnapshotWireOwnershipButAdvertisesEpochFenceCapability()
 {
  var source=Ownership();var identity=SnapshotWorkerControlIdentity.Create(source);Assert.Equal("CaseSnapshotWorker.v1",source.Contract);Assert.Equal("CaseWorkerEpochFence.v2",identity.ProtocolVersion);Assert.Equal(source.WorkerToken,identity.WorkerToken);Assert.Equal(source.Worker.ProcessId,identity.ProcessId);Assert.Equal(At,identity.ProcessStartedAtUtc);Assert.Equal(WorkerV2Files.Hash(JsonSerializer.SerializeToUtf8Bytes(source,WorkerV2Files.Json)),identity.ResourceOwnerSha256);
 }
 [Fact] public async Task ActualAdvanceAcceptsProductionIdentityMappingAndEntersRunning()
 {
  using var f=new Fixture(false);var initial=await f.Controller.ReadStatusAsync("cap");await f.Controller.StartAsync(new(Guid.NewGuid(),initial.Current?.Revision??0,new JsonObject{{"schemaVersion",2},{"caseSha256",Hash}}),"cap");var accepted=(await f.Controller.ReadStatusAsync("cap")).Current!;
  await f.Controller.AdvanceAsync(accepted.RunId,accepted.Generation,accepted.Revision,"cap");var running=(await f.Controller.ReadStatusAsync("cap")).Current!;Assert.Equal(ControlPhase.Running,running.Phase);Assert.Equal(ControlWorkerState.Running,running.Worker);Assert.Equal(SnapshotWorkerControlIdentity.EpochFenceProtocol,running.WorkerIdentity!.ProtocolVersion);Assert.False(running.AdmissionClosed);Assert.Equal(1,f.Boundary.Starts);Assert.Equal(0,f.Boundary.Closes);
 }
 [Fact] public async Task ActualAdvanceRejectsOldSnapshotWireStringAsControlCapability()
 {
  using var f=new Fixture(true);await f.Controller.StartAsync(new(Guid.NewGuid(),0,new JsonObject{{"schemaVersion",2},{"caseSha256",Hash}}),"cap");var accepted=(await f.Controller.ReadStatusAsync("cap")).Current!;var reply=await f.Controller.AdvanceAsync(accepted.RunId,accepted.Generation,accepted.Revision,"cap");var rejected=(await f.Controller.ReadStatusAsync("cap")).Current!;
  Assert.NotEqual(ControlPhase.Running,rejected.Phase);Assert.Equal(ControlOutcome.Failed,rejected.Outcome);Assert.Contains("version-two epoch/final-cut",reply.ToJsonString());Assert.Equal(1,f.Boundary.Starts);Assert.True(rejected.AdmissionClosed);
 }
 [Theory][InlineData(2,"CaseSnapshotWorker.v1")][InlineData(1,"Unknown")]
 public void UnknownSnapshotWireOwnershipCannotBeRelabeledAsSupportedCapability(int version,string contract)=>Assert.Throws<InvalidDataException>(()=>SnapshotWorkerControlIdentity.Create(Ownership() with{Version=version,Contract=contract}));
 sealed class Fixture:IDisposable
 {
  public readonly VersionedControlStore Store;public readonly ControlStoreOwnerLease Lease;public readonly CaseController Controller;public readonly Boundary Boundary;
  public Fixture(bool wrong){var directory=Path.Combine(Path.GetTempPath(),"ifm-snapshot-protocol-"+Guid.NewGuid().ToString("N"));var inventory=LegacyControlInventory.Parse(JsonSerializer.SerializeToUtf8Bytes(new{schema="IFM.Backtesting.LegacyControlInventory.v1",version=1,scope="ProtocolMappingComponentOnly",coverage="Complete",exportRevision="1",sourceSchemaSha256=Hash,sourceSnapshotSha256=Hash,writerAdmissionClosed=true,operations=Array.Empty<object>()}));Store=VersionedControlStore.Open(directory,inventory);Lease=Store.AcquireOwner(Guid.NewGuid(),0);Boundary=new(Store,Lease,wrong);Controller=new(Store,Lease,new Preflight(),Boundary,new Authorization(),new(TimeSpan.FromSeconds(10),TimeSpan.FromSeconds(5)));}
  public void Dispose()=>Lease.Dispose();
 }
 sealed class Preflight:ICaseControlPreflight{public Task<QualifiedControlCase> VerifyAsync(JsonObject input,CancellationToken token)=>Task.FromResult(new QualifiedControlCase(Hash,Hash,At,At.AddMinutes(5)));}
 sealed class Authorization:ICaseControlAuthorization{public ValueTask AuthorizeAsync(string cap,ControlPermission permission,CancellationToken token){token.ThrowIfCancellationRequested();if(cap!="cap")throw new UnauthorizedAccessException();return ValueTask.CompletedTask;}}
 sealed class Boundary(VersionedControlStore store,ControlStoreOwnerLease lease,bool wrong):ICaseControlWorkerBoundary
 {
  public bool SupportsEpochFenceAndFinalCut=>true;public int Starts,Closes;ControlledWorkerIdentity? identity;
  public Task PrepareAsync(ControlAttemptAddress address,JsonObject inputs,CancellationToken token){new ControllerEffectFence(store,lease).Require(address,"Prepare");return Task.CompletedTask;}
  public Task<ControlledWorkerIdentity> StartAsync(ControlAttemptAddress address,CancellationToken token){new ControllerEffectFence(store,lease).Require(address,"Start");Starts++;identity=SnapshotWorkerControlIdentity.Create(Ownership());if(wrong)identity=identity with{ProtocolVersion="CaseSnapshotWorker.v1"};return Task.FromResult(identity);}
  public Task<WorkerCloseReceipt> CloseAdmissionAsync(ControlAttemptAddress address,ControlledWorkerIdentity? worker,ControlCloseReason reason,CancellationToken token){new ControllerEffectFence(store,lease).Require(address,"CloseAdmission");Closes++;return Task.FromResult(new WorkerCloseReceipt(true,true,null,null,[],Hash,false));}
  public Task<WorkerDrainReceipt> DrainAndJoinAsync(ControlAttemptAddress address,WorkerCloseReceipt closed,CancellationToken token){new ControllerEffectFence(store,lease).Require(address,"DrainAndJoin");return Task.FromResult(new WorkerDrainReceipt(true,null,ControlReconciliation.NotRequired,true,false,[],Hash));}
  public Task<WorkerRecoveryReceipt> AuthenticateAndFenceExistingAsync(ControlAttemptAddress address,ControlledWorkerIdentity? worker,CancellationToken token)=>throw new NotSupportedException();
  public Task ResetFreshAsync(ControlAttemptAddress address,CancellationToken token)=>throw new NotSupportedException();
 }
}
