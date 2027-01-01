using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Security.Cryptography;
using TomasAI.IFM.Application.Backtesting.CaseBindings;
using TomasAI.IFM.Application.Backtesting.CaseControl;
using TomasAI.IFM.Application.Backtesting.CaseControl.Persistence;
using TomasAI.IFM.Application.Backtesting.CaseControl.WorkerBridge;
using TomasAI.IFM.Application.Backtesting.CaseResources;
using TomasAI.IFM.Application.Backtesting.CaseAccess;
public sealed class ConcreteBackendGuardTests
{
 sealed class StopAtPrivateDatabase:Exception{}
 [Fact]public async Task ExplicitSelectorCannotReturnNullAndFallBackToLegacyResources()
 {
  using var f=new Fixture();var effects=0;
  await using var backend=new CaseOwnedResourceBackend(f.Reservations,f.Authority,f.Options((_,_,_)=>effects++,selection:_=>null!));
  var failure=await Assert.ThrowsAsync<InvalidDataException>(()=>backend.PrepareAsync(f.Plan));
  Assert.Equal("RESOURCE.PROFILE_SELECTION.NULL",failure.Message);Assert.Equal(0,effects);
 }
 [Fact]public async Task NonexecutingProfilePersistsSelectionWithoutAnyNatsSecretImageOrConnection()
 {
  using var f=new Fixture();var accesses=new List<(string Capability,string Destination,string Mode)>();
  var selection=new CaseBackendResourceSelection(1,"SnapshotDecision.Runtime.v1",new string('d',64),false);
  var options=f.Options((cap,dest,mode)=>{accesses.Add((cap,dest,mode));if(cap=="postgres-admin"&&mode=="Connect")throw new StopAtPrivateDatabase();},"BinaryPin",_=>selection);
  await using var backend=new CaseOwnedResourceBackend(f.Reservations,f.Authority,options);
  await Assert.ThrowsAsync<StopAtPrivateDatabase>(()=>backend.PrepareAsync(f.Plan));
  Assert.DoesNotContain(accesses,a=>a.Capability.StartsWith("nats",StringComparison.Ordinal)||a.Destination.Contains(":14222",StringComparison.Ordinal));
  var root=Assert.Single(Directory.GetDirectories(Path.Combine(f.Profile.ReservationRoot,"owned-backends")));
  Assert.True(File.Exists(Path.Combine(root,"pg.secret")));Assert.False(File.Exists(Path.Combine(root,"nats.secret")));
  var saved=JsonSerializer.Deserialize<CaseBackendSelectionReceipt>(File.ReadAllBytes(Path.Combine(root,"resource-selection.json")),WorkerBridgeFiles.Json)!;Assert.Equal(selection,saved.Selection);
 }
 [Fact]public async Task ChangedProfileSelectionFailsBeforeSubsequentResourceEffects()
 {
  using var f=new Fixture();var selection=new CaseBackendResourceSelection(1,"SnapshotDecision.Runtime.v1",new string('d',64),false);var connects=0;
  await using var backend=new CaseOwnedResourceBackend(f.Reservations,f.Authority,f.Options((cap,_,mode)=>{if(cap=="postgres-admin"&&mode=="Connect"){connects++;throw new StopAtPrivateDatabase();}},selection:_=>selection));
  await Assert.ThrowsAsync<StopAtPrivateDatabase>(()=>backend.PrepareAsync(f.Plan));selection=selection with{ProfileManifestSha256=new string('e',64)};
  var failure=await Assert.ThrowsAsync<InvalidDataException>(()=>backend.PrepareAsync(f.Plan));Assert.Equal("RESOURCE.PROFILE_SELECTION.CHANGED",failure.Message);Assert.Equal(1,connects);
 }
 [Fact]public async Task Joined_empty_backend_disposal_is_idempotent_and_rejects_later_allocations()
 {
  using var f=new Fixture();var effects=0;var backend=new CaseOwnedResourceBackend(f.Reservations,f.Authority,f.Options((_,_,_)=>effects++));
  await backend.DisposeAsync();await backend.DisposeAsync();
  await Assert.ThrowsAsync<ObjectDisposedException>(()=>backend.PrepareAsync(f.Plan));Assert.Equal(0,effects);Assert.False(Directory.Exists(f.Profile.ReservationRoot));
 }
 [Theory][InlineData("Endpoint")][InlineData("SystemIdentifier")][InlineData("DataOutsideRoot")][InlineData("MarkerIdentity")][InlineData("BinaryPin")]
 public async Task Invalid_backend_selected_identity_fails_before_claim_or_network(string mutation)
 {
  using var f=new Fixture();var options=f.Options((_,_,_)=>{} ,mutation);await using var backend=new CaseOwnedResourceBackend(f.Reservations,f.Authority,options);await Assert.ThrowsAnyAsync<Exception>(()=>backend.PrepareAsync(f.Plan));Assert.False(Directory.Exists(f.Profile.ReservationRoot));
 }
 [Fact]public async Task Actual_closed_access_session_denies_undeclared_marker_read_before_any_resource_effect()
 {
  using var f=new Fixture();var session=new CaseAccessSession(new(1,f.Subject,[new("owned-file","Read",Path.Combine(f.Root,"unrelated.json"))]),()=>f.Authority.Require(f.Plan,"Prepare"));await using var backend=new CaseOwnedResourceBackend(f.Reservations,f.Authority,f.Options(session.Require));var error=await Assert.ThrowsAsync<CaseAccessException>(()=>backend.PrepareAsync(f.Plan));Assert.Equal("ACCESS.UNDECLARED",error.Code);Assert.False(Directory.Exists(f.Profile.ReservationRoot));Assert.Equal(0,session.Snapshot().Counters.Sum(c=>c.Observed));
 }
 [Fact]public async Task Authorized_read_branches_are_counted_but_not_falsely_reported_as_observed_effects()
 {
  using var f=new Fixture();var session=new CaseAccessSession(new(1,f.Subject,[new("owned-file","Read",f.Marker),new("nats-process","Read",f.Executable)]),()=>f.Authority.Require(f.Plan,"Prepare"));await using var backend=new CaseOwnedResourceBackend(f.Reservations,f.Authority,f.Options(session.Require));await Assert.ThrowsAsync<CaseAccessException>(()=>backend.PrepareAsync(f.Plan));Assert.True(session.Snapshot().Counters.Sum(c=>c.Authorized)>=2);Assert.Equal(0,session.Snapshot().Counters.Sum(c=>c.Observed));Assert.False(Directory.Exists(Path.Combine(f.Profile.ReservationRoot,"owned-backends")));
 }
 sealed class Fixture:IDisposable
 {
  const string H="aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";public string Root{get;}=Path.Combine(Path.GetTempPath(),"ifm-concrete-resource-guard-"+Guid.NewGuid().ToString("N"));public string Marker=>Path.Combine(Root,"infrastructure.json");public string Data=>Path.Combine(Root,"postgres","data");public string Executable=>Path.Combine(Root,"pinned-not-executed.exe");public VersionedControlStore Store{get;}public ControlStoreOwnerLease Lease{get;}public CaseResourceEnvironmentProfile Profile{get;}public CaseResourceAuthority Authority{get;}public CaseResourceReservations Reservations{get;}public CaseResourcePlan Plan{get;}public CaseAccessSubject Subject=>new(Plan.Attempt.RunId,1,Lease.Epoch,H,H);
  public Fixture()
  {
   Directory.CreateDirectory(Data);File.WriteAllText(Executable,"Never executed by guard tests");File.WriteAllText(Path.Combine(Data,"pg_hba.conf"),"include_dir ifm-owned-hba\n");
   var inventory=LegacyControlInventory.Parse(JsonSerializer.SerializeToUtf8Bytes(new{schema="IFM.Backtesting.LegacyControlInventory.v1",version=1,scope="explicit empty isolated resource guard fixture",coverage="Complete",exportRevision="FixtureOnly",sourceSchemaSha256=H,sourceSnapshotSha256=H,writerAdmissionClosed=true,operations=Array.Empty<object>()}));Store=VersionedControlStore.Open(Path.Combine(Root,"control"),inventory);Lease=Store.AcquireOwner(Guid.NewGuid(),0);var run=Guid.NewGuid();Profile=new(2,new string('b',32),Path.Combine(Root,"runtime"),Path.Combine(Root,"claims"));Authority=new(Store,Lease,Profile);Reservations=new(Profile.ReservationRoot,Authority);Plan=new(2,new(run,1,H,H,Lease.Epoch),new(run,1,H,Profile.InfrastructureInstance,Profile.StateRoot,"127.0.0.1",15432,"nats://127.0.0.1:14222","pg-role","nats-role","emulator-account"),H);
   var current=new ControlAttempt(run,1,Guid.NewGuid(),H,H,H,1,Lease.Epoch,ControlPhase.Preparing,ControlOutcome.None,ControlReconciliation.NotRequired,ControlWorkerState.NotCreated,ControlEvidenceState.Pending,DateTimeOffset.UtcNow,DateTimeOffset.UtcNow,DateTimeOffset.UtcNow.AddMinutes(1),new());var state=new CaseControlState(LastGeneration:1,Current:current,Effects:[new(Guid.NewGuid(),run,1,Lease.Epoch,"Prepare","Pending",DateTimeOffset.UtcNow)]);Store.Commit(Lease,Store.Read().Revision,JsonSerializer.SerializeToNode(state,WorkerBridgeFiles.Json)!.AsObject());
  }
  public CaseResourceBackendOptions Options(Action<string,string,string> authorize,string? mutation=null,Func<CaseResourcePlan,CaseBackendResourceSelection>? selection=null)
  {
   File.WriteAllText(Marker,JsonSerializer.Serialize(new{Version=2,InfrastructureInstance=mutation=="MarkerIdentity"?new string('c',32):Profile.InfrastructureInstance,PostgresSystemIdentifier="1",PostgresDataDirectory=Data}));
   string Hash(string p)=>Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(p)));
   return new(){PostgresAdministratorConnectionString="Host=127.0.0.1;Port="+(mutation=="Endpoint"?5432:15432)+";Database=postgres;Username=private_admin;Password=never-used",ExpectedPostgresSystemIdentifier=mutation=="SystemIdentifier"?"wrong":"1",PrivateInfrastructureRoot=Root,ExpectedPostgresDataDirectory=mutation=="DataOutsideRoot"?Path.Combine(Path.GetTempPath(),"outside-qualified-root"):Data,InfrastructureMarkerPath=Marker,InfrastructureMarkerSha256=Hash(Marker),PostgresHbaFile=Path.Combine(Data,"pg_hba.conf"),InitialPostgresHbaSha256=Hash(Path.Combine(Data,"pg_hba.conf")),PostgresDumpExecutable=Executable,PostgresDumpExecutableSha256=Hash(Executable),PostgresRestoreExecutable=Executable,PostgresRestoreExecutableSha256=Hash(Executable),ConsoleSignalExecutable=Executable,ConsoleSignalExecutableSha256=Hash(Executable),ConsoleSignalClosedDependencies=[],NatsExecutable=Executable,NatsExecutableSha256=mutation=="BinaryPin"?H:Hash(Executable),AuthorizeAccess=authorize,AuthorizeInfrastructureCleanupAccess=authorize,ResourcesForPlan=selection,RuntimeConnectionLimit=selection is null?null:2,SuperviseInfrastructureProcess=_=>throw new InvalidOperationException("No process may start in guard tests")};
  }
  public void Dispose(){Lease.Dispose();Directory.Delete(Root,true);}
 }
}
