using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Capture;
namespace TomasAI.IFM.Application.Backtesting.UnitTests;

/// <summary>Pure cached-read/version tests with unavailable synthetic publications; no financial effects.</summary>
public sealed class EsDailyCachedFinancialAuthorityTests
{
 static readonly EsDailyFinancialPublicationRequest Request=new("CacheTests","isolated","ES20261218",new(2026,12,4));
 static readonly Guid Owner=Guid.Parse("501afe4d-e8d7-4577-9145-99202046ccde");
 static EsDailyCachedFinancialState State(long captured=100,long revision=1,long generation=1)=>new(
  EsDailySnapshotFinancialProjection.Missing(Request,captured) with{SourceId="SyntheticCacheFixture"},revision,generation,Owner,captured,captured+100);
 [Fact] public void OneHundredReadsReuseTheExactVersionWithoutRefreshingOrRetiming(){
  var cache=new EsDailyCachedFinancialAuthority(Request);var value=State();Assert.True(cache.Publish(value,cache.RefreshGeneration));
  for(var i=0;i<100;i++){var read=cache.Read(150,1,Owner,true);Assert.Same(value.Publication,read);Assert.Equal(100,read.AvailableNs);}
  Assert.Same(value,cache.Current);
 }
 [Fact] public void ExpiredOrFutureAuthorityReturnsUnavailableWithoutFallback(){
  var cache=new EsDailyCachedFinancialAuthority(Request);cache.Publish(State(),0);
  var early=cache.Read(99,1,Owner,true);var late=cache.Read(200,1,Owner,true);Assert.Same(early,late);Assert.Equal(0,late.AvailableNs);Assert.NotEqual("SyntheticCacheFixture",late.SourceId);
 }
 [Fact] public void InvalidationRejectsAnInFlightOlderRefresh(){
  var cache=new EsDailyCachedFinancialAuthority(Request);var staleGeneration=cache.RefreshGeneration;cache.Invalidate();
  Assert.False(cache.Publish(State(),staleGeneration));Assert.Null(cache.Current);Assert.True(cache.Publish(State(),cache.RefreshGeneration));
 }
 [Fact] public void PendingOrConsumedOwnershipCannotReadAvailableAuthority(){
  var cache=new EsDailyCachedFinancialAuthority(Request);var value=State();cache.Publish(value,0);
  Assert.NotSame(value.Publication,cache.Read(150,1,Owner,false));Assert.NotSame(value.Publication,cache.Read(150,2,Owner,true));Assert.NotSame(value.Publication,cache.Read(150,1,Guid.NewGuid(),true));
 }
 [Fact] public void FinancialRevisionAndGenerationCannotRegressAfterInvalidation(){
  var cache=new EsDailyCachedFinancialAuthority(Request);cache.Publish(State(revision:5,generation:6),0);cache.Invalidate();
  Assert.False(cache.Publish(State(revision:4,generation:6),cache.RefreshGeneration));Assert.False(cache.Publish(State(revision:5,generation:5),cache.RefreshGeneration));
 }
 [Fact] public void MissingReadsReuseOneUnavailableValueAndNeverInvokeAProvider(){
  var cache=new EsDailyCachedFinancialAuthority(Request);var first=cache.Read(100,1,Owner,true);
  for(var i=0;i<100;i++)Assert.Same(first,cache.Read(100+i,1,Owner,true));Assert.Null(cache.Current);
 }
}
