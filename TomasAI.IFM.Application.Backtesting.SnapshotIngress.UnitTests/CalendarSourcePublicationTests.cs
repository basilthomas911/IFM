using NSubstitute;
using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Application.Storage.MarketDataDb;
using TomasAI.IFM.Domain.MarketData.Shared.DownloadLog;
using TomasAI.IFM.Domain.MarketData.Shared.ServiceApi;
using TomasAI.IFM.Domain.MarketData.Shared.ViewModels;
using TomasAI.IFM.Domain.MarketData.Shared.QueryParameters;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.MarketCondition.Model;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.Configuration.MarketCondition;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.MarketCondition.Model;
using TomasAI.IFM.Framework.Caching;
using TomasAI.IFM.Shared.EventSourcing;
[CollectionDefinition("CalendarSourcePublication",DisableParallelization=true)]public sealed class CalendarSourcePublicationCollection{}
[Collection("CalendarSourcePublication")]
public sealed class CalendarSourcePublicationTests
{
 static readonly DateTime At=new(2026,11,19,12,0,0,DateTimeKind.Utc);
 static MarketConditionEventRiskConfiguration Policy()=>new(){HighImpactBeforeMinutes=15,HighImpactAfterMinutes=10,RateDecisionBeforeMinutes=30,RateDecisionAfterMinutes=20,RequiredEventCategories=["HighImpact","RateDecision"]};
 internal sealed class Clock:TimeProvider{public DateTime Now=At;public override DateTimeOffset GetUtcNow()=>Now;}
 internal sealed class Fixture
 {
  internal readonly Clock Clock=new();internal readonly MarketConditionCalendarFactsCache Facts=new();
  internal readonly IMarketDataDbContext Db=Substitute.For<IMarketDataDbContext>();internal readonly IDownloadLogQueryApi Logs=Substitute.For<IDownloadLogQueryApi>();
  internal readonly MarketConditionEventRiskAdapter Adapter;internal bool Failed;
  internal List<EconomicCalendarReadModel> Rows=[new(){CountryCode="US",EventName="FOMC rate decision",EventDate=At.AddHours(2),Impact="High"},new(){CountryCode="US",EventName="Payrolls",EventDate=At.AddMinutes(5),Impact="High"},new(){CountryCode="US",EventName="Low survey",EventDate=At.AddHours(1),Impact="Low"}];
  internal Fixture()
  {
   Logs.GetHistoryAsync(Arg.Any<MarketDataDownloadPartition>(),1,null,Arg.Any<CancellationToken>()).Returns(c=>{
    var p=c.Arg<MarketDataDownloadPartition>();var outcome=new MarketDataDownloadOutcome{Dataset=MarketDataDownloadDataset.EconomicCalendar,Scope=p.Scope,ValueDate=p.ValueDate,ImportCommandId=Guid.NewGuid(),SourceTerminalEventId=Guid.NewGuid(),RequestedAtUtc=At.AddHours(-1),StartedAtUtc=At.AddHours(-1),FinishedAtUtc=At.AddHours(-1),Status=Failed?MarketDataDownloadStatus.Failed:MarketDataDownloadStatus.Completed,DownloadedRecordCount=Rows.Count,PersistedRecordCount=Rows.Count,ErrorCode=Failed?"TEST_FAILED":null,ErrorMessage=Failed?"Controlled failure":null};
    return new ServiceOk<MarketDataDownloadHistoryResult>(new([new(outcome,MarketDataDownloadOutcome.LoggingCommandId(outcome.ImportCommandId),outcome.ComputeHash(),outcome.FinishedAtUtc)],null));});
   Db.GetEconomicCalendarsAsync(Arg.Any<EconomicCalendarDateRange>(),Arg.Any<CancellationToken>()).Returns(_=>{Clock.Now=Clock.Now.AddMilliseconds(1);return Rows.ToList();});
   var storage=Substitute.For<IDbContextFactory>();storage.MarketDataDb.Returns(Db);Adapter=new(storage,Logs,preparedOnly:true,timeProvider:Clock,sourceFacts:Facts);
  }
 }
 [Fact]public async Task ActualOwnerPublishesAllRowsWithPostReadAvailabilityNotOnlyActiveEvent()
 {
  var f=new Fixture();Assert.False(f.Facts.TryRead(Policy(),At,At,out _));await f.Adapter.WarmAsync(Policy(),At,default);
  Assert.False(f.Facts.TryRead(Policy(),At,At,out _));Assert.True(f.Facts.TryRead(Policy(),At,f.Clock.Now,out var facts));Assert.Equal(3,facts!.Rows.Length);Assert.Contains(facts.Rows,r=>r.EventName=="FOMC rate decision");Assert.Contains(facts.Rows,r=>r.Impact=="Low");Assert.True(facts.AvailableAtUtc>At);Assert.Equal(f.Clock.Now,facts.OriginalLoadedAtUtc);Assert.Equal("UTC",facts.ClockDomain);Assert.True(facts.Coverage.CoverageConfirmed);Assert.NotEmpty(facts.Coverage.Attempts);
  Assert.Equal("RateDecision",MarketConditionEventRiskAdapter.CategoryOf(facts.Rows[0]));Assert.Equal(string.Empty,MarketConditionEventRiskAdapter.CategoryOf(facts.Rows[2]));f.Rows[0]=f.Rows[0] with{EventName="mutated external list"};Assert.DoesNotContain(facts.Rows,r=>r.EventName=="mutated external list");
 }
 [Fact]public async Task RevalidationRetainsOriginalLoadAndCoverageWithoutRepeatedDatabaseWork()
 {
  var f=new Fixture();await f.Adapter.WarmAsync(Policy(),At,default);Assert.True(f.Facts.TryRead(Policy(),At,f.Clock.Now,out var first));var reads=f.Logs.ReceivedCalls().Count();f.Clock.Now=At.AddMinutes(90);var decision=await f.Adapter.ReadOnceAsync(Policy(),f.Clock.Now,default);Assert.Equal(MarketEventRiskStatus.Blocked,decision.Status);Assert.True(f.Facts.TryRead(Policy(),f.Clock.Now,f.Clock.Now,out var current));Assert.Equal(first!.OriginalLoadedAtUtc,current!.OriginalLoadedAtUtc);Assert.Equal(f.Clock.Now,current.ValidatedAtUtc);Assert.Equal(reads,f.Logs.ReceivedCalls().Count());Assert.Single(f.Db.ReceivedCalls());
 }
 [Fact]public async Task GenerationInvalidationAndFailedCoverageNeverLookLikeAnEmptyConfirmedRoster()
 {
  var f=new Fixture();await f.Adapter.WarmAsync(Policy(),At,default);Assert.True(f.Facts.TryRead(Policy(),At,f.Clock.Now,out _));ReadCacheInvalidation.CalendarChanged();Assert.False(f.Facts.TryRead(Policy(),At,f.Clock.Now,out _));f.Failed=true;f.Clock.Now=At.AddMinutes(1);var result=await f.Adapter.WarmAsync(Policy(),f.Clock.Now,default);Assert.Equal(MarketEventRiskStatus.Unknown,result.Status);Assert.False(f.Facts.TryRead(Policy(),f.Clock.Now,f.Clock.Now,out _));Assert.Single(f.Db.ReceivedCalls());
 }
 [Fact]public async Task ExplicitSuccessfulZeroRowsRemainsDifferentFromNoCoverage()
 {
  var f=new Fixture();f.Rows=[];await f.Adapter.WarmAsync(Policy(),At,default);Assert.True(f.Facts.TryRead(Policy(),At,f.Clock.Now,out var facts));Assert.Empty(facts!.Rows);Assert.True(facts.Coverage.CoverageConfirmed);
 }
 [Fact]public async Task FactsOnlyWarmLoadsFullRosterWithoutStrategyCategoryAdmissionOrDecision()
 {
  var f=new Fixture();var factsPolicy=Policy() with{RequiredEventCategories=["NotAnEnabledStrategyCategory"]};
  await f.Adapter.WarmSourceFactsAsync(factsPolicy,At,default);Assert.True(f.Facts.TryRead(factsPolicy,At,f.Clock.Now,out var facts));Assert.Equal(3,facts!.Rows.Length);Assert.True(facts.Coverage.CoverageConfirmed);Assert.Single(f.Db.ReceivedCalls());
  await Assert.ThrowsAsync<InvalidOperationException>(async()=>await f.Adapter.WarmAsync(factsPolicy,At,default));
 }
}

