using System.Text.Json;
using Ifm.SnapshotNativeFeedOwner;
using Ifm.SnapshotNativeJournalOwner;
using TomasAI.IFM.Application.Backtesting.CaseAccess;
using TomasAI.IFM.Application.Backtesting.CaseBindings;
using TomasAI.IFM.Application.Backtesting.CaseSupervision;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
namespace NativeJournalOwnerTests;
public sealed class AccessAndAdmissionTests
{
 static NativeFeedOwnedRequest Native(){using var doc=JsonDocument.Parse(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,"native-source-shape.json")));return doc.RootElement.GetProperty("Request").Deserialize<NativeFeedOwnedRequest>()!;}
 static (NativeFeedOwnedRequest,RuntimeBindingRequest,CaseAccessPolicy) Policy()
 {
  var n=Native();var r=new RuntimeBindingRequest(n.RunId,n.Generation,n.SubmittedRequestSha256,Guid.NewGuid().ToString("N"),Path.GetFullPath(Path.Combine(Path.GetTempPath(),"native-journal-policy-"+Guid.NewGuid().ToString("N"))),"127.0.0.1",15432,"nats://127.0.0.1:14222","pg-source","nats-source","NoFinancialAccount");var dummy=new WorkerPinnedFile(Path.Combine(n.MutableDirectory,"declared-admission.json"),64,new('a',64));return(n,r,NativeJournalAccess.Policy(n,dummy,dummy,r));
 }
 [Fact]public void Exact_normal_source_and_contract_query_are_allowed_only_on_the_owned_NATS_route()
 {
  var(n,r,p)=Policy();using var access=new CaseAccessSession(p,()=>{});var route=r.NatsUrl+"/"+r.Validate().RuntimePrincipal;
  access.RequireNats(route,"subscribe","Command.>");access.RequireNats(route,"subscribe","Query.>");access.RequireNats(route,"publish","Command.EsDailyStrategySessionCommand.ObserveEsDailyFrames.original");access.RequireNats(route,"request","Query.FuturesContractQuery.GetFuturesContract.ES20261218");Assert.DoesNotContain(access.Snapshot().Counters,c=>c.Denied>0);
 }
 [Theory][InlineData("Command.EsDailyPortfolioExecution.SubmitOpening.1")][InlineData("Command.PortfolioOrder.Submit.1")][InlineData("Query.BankAccountQuery.Get.1")]
 public void Disabled_financial_or_other_actor_is_rejected_before_socket_publication(string subject)
 {
  var(_,r,p)=Policy();using var access=new CaseAccessSession(p,()=>{});var e=Assert.Throws<CaseAccessException>(()=>access.RequireNats(r.NatsUrl+"/"+r.Validate().RuntimePrincipal,"publish",subject));Assert.Equal("ACCESS.NATS.UNDECLARED_RESOURCE",e.Code);
 }
 [Fact]public void Foreign_NATS_account_cannot_reuse_the_two_source_actor_patterns()
 {
  var(_,r,p)=Policy();using var access=new CaseAccessSession(p,()=>{});Assert.Throws<CaseAccessException>(()=>access.RequireNats(r.NatsUrl+"/foreign","publish","Command.EsDailyStrategySessionCommand.ObserveEsDailyFrames.original"));
 }
 [Fact]public void Private_normal_SQL_is_scoped_to_the_actual_derived_database_and_principal()
 {
  var(_,r,p)=Policy();var t=r.Validate();using(var access=new CaseAccessSession(p,()=>{}))access.Require("postgres-application",$"postgres://127.0.0.1:15432/{t.PostgresDatabase}/{t.RuntimePrincipal}","write");using(var access=new CaseAccessSession(p,()=>{}))Assert.Throws<CaseAccessException>(()=>access.Require("postgres-application",$"postgres://127.0.0.1:15432/postgres/{t.RuntimePrincipal}","write"));
 }
 [Fact]public void A_different_runtime_request_cannot_add_native_or_source_access_to_this_subject()
 {
  var(n,r,_)=Policy();var dummy=new WorkerPinnedFile(Path.Combine(n.MutableDirectory,"declared.json"),64,new('a',64));Assert.Throws<InvalidDataException>(()=>NativeJournalAccess.Policy(n,dummy,dummy,r with{RunId=Guid.NewGuid()}));
 }
 [Fact]public void False_source_journal_admission_rejects_before_native_or_actor_work()
 {
  var(n,_,p)=Policy();const long M=1048576;var h=new string('a',64);var profile=new SupervisionProfile(h,"Controlled.NativeSourceAdmission",240,60,30,120,5,120,40,10,64,4*M,4,4096*M,4,512*M,256*M,64*M,64*M,64,4*M,100,new(1,1,100,1000,1,1,100,100,100,100),100,100);using var owner=new AttemptSupervisor(profile,AttemptBudgetIdentity.Create(Guid.NewGuid(),n.SubmittedRequestSha256,DateTimeOffset.UtcNow,profile).BindRun(n.RunId,n.Generation),_=>{});using var access=new CaseAccessSession(p,()=>owner.RequireAdmission());var clock=new ReplayTimeProvider(n.InitialUtc,new(n.RunId,n.Generation),64);var barrier=new ReplayCausalBarrier(clock.Identity,64);
  var draft=new NativeJournalOwnerAdmission("IFM.SP16.NativeSourceJournalAdmission.v1",false,true,"NativeSourceJournalOnly",OwnedNativeJournalSourceSession.RequestSha256(n),false,OwnedNativeJournalSourceSession.EmptyHistoryMode);
  var e=Assert.Throws<InvalidDataException>(()=>NativeJournalOwnerGuards.Require(n,owner,access,clock,barrier,draft,draft.RequestSha256));Assert.Equal("FEED.OWNER.NOT_ADMITTED_NONFINANCIAL_PROFILE",e.Message);Assert.Equal(0,owner.Snapshot().UnjoinedEffects);
 }
}

