using System.Text.Json;
using Ifm.SnapshotNativeFeedOwner;
using Ifm.SnapshotNativeJournalOwner;
using Ifm.SnapshotNativeJournalRoot;
using Ifm.SnapshotNormalQualification;
using Npgsql;
using TomasAI.IFM.Application.Backtesting.CaseAccess;
using TomasAI.IFM.Application.Backtesting.CaseResources;
using TomasAI.IFM.Application.Backtesting.CaseSupervision;
namespace Ifm.SnapshotNativeJournalControllerObservation;
public sealed record ControllerObservationIdentity(Guid RunId,long Generation,string Database,string RuntimePrincipal,string ObservedPrincipal,string SystemIdentifier,bool TransactionReadOnly,int SqlBackendPid,DateTimeOffset PhysicallyObservedAtUtc);
internal sealed record ObservedControllerDatabase(string Database,string Principal,string SystemIdentifier,string TransactionReadOnly,bool Administrator,bool Recovery,string DatabaseMarker,string DatabaseOwner,string RuntimeRoleMarker,int RuntimeConnectionLimit,bool RuntimeSuperuser,bool RuntimeCreateDatabase,bool RuntimeCreateRole,bool RuntimeReplication,int BackendPid);
/// <summary>Opaque controller-owned, read-only run-database observer. No credentials/transaction or
/// service provider escape. This is separate from the four-connection runtime role and never enters
/// source actor DI. Every query remains under the original source physical IO/cleanup deadline.</summary>
public sealed class NativeJournalControllerObservationPort:IDisposable
{
 readonly string connection,administrator,system,marker;readonly CaseResourcePlan plan;readonly CaseResourceBackendReceipt receipt;
 readonly NativeJournalSourceScope scope;readonly NativeJournalInstrumentSource instrument;readonly AttemptSupervisor owner;
 readonly CaseAccessSession access;readonly Action fence;readonly List<ControllerObservationIdentity> observed=[];readonly SemaphoreSlim serial=new(1,1);
 Task? active;int state;bool disposed;
 NativeJournalControllerObservationPort(string connection,string administrator,string system,CaseResourcePlan plan,CaseResourceBackendReceipt receipt,NativeJournalSourceScope scope,NativeJournalInstrumentSource instrument,AttemptSupervisor owner,CaseAccessSession controller,Action fence)
 {
  this.connection=connection;this.administrator=administrator;this.system=system;this.plan=plan;this.receipt=receipt;this.scope=scope;this.instrument=instrument;this.owner=owner;this.fence=fence;
  marker=Marker(receipt.Claim);var destination=Destination(plan,administrator);access=new(new(1,controller.Subject,[new("postgres-admin","connect",destination),new("postgres-admin","read",destination)],32,16),()=>{fence();controller.Require("postgres-admin",destination,"connect");controller.Require("postgres-admin",destination,"read");});
 }
 public static async Task<NativeJournalControllerObservationPort> BindAsync(string administratorConnectionString,string expectedAdministrator,string expectedSystemIdentifier,CaseResourcePlan plan,CaseResourceBackendReceipt provision,NativeJournalSourceScope scope,NativeJournalInstrumentSource instrument,AttemptSupervisor originalOwner,CaseAccessSession controllerAccess,Action requireOriginalControl,CancellationToken token)
 {
  var normalized=ValidateBinding(administratorConnectionString,expectedAdministrator,expectedSystemIdentifier,plan,provision,scope,instrument,originalOwner,controllerAccess);
  originalOwner.RequireAdmission();requireOriginalControl();var port=new NativeJournalControllerObservationPort(normalized,expectedAdministrator,expectedSystemIdentifier,plan,provision,scope,instrument,originalOwner,controllerAccess,requireOriginalControl);
  try{var work=originalOwner.RunIoAsync(ct=>port.ReadAsync(false,ct),token);port.active=work;await work.ConfigureAwait(false);return port;}catch(Exception primary){try{if(port.active?.IsCompleted!=false)port.Dispose();}catch(Exception cleanup){primary.Data["ControllerObserverCleanupFailure"]=cleanup.ToString();}throw;}
 }
 internal static string ValidateBinding(string connection,string administrator,string system,CaseResourcePlan plan,CaseResourceBackendReceipt provision,NativeJournalSourceScope scope,NativeJournalInstrumentSource instrument,AttemptSupervisor owner,CaseAccessSession controller)
 {
  scope.ReadLimits.Validate();
  var t=plan.Validate();var c=provision.Claim;var at=plan.Attempt;var a=controller.Subject;
  if(plan.Bindings.AccountRole!="component-only"||plan.Bindings.PostgresHost!="127.0.0.1"||plan.Bindings.PostgresPort!=15432||plan.Bindings.NatsUrl!="nats://127.0.0.1:14222"||provision.Version!=2||c.Version!=2||c.RunId!=at.RunId||c.Generation!=at.Generation||c.SubmittedRequestSha256!=at.SubmittedRequestSha256||c.ResolvedCaseSha256!=at.ResolvedCaseSha256||c.ControllerEpoch!=at.OwnerEpoch||c.ControllerId==Guid.Empty||c.InfrastructureInstance!=plan.Bindings.InfrastructureInstance||c.TargetRegistrySha256!=plan.TargetRegistrySha256||c.NamespaceKey!=t.NamespaceKey||c.PostgresDatabase!=t.PostgresDatabase||c.RuntimePrincipal!=t.RuntimePrincipal||c.NatsAccount!=t.NatsAccount||c.MutableDirectory!=t.MutableDirectory||provision.PostgresDatabase!=t.PostgresDatabase||provision.RuntimePrincipal!=t.RuntimePrincipal||provision.PostgresSystemIdentifier!=system||a.RunId!=at.RunId||a.Generation!=at.Generation||a.ControllerEpoch!=at.OwnerEpoch||a.SubmittedRequestSha256!=at.SubmittedRequestSha256||a.ResolvedCaseSha256!=at.ResolvedCaseSha256||owner.Identity.RunId!=at.RunId||owner.Identity.Generation!=at.Generation||owner.Identity.SubmittedRequestSha256!=at.SubmittedRequestSha256||scope.RunId!=at.RunId||scope.Generation!=at.Generation||scope.Session.ScopeId!=at.RunId||!scope.Session.HistoryId.IsValid||scope.Session.SourceLineage!="RawWithInitialBarCalibration.v1"||scope.NativeEpoch==Guid.Empty||scope.JournalEpoch==Guid.Empty||instrument.Dataset!="GLBX.MDP3"||instrument.Publisher==0||instrument.Instrument==0||system.Length is <1 or >32||!system.All(char.IsAsciiDigit))throw new InvalidDataException("JOURNAL.CONTROLLER_OBSERVER.EXACT_ORIGINAL_BINDING_REQUIRED");
  var b=new NpgsqlConnectionStringBuilder(connection);if(b.Host!="127.0.0.1"||b.Port!=15432||b.Username!=administrator||administrator==t.RuntimePrincipal||string.IsNullOrWhiteSpace(administrator)||administrator.Length>128||string.IsNullOrEmpty(b.Password)||b.Password.Length>4096||b.Database!="postgres"&&b.Database!=t.PostgresDatabase)throw new InvalidDataException("JOURNAL.CONTROLLER_OBSERVER.PRIVATE_ADMIN_ONLY");
  b.Database=t.PostgresDatabase;b.Pooling=false;b.Timeout=Math.Min(owner.Profile.IoSeconds,30);b.CommandTimeout=Math.Min(owner.Profile.IoSeconds,30);b.ApplicationName="IFM.NativeJournal.ControllerRead."+at.RunId.ToString("N");return b.ConnectionString;
 }
 public IReadOnlyList<ControllerObservationIdentity> IdentityReceipts{get{lock(observed)return observed.ToArray();}}
 public CaseAccessSnapshot AccessEvidence=>access.Snapshot();
 public void RequireScope(NativeFeedOwnedRequest request,NativeJournalSourceScope expected,NormalAuditPrivateBindings resources,AttemptSupervisor originalOwner)
 {RequireSameOwner(owner,originalOwner);if(disposed||expected!=scope||resources.Request!=plan.Bindings||resources.Provisioning.Claim!=receipt.Claim||request.RunId!=scope.RunId||request.Generation!=scope.Generation||request.SubmittedRequestSha256!=plan.Attempt.SubmittedRequestSha256||request.NativeEpoch!=scope.NativeEpoch||request.Dataset!=instrument.Dataset||request.Source.Publisher!=instrument.Publisher||request.Source.Instrument!=instrument.Instrument||request.Source.Contract!=scope.Session.Contract||request.Source.ValueDate!=scope.Session.Date)throw new InvalidDataException("JOURNAL.CONTROLLER_OBSERVER.SCOPE_CHANGED");}
 public Task<SourceJournalDatabaseObservation> BeforeAsync(CancellationToken token)
 {if(disposed||Interlocked.CompareExchange(ref state,1,0)!=0)throw new InvalidOperationException("JOURNAL.CONTROLLER_OBSERVER.BEFORE_ONE_SHOT");var work=owner.RunIoAsync(async ct=>(await ReadAsync(true,ct).ConfigureAwait(false))!,token);active=work;return work;}
 public Task<SourceJournalDatabaseObservation> AfterAsync()
 {if(disposed||Interlocked.CompareExchange(ref state,2,1)!=1)throw new InvalidOperationException("JOURNAL.CONTROLLER_OBSERVER.AFTER_ONE_SHOT");var work=owner.RunCleanupAsync(async ct=>(await ReadAsync(true,ct).ConfigureAwait(false))!);active=work;return work;}
 async Task<SourceJournalDatabaseObservation?> ReadAsync(bool inspect,CancellationToken ct)
 {
  await serial.WaitAsync(ct).ConfigureAwait(false);try{ObjectDisposedException.ThrowIf(disposed,this);fence();var destination=Destination(plan,administrator);
   using var connect=access.Begin("postgres-admin",destination,"connect");connect.Fence();await using var db=new NpgsqlConnection(connection);await db.OpenAsync(ct).ConfigureAwait(false);connect.Complete();
   await using var tx=await db.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead,ct).ConfigureAwait(false);using var read=access.Begin("postgres-admin",destination,"read");read.Fence();
   await using(var command=new NpgsqlCommand("SET TRANSACTION READ ONLY; SET LOCAL statement_timeout='15000ms';",db,tx))await command.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
   const string sql="SELECT current_database(),current_user,c.system_identifier::text,current_setting('transaction_read_only'),a.rolsuper,pg_is_in_recovery(),shobj_description(d.oid,'pg_database'),o.rolname,shobj_description(r.oid,'pg_authid'),r.rolconnlimit,r.rolsuper,r.rolcreatedb,r.rolcreaterole,r.rolreplication,pg_backend_pid() FROM pg_control_system() c CROSS JOIN pg_roles a CROSS JOIN pg_database d JOIN pg_roles o ON o.oid=d.datdba CROSS JOIN pg_roles r WHERE a.rolname=current_user AND d.datname=current_database() AND r.rolname=@runtime";
   ObservedControllerDatabase actual;await using(var command=new NpgsqlCommand(sql,db,tx)){command.Parameters.AddWithValue("runtime",receipt.RuntimePrincipal);await using var r=await command.ExecuteReaderAsync(ct).ConfigureAwait(false);if(!await r.ReadAsync(ct).ConfigureAwait(false))throw new InvalidDataException("JOURNAL.CONTROLLER_OBSERVER.NO_ACTUAL_IDENTITY");actual=new(r.GetString(0),r.GetString(1),r.GetString(2),r.GetString(3),r.GetBoolean(4),r.GetBoolean(5),r.IsDBNull(6)?"":r.GetString(6),r.GetString(7),r.IsDBNull(8)?"":r.GetString(8),r.GetInt32(9),r.GetBoolean(10),r.GetBoolean(11),r.GetBoolean(12),r.GetBoolean(13),r.GetInt32(14));if(await r.ReadAsync(ct).ConfigureAwait(false))throw new InvalidDataException("JOURNAL.CONTROLLER_OBSERVER.MULTIPLE_IDENTITY");}
   ValidateObserved(actual,plan,receipt,administrator,system,owner.Profile.DatabaseConnections);lock(observed){if(observed.Count>=3)throw new InvalidDataException("JOURNAL.CONTROLLER_OBSERVER.READ_BOUND");observed.Add(new(scope.RunId,scope.Generation,actual.Database,receipt.RuntimePrincipal,actual.Principal,actual.SystemIdentifier,true,actual.BackendPid,owner.PhysicalTime.GetUtcNow()));}
   var result=inspect?await NativeJournalBoundInspection.InspectAsync(db,tx,actual.Database,actual.Principal,scope.Session,scope.JournalEpoch,scope.NativeEpoch,instrument,ct).ConfigureAwait(false):null;
   read.Fence();await tx.CommitAsync(ct).ConfigureAwait(false);read.Complete();fence();return result;
  }finally{serial.Release();}
 }
 internal static void RequireSameOwner(AttemptSupervisor original,AttemptSupervisor supplied){if(!ReferenceEquals(original,supplied))throw new InvalidDataException("JOURNAL.CONTROLLER_OBSERVER.ORIGINAL_BUDGET_OBJECT_REQUIRED");}
 internal static void ValidateObserved(ObservedControllerDatabase actual,CaseResourcePlan plan,CaseResourceBackendReceipt receipt,string administrator,string system,int runtimeConnections)
 {var expected=Marker(receipt.Claim);if(actual.Database!=plan.Validate().PostgresDatabase||actual.Principal!=administrator||actual.SystemIdentifier!=system||actual.TransactionReadOnly!="on"||!actual.Administrator||actual.Recovery||actual.DatabaseMarker!=expected||actual.DatabaseOwner!=receipt.RuntimePrincipal||actual.RuntimeRoleMarker!=expected||actual.RuntimeConnectionLimit!=runtimeConnections||actual.RuntimeSuperuser||actual.RuntimeCreateDatabase||actual.RuntimeCreateRole||actual.RuntimeReplication||actual.BackendPid<=0)throw new InvalidDataException("JOURNAL.CONTROLLER_OBSERVER.ACTUAL_IDENTITY_OR_READONLY_MISMATCH");}
 internal static string Marker(CaseResourceClaim c)=>JsonSerializer.Serialize(new{Instance=c.InfrastructureInstance,RunId=c.RunId,Generation=c.Generation,TargetSha256=c.TargetRegistrySha256});
 static string Destination(CaseResourcePlan p,string administrator)=>$"postgres://127.0.0.1:15432/{p.Validate().PostgresDatabase}/{administrator}";
 public override string ToString()=>"Controller-owned read-only source observer (credentials redacted; no actor DI)";
 public void Dispose(){if(disposed)return;if(!serial.Wait(0))throw new InvalidOperationException("JOURNAL.CONTROLLER_OBSERVER.ACTUAL_READ_UNJOINED");try{disposed=true;access.Dispose();}finally{serial.Release();}}
}
