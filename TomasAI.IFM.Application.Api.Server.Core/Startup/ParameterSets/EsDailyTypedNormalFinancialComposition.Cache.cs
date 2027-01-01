using TomasAI.IFM.Domain.Portfolio.Shared.OrderComposition;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Capture;
namespace TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;

public sealed partial class EsDailyTypedNormalFinancialComposition
{
 readonly SemaphoreSlim cachedFinancialRefresh=new(1,1);
 EsDailyCachedFinancialAuthority? cachedFinancial;
 EsDailyCachedFinancialAuthority FinancialCache {
  get {
   var prior=Volatile.Read(ref cachedFinancial);if(prior is not null)return prior;
   var value=new EsDailyCachedFinancialAuthority(request,plan.Account,nameof(TomasAI.IFM.Application.TradeBroker.Contracts.BrokerEnvironment.Emulator));return Interlocked.CompareExchange(ref cachedFinancial,value,null)??value;
  }
 }
 public long? CachedFinancialValidUntilNs=>FinancialCache.ValidUntilNs;
 public void InvalidateCachedFinancialState()=>FinancialCache.Invalidate();

 /// <summary>Explicit startup/material-change/declared-expiry refresh. Never called by an ITI
 /// evaluation. Concurrent requests collapse; a pre-invalidation result cannot restore authority.</summary>
 public async ValueTask RefreshCachedFinancialStateAsync(CancellationToken token)
 {
  if(Volatile.Read(ref financialCacheStopped)!=0)return;
  if(!await cachedFinancialRefresh.WaitAsync(0,token).ConfigureAwait(false))return;
  try{
   if(Volatile.Read(ref financialCacheStopped)!=0)return;
   var cache=FinancialCache;var generation=cache.RefreshGeneration;
   var actual=await RefreshFinancialAuthorityCoreAsync(token).ConfigureAwait(false);
   if(cache.Publish(actual,generation) && resources.Replay.RamSource is not null)
    resources.Paper.PublishWaveFinancialRevision(actual.FinancialRevision);
  }catch{FinancialCache.Invalidate();throw;}
  finally{cachedFinancialRefresh.Release();}
 }

 ValueTask<EsDailySnapshotAuxiliaryPublication> ReadAuthorityAsync(EsDailySnapshotCaptureTrigger trigger,CancellationToken token)
 {
  token.ThrowIfCancellationRequested();
  var cut=checked((resources.Replay.Clock.GetUtcNow().UtcTicks-DateTimeOffset.UnixEpoch.UtcTicks)*100);
  if(trigger.Namespace!=request.Namespace||trigger.EvaluationScopeId!=request.Scope||trigger.KnowledgeCutNs!=cut)
   throw new InvalidDataException("ES_DAILY.TYPED.ACTUAL_FINANCIAL_CUT_REQUIRED");
  if(resources.Replay.RamSource is null)return ReadLegacyAuthorityAsync(token);
  var grant=resources.Paper.ActiveGrant;
  return ValueTask.FromResult(FinancialCache.Read(cut,FinancialDecisionStateInvalidation.Current(plan.Portfolio),
   grant?.OwnerGeneration??Guid.Empty,resources.Paper.OpeningBlockReason is null));
 }
 async ValueTask<EsDailySnapshotAuxiliaryPublication> ReadLegacyAuthorityAsync(CancellationToken token)
  =>(await RefreshFinancialAuthorityCoreAsync(token).ConfigureAwait(false)).Publication;
}



