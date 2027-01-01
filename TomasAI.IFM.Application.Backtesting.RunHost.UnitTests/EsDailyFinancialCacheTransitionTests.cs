using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Capture;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Runtime;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Routing;
namespace TomasAI.IFM.Application.Backtesting.RunHost.UnitTests;
public sealed class EsDailyFinancialCacheTransitionTests
{
 static readonly Guid Owner=Guid.Parse("dc51073c-1253-4e56-86e4-09b0e214e699");
 static readonly EsDailyFinancialPublicationRequest Request=new("RouterTests","run-one","ES20261218",new(2026,11,9));
 static readonly long Now=EsDailyStrategyRouterAdapterTests.Trigger().GeneratedNs!.Value;
 static EsDailyCachedFinancialState State(long rev=7,long gen=10)=>new(EsDailySnapshotFinancialProjection.Missing(Request,Now) with{SourceId="TransitionFixture"},rev,gen,Owner,Now,Now+10_000_000_000);
 static EsDailyWaveFinancialInput Position(long rev=7)=>new(){AdmissionState=EsDailyStrategyAdmissionState.Normal,PositionState=EsDailyWavePositionState.Flat,AdmissionRevision=10,FinancialRevision=rev,RuntimeId=Request.Scope,TradingValueDate=Request.Session,Contract=Request.Contract,OwnerGeneration=Owner,Broker="Emulator",Account="paper",SignedQuantity=0,ObservedNs=Now};
 static EsDailyWaveFinancialInput Open(long rev=7)=>Position(rev) with{PositionState=EsDailyWavePositionState.Open,SignedQuantity=-1,EsOpenPositionCount=1,OwnedStrategy=EsDailyStrategyCode.MorningBear,OwnerClockId="bear",OwnerWaveId="epoch|bear|1",OwnerPolicyVersion="policy-v1"};
 static EsDailyStrategyRoutingResult Route(EsDailyTypedFinancialCapture capture)=>EsDailyStrategyRouter.Route(EsDailyStrategyRoutingAdapter.BuildInput(EsDailyStrategyRouterAdapterTests.Trigger(),new(null,[]){WaveFinancialInput=capture.PositionInput},Owner));
 [Fact] public void Known_change_blocks_without_losing_actual_position_or_reusing_spending_authority(){
  var cache=new EsDailyCachedFinancialAuthority(Request,"paper","Emulator");var state=State();cache.Publish(state,0);var ready=cache.Capture(Position(),Now,10,Owner,true);cache.InvalidateForKnownChange();var actual=Open();var pending=cache.Capture(actual,Now,11,Owner,false);
  Assert.Same(state.Publication,ready.AuthorityPublication);Assert.NotSame(state.Publication,pending.AuthorityPublication);Assert.True(pending.PositionInput.AuthorityRefreshPending);Assert.Null(pending.PositionInput.FinancialAuthorityUnavailableReason);Assert.Equal(EsDailyWavePositionState.Open,pending.PositionInput.PositionState);Assert.Equal(-1,pending.PositionInput.SignedQuantity);Assert.Equal(actual.AdmissionRevision,pending.PositionInput.AdmissionRevision);Assert.Equal(EsDailyRouteKind.BlockedNoTrade,Route(pending).Kind);
  var result=new EsDailyTypedWorkflowSession(()=>1).Evaluate(EsDailyStrategyRouterAdapterTests.Trigger(),new(null,[]){WaveFinancialInput=pending.PositionInput}).Runtime;Assert.Empty(result.Decisions);Assert.Empty(result.Group.Snapshots);
  for(var i=0;i<100;i++)Assert.Same(pending.PositionInput,cache.Capture(actual,Now,11,Owner,false).PositionInput);
 }
 [Fact] public void New_authority_old_position_gap_is_blocked_until_matching_pair(){
  var cache=new EsDailyCachedFinancialAuthority(Request,"paper","Emulator");cache.Publish(State(),0);cache.InvalidateForKnownChange();var before=cache.Capture(Open(),Now,11,Owner,false);var updated=State(8,11);Assert.True(cache.Publish(updated,cache.RefreshGeneration));var gap=cache.Capture(Open(),Now,11,Owner,false);Assert.True(gap.PositionInput.AuthorityRefreshPending);Assert.Equal(EsDailyRouteKind.BlockedNoTrade,Route(gap).Kind);Assert.True(gap.PositionInput.FinancialPublicationRevision>before.PositionInput.FinancialPublicationRevision);Assert.Contains("financial revision 8, generation 11",gap.PositionInput.Reason);Assert.Contains("observed position financial revision 7",gap.PositionInput.Reason);Assert.Contains("financial revision 8",Route(gap).Description);
  var matched=cache.Capture(Open(8),Now,11,Owner,true);Assert.False(matched.PositionInput.AuthorityRefreshPending);Assert.Null(matched.PositionInput.FinancialAuthorityUnavailableReason);Assert.Same(updated.Publication,matched.AuthorityPublication);Assert.True(matched.PositionInput.FinancialPublicationRevision>before.PositionInput.FinancialPublicationRevision);
  var t=EsDailyStrategyRouterAdapterTests.Trigger();var routed=new EsDailyTypedWorkflowSession(()=>1).Route(t,EsDailyStrategyRouterAdapterTests.Inputs(t,EsDailyStrategyCode.MorningBear) with{FinancialExecutionDisabled=false,WaveFinancialInput=matched.PositionInput});Assert.True(routed.IsSelected);Assert.Equal(EsDailyRoutePurpose.ManageExisting,routed.Purpose);
 }
 [Fact] public void Filled_close_preserves_actual_flat_and_blocks_until_new_cached_financial_pair(){
  var cache=new EsDailyCachedFinancialAuthority(Request,"paper","Emulator");var original=State();cache.Publish(original,0);var opened=cache.Capture(Open(),Now,10,Owner,false);Assert.Equal(EsDailyWavePositionState.Open,opened.PositionInput.PositionState);
  cache.InvalidateForKnownChange();var actualFlat=Position() with{AdmissionRevision=11,ClosingOperationId=Guid.NewGuid(),LastOutcome="ReconciledFlat"};var pending=cache.Capture(actualFlat,Now,11,Owner,true);
  Assert.Equal(EsDailyWavePositionState.Flat,pending.PositionInput.PositionState);Assert.Equal(0,pending.PositionInput.SignedQuantity);Assert.True(pending.PositionInput.AuthorityRefreshPending);Assert.NotSame(original.Publication,pending.AuthorityPublication);Assert.Equal(EsDailyRouteKind.BlockedNoTrade,Route(pending).Kind);
  var trigger=EsDailyStrategyRouterAdapterTests.Trigger();var result=new EsDailyTypedWorkflowSession(()=>1).Evaluate(trigger,new(null,[]){WaveFinancialInput=pending.PositionInput}).Runtime;Assert.Empty(result.Decisions);Assert.Empty(result.Group.Snapshots);
  var updated=State(8,11);cache.Publish(updated,cache.RefreshGeneration);Assert.True(cache.Capture(actualFlat,Now,11,Owner,true).PositionInput.AuthorityRefreshPending);
  var ready=cache.Capture(actualFlat with{FinancialRevision=8,AdmissionRevision=12},Now,11,Owner,true);Assert.False(ready.PositionInput.AuthorityRefreshPending);Assert.Same(updated.Publication,ready.AuthorityPublication);
  var routed=new EsDailyTypedWorkflowSession(()=>1).Route(trigger,EsDailyStrategyRouterAdapterTests.Inputs(trigger,EsDailyStrategyCode.MorningBear) with{FinancialExecutionDisabled=false,WaveFinancialInput=ready.PositionInput});Assert.True(routed.IsSelected);Assert.Equal(EsDailyRoutePurpose.Entry,routed.Purpose);
 }
 [Theory][InlineData(true)][InlineData(false)] public void Callback_and_generation_orders_both_block_stale_flat(bool callbackFirst){
  var cache=new EsDailyCachedFinancialAuthority(Request,"paper","Emulator");cache.Publish(State(),0);if(callbackFirst)cache.InvalidateForKnownChange();var pending=cache.Capture(Position(),Now,callbackFirst?10:11,Owner,true);Assert.True(cache.RefreshPending);Assert.True(pending.PositionInput.AuthorityRefreshPending);Assert.Equal(EsDailyRouteKind.BlockedNoTrade,Route(pending).Kind);Assert.Equal(EsDailyWavePositionState.Flat,pending.PositionInput.PositionState);
 }
 [Fact] public void Invalidation_during_refresh_rejects_old_result_and_failure_stays_error(){
  var cache=new EsDailyCachedFinancialAuthority(Request,"paper","Emulator");cache.Publish(State(),0);var old=cache.RefreshGeneration;cache.InvalidateForKnownChange();Assert.False(cache.Publish(State(8,11),old));Assert.Null(cache.Current);Assert.True(cache.Capture(Position(),Now,11,Owner,true).PositionInput.AuthorityRefreshPending);cache.Invalidate();cache.InvalidateForKnownChange();var failed=cache.Capture(Position(),Now,11,Owner,true);Assert.False(failed.PositionInput.AuthorityRefreshPending);Assert.NotNull(failed.PositionInput.FinancialAuthorityUnavailableReason);Assert.Equal(EsDailyRouteKind.Error,Route(failed).Kind);
 }
 [Theory][InlineData("initial")][InlineData("expired")][InlineData("future")][InlineData("unknown")][InlineData("owner")][InlineData("runtime")][InlineData("date")][InlineData("contract")][InlineData("generation")][InlineData("missingRevision")][InlineData("invalidRevision")][InlineData("account")][InlineData("broker")][InlineData("quantity")]
 public void Genuine_unavailable_foreign_and_invalid_position_remain_errors(string fault){
  var cache=new EsDailyCachedFinancialAuthority(Request,"paper","Emulator");if(fault!="initial")cache.Publish(State(),0);var pos=Open();var cut=Now;var gen=10L;switch(fault){case "expired":cache.InvalidateForKnownChange();cut=Now+10_000_000_000;break;case "future":cut=Now-1;break;case "owner":pos=pos with{OwnerGeneration=Guid.NewGuid()};break;case "runtime":pos=pos with{RuntimeId="foreign"};break;case "date":pos=pos with{TradingValueDate=new(2026,11,10)};break;case "contract":pos=pos with{Contract="ES20270319"};break;case "generation":gen=9;break;case "missingRevision":pos=pos with{FinancialRevision=null};break;case "invalidRevision":pos=pos with{FinancialRevision=0};break;case "account":pos=pos with{Account="foreign"};break;case "broker":pos=pos with{Broker="foreign"};break;case "quantity":pos=pos with{SignedQuantity=null};break;}
  var captured=cache.Capture(pos,cut,gen,Owner,true,fault=="unknown");Assert.False(captured.PositionInput.AuthorityRefreshPending);Assert.NotNull(captured.PositionInput.FinancialAuthorityUnavailableReason);Assert.Equal(pos.PositionState,captured.PositionInput.PositionState);Assert.Equal(pos.SignedQuantity,captured.PositionInput.SignedQuantity);Assert.Equal(EsDailyRouteKind.Error,Route(captured).Kind);
 }
 [Fact] public void Combined_publication_revision_prevents_same_admission_pending_conflict(){
  var cache=new EsDailyCachedFinancialAuthority(Request,"paper","Emulator");cache.Publish(State(),0);var pos=Position();var ready=cache.Capture(pos,Now,10,Owner,true);cache.InvalidateForKnownChange();var pending=cache.Capture(pos,Now,10,Owner,true);cache.Publish(State(),cache.RefreshGeneration);var again=cache.Capture(pos,Now,10,Owner,true);Assert.Equal(ready.PositionInput.AdmissionRevision,pending.PositionInput.AdmissionRevision);Assert.Equal(pending.PositionInput.AdmissionRevision,again.PositionInput.AdmissionRevision);Assert.True(pending.PositionInput.FinancialPublicationRevision>ready.PositionInput.FinancialPublicationRevision);Assert.True(again.PositionInput.FinancialPublicationRevision>pending.PositionInput.FinancialPublicationRevision);
  var routerCache=new EsDailyRouterFinancialCache(new("run-one","Emulator","paper",Owner));foreach(var capture in new[]{ready,pending,again})Assert.Equal(EsDailyFinancialPublicationResult.Published,routerCache.Publish(EsDailyStrategyRoutingAdapter.BuildInput(EsDailyStrategyRouterAdapterTests.Trigger(),new(null,[]){WaveFinancialInput=capture.PositionInput},Owner).Financial!));Assert.False(routerCache.HasConflict);
 }
 [Theory][InlineData(false)][InlineData(true)]public void Refresh_flag_does_not_hide_inconsistent_position(bool open){
  var cache=new EsDailyCachedFinancialAuthority(Request,"paper","Emulator");cache.Publish(State(),0);cache.InvalidateForKnownChange();var pos=open?Open() with{OwnedStrategy=null}:Position() with{SignedQuantity=1,EsOpenPositionCount=1};Assert.Equal(EsDailyRouteKind.Error,Route(cache.Capture(pos,Now,10,Owner,false)).Kind);
 }
}




