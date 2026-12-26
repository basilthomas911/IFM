using Ifm.SnapshotFinancialPostgres;
using Ifm.SnapshotNativeRawTickStore;
using TomasAI.IFM.Application.Backtesting.CaseBindings;
using TomasAI.IFM.Application.Backtesting.CaseSupervision;
using TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
using TomasAI.IFM.Application.Storage.EventSourceDb;
namespace NativeTickWriterTests;
public sealed class EstablishedSourceConstructorTests
{
 [Fact]public void Missing_owner_issued_source_proof_rejects_before_any_writer_or_SQL_work()
 {
  Assert.Throws<ArgumentNullException>(()=>new NativePostgresTickWriter((FinancialPostgresSourceProof)null!,Scope(Guid.NewGuid(),"db","principal"),new(16,1048576,4194304,4),TimeProvider.System));
 }
 [Fact]public void Actual_writer_accepts_only_original_verified_source_or_sealed_owner_issued_pair()
 {
  var constructors=typeof(NativePostgresTickWriter).GetConstructors();Assert.Equal(2,constructors.Length);
  Assert.Contains(constructors,c=>c.GetParameters()[0].ParameterType==typeof(SnapshotBoundPostgres));Assert.Contains(constructors,c=>c.GetParameters()[0].ParameterType==typeof(FinancialPostgresSourceProof));
  Assert.DoesNotContain(constructors,c=>c.GetParameters().Any(p=>p.ParameterType==typeof(IPostgresEventTransaction)));Assert.True(typeof(FinancialPostgresSourceProof).IsSealed);Assert.Empty(typeof(FinancialPostgresSourceProof).GetConstructors());
 }
 [Fact]public void Preserved_normal_constructor_still_requires_actual_verification_without_SQL_or_scope_mutation()
 {
  const long M=1048576;var run=Guid.NewGuid();var h=new string('a',64);var profile=new SupervisionProfile(h,"Controlled.RawTickCtor",240,60,30,120,5,120,40,10,64,4*M,4,4096*M,4,512*M,256*M,64*M,64*M,64,4*M,100,new(1,1,100,1000,1,1,100,100,100,100),100,100);using var owner=new AttemptSupervisor(profile,AttemptBudgetIdentity.Create(Guid.NewGuid(),h,DateTimeOffset.UtcNow,profile).BindRun(run,1),_=>{});
  var request=new RuntimeBindingRequest(run,1,h,Guid.NewGuid().ToString("N"),Path.GetFullPath(Path.Combine(Path.GetTempPath(),"ifm-raw-constructor-"+run.ToString("N"))),"127.0.0.1",15432,"nats://127.0.0.1:14222","pg-runtime","nats-runtime","NoFinancialAccount");var target=request.Validate();var transactions=new Uninvoked();var unverified=new SnapshotBoundPostgres(transactions,owner,request);
  var error=Assert.Throws<InvalidDataException>(()=>new NativePostgresTickWriter(unverified,Scope(run,target.PostgresDatabase,target.RuntimePrincipal),new(16,1048576,4194304,4),TimeProvider.System));Assert.Equal("RAW_TICK.ACTUAL_VERIFIED_PRIVATE_POSTGRES_AND_PHYSICAL_OBSERVER_REQUIRED",error.Message);Assert.Equal(0,transactions.Calls);Assert.Null(unverified.VerifiedIdentity);
 }
 static NativeTickStoreScope Scope(Guid run,string database,string principal)=>new(run,1,database,principal,"GLBX.MDP3","ES20261218",new(2026,11,4),Guid.NewGuid(),10252,1);
 sealed class Uninvoked:IPostgresEventTransaction
 {
  public int Calls;Task<T> Unexpected<T>(){Calls++;throw new InvalidOperationException("No SQL permitted in constructor guard test");}
  public Task<T> ExecuteOnceAsync<T>(Func<EnlistedEventTransaction,CancellationToken,Task<T>> work,CancellationToken token=default)=>Unexpected<T>();
  public Task<T> ExecuteAsync<T>(Func<EnlistedEventTransaction,CancellationToken,Task<T>> work,CancellationToken token=default)=>Unexpected<T>();
  public Task<T> ExecuteReadOnlySnapshotAsync<T>(Func<EnlistedEventTransaction,CancellationToken,Task<T>> work,CancellationToken token=default)=>Unexpected<T>();
 }
}

