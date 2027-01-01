using System.Reflection;
using System.Runtime.CompilerServices;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Domain.Portfolio.Shared.Execution.EsDaily;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
namespace TomasAI.IFM.Domain.Application.UnitTests;
// Cold lifecycle tests use inert dependencies: any unexpected database/broker access fails.
// They qualify already-observed closure handling, not actual financial retirement.
public sealed class EsDailyPostFlattenFinancialTailTests
{
 static readonly BindingFlags Flags=BindingFlags.Instance|BindingFlags.NonPublic;
 static void Set(object o,string name,object? value)=>o.GetType().GetField(name,Flags)!.SetValue(o,value);
 static void Property(object o,string name,object? value)=>Set(o,"<"+name+">k__BackingField",value);
 static T Empty<T>() where T:class=>(T)RuntimeHelpers.GetUninitializedObject(typeof(T));
 static (EsDailyPaperOwner Paper,EsDailyReplayExecutionBinding Replay,EsDailyExecutionPlan Plan,EsDailySessionEntityId Session) Fixture(bool retired=true,int mismatch=0)
 {
  var run=Guid.NewGuid();var grant=Guid.NewGuid();var date=new DateOnly(2025,12,23);var session=new EsDailySessionEntityId(run,date,"ES20260320","PreparedHistorical");
  var plan=new EsDailyExecutionPlan("paper",1,1,Guid.NewGuid(),1,"hash",1,date,session.Contract,[],grant,Guid.NewGuid(),1,"reference");
  var replay=Empty<EsDailyReplayExecutionBinding>();Property(replay,"RunId",run);Property(replay,"Plan",plan);
  var paper=Empty<EsDailyPaperOwner>();var state=Activator.CreateInstance(typeof(EsDailyPaperOwner).GetNestedType("MutableRunState",BindingFlags.NonPublic)!,true)!;Set(paper,"defaultState",state);
  typeof(EsDailyPaperOwner).GetFields(Flags).Single(f=>f.FieldType==typeof(EsDailyReplayExecutionBinding)).SetValue(paper,replay);
  var evidence=new EsDailySingleActorEvidence(new(){GrantId=mismatch==2?Guid.NewGuid():grant},session with{ScopeId=mismatch==1?Guid.NewGuid():run,Contract=mismatch==3?"ES20260618":session.Contract},default,[],null!,[],null,retired);
  state.GetType().GetField("ReplayEvidence",Flags)!.SetValue(state,evidence);return(paper,replay,plan,session);
 }
 [Fact]public async Task Final_join_after_confirmed_normal_retirement_is_idempotent_without_broker_or_database_reads()
 {
  var x=Fixture();await x.Paper.CompleteReplayAsync(default);await x.Paper.CompleteReplayAsync(default);Assert.True(x.Paper.ReplayEvidence!.Retired);Assert.Null(x.Paper.ActiveGrant);
 }
 [Theory][InlineData(false,0)][InlineData(true,1)][InlineData(true,2)][InlineData(true,3)]
 public async Task Missing_or_foreign_retirement_evidence_cannot_complete(bool retired,int mismatch)
 {
  var x=Fixture(retired,mismatch);var error=await Assert.ThrowsAsync<InvalidOperationException>(()=>x.Paper.CompleteReplayAsync(default));Assert.Equal("BACKTEST.EXECUTION.OWNER_MISSING",error.Message);
 }
 sealed class Lease:IDisposable {public int Disposals;public void Dispose()=>Disposals++;}
 static (EsDailyTypedNormalFinancialComposition Composition,Lease Lease) Cache(bool retired=true,int mismatch=0)
 {
  var x=Fixture(retired,mismatch);var c=Empty<EsDailyTypedNormalFinancialComposition>();var lease=new Lease();var request=new EsDailyFinancialPublicationRequest("test",x.Replay.RunId.ToString("D"),x.Session.Contract,x.Session.Date);
  Set(c,"resources",new EsDailyNormalFinancialResources(x.Replay,x.Paper,null!,null!,null!,null!,null!,null!,null!,null!,null!,[]));Set(c,"plan",x.Plan);Set(c,"session",x.Session);Set(c,"request",request);
  Set(c,"financialCacheLifecycle",new SemaphoreSlim(1,1));Set(c,"cachedFinancialRefresh",new SemaphoreSlim(1,1));Set(c,"cachedFinancial",new EsDailyCachedFinancialAuthority(request));Set(c,"financialCacheSchedule",lease);Set(c,"financialCacheDirty",1);Set(c,"financialCacheRefreshFailure","prior");return(c,lease);
 }
 [Fact]public async Task Scheduler_retires_cache_only_after_matching_normal_closure_and_performs_no_tail_SQL_refresh()
 {
  var x=Cache();var callback=typeof(EsDailyTypedNormalFinancialComposition).GetMethod("RefreshScheduledFinancialCacheAsync",Flags)!;
  for(var n=0;n<900;n++)await (ValueTask)callback.Invoke(x.Composition,new object[]{CancellationToken.None})!;
  Assert.True(x.Composition.ObservedFinancialClosure);Assert.Equal(1,x.Lease.Disposals);Assert.Null(x.Composition.CachedFinancialRefreshFailure);Assert.Null(x.Composition.CachedFinancialValidUntilNs);
 }
 [Theory][InlineData(false,0)][InlineData(true,1)][InlineData(true,2)]
 public async Task Cache_cannot_stop_for_unconfirmed_or_foreign_closure(bool retired,int mismatch)
 {
  var x=Cache(retired,mismatch);var error=await Assert.ThrowsAsync<InvalidOperationException>(()=>x.Composition.StopFinancialCacheAsync(default).AsTask());Assert.Equal("ES_DAILY.CACHED_FINANCIAL.FINANCIAL_OWNER_RETAINED",error.Message);Assert.Equal(0,x.Lease.Disposals);
 }
}
