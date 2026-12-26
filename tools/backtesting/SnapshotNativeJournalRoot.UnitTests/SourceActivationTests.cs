using Ifm.SnapshotNativeJournalRoot;
using TomasAI.IFM.Application.MarketData.Databento.Historical;
using TomasAI.IFM.Application.Storage.EventSourceDb;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Session.Actor;
using TomasAI.IFM.Domain.MarketData.Securities.FuturesContract.Query.Actor;
namespace NativeJournalRootTests;
public sealed class SourceActivationTests
{
 static NativeJournalSourceScope Scope(DateOnly date){var run=Guid.NewGuid();return new(run,1,Guid.NewGuid(),Guid.NewGuid(),new(run,date,"ES20261218","RawWithInitialBarCalibration.v1"),new(4096,64,64,4096,1048576,2097152,4194304,16777216,64,100000),65536,67108864);}
 [Theory][InlineData(2026,11,4,14,30,20,55)][InlineData(2026,7,7,13,30,19,55)]
 public void Normal_calendar_source_activation_has_exact_DST_instants_and_zero_financial_authority(int y,int m,int d,int oh,int om,int fh,int fm)
 {
  var scope=Scope(new(y,m,d));var c=NativeJournalSourceActivationFactory.Create(scope,new CmeFuturesMarketSessionCalendar());var a=c.Activation;
  Assert.True(a.CaptureOnly);Assert.Equal(scope.JournalEpoch,a.SourceEpoch);Assert.Equal(scope.Session,c.EntityId);Assert.Equal(scope.Session.HistoryId,a.History.Id);Assert.Empty(a.History.Sessions);Assert.Equal(0,a.History.Revision);Assert.Empty(a.PriorEligibleSessions);
  Assert.Equal(new DateTime(y,m,d,oh,om,0,DateTimeKind.Utc),a.RthOpenUtc);Assert.Equal(new DateTime(y,m,d,fh,fm,0,DateTimeKind.Utc),a.FlattenUtc);
  Assert.Null(a.Portfolio);Assert.Null(a.Guard);Assert.Equal(0,a.PortfolioId);Assert.Equal(0,a.FundId);Assert.Equal("",a.AccountAlias);Assert.Equal(Guid.Empty,a.AssignmentId);Assert.Equal(0,a.AssignmentRevision);
 }
 [Theory][InlineData("ForeignScope")][InlineData("EmptyEpoch")][InlineData("OtherLineage")][InlineData("NonTrading")]
 public void Invalid_source_scope_rejects_before_any_activation_is_created(string part)
 {
  var s=Scope(new(2026,11,4));s=part switch{"ForeignScope"=>s with{Session=new(Guid.NewGuid(),s.Session.Date,s.Session.Contract,"RawWithInitialBarCalibration.v1")},"EmptyEpoch"=>s with{JournalEpoch=Guid.Empty},"OtherLineage"=>s with{Session=new(s.RunId,s.Session.Date,s.Session.Contract,"CompletedSecondBars.v1")},_=>s with{Session=new(s.RunId,new(2026,11,7),s.Session.Contract,"RawWithInitialBarCalibration.v1")}};
  Assert.Throws<InvalidDataException>(()=>NativeJournalSourceActivationFactory.Create(s,new CmeFuturesMarketSessionCalendar()));
 }
 [Fact]public void Genuine_source_actor_family_contains_only_source_command_and_its_definition_query_and_returns_defensive_arrays()
 {
  var registry=new NativeJournalActorRegistry();Assert.Equal(new[]{typeof(EsDailyStrategySessionCommandActor),typeof(FuturesContractQueryActor)},registry.ImplementationTypes);var borrowed=registry.ImplementationTypes;borrowed[0]=typeof(object);Assert.Equal(typeof(EsDailyStrategySessionCommandActor),registry.ImplementationTypes[0]);Assert.Equal(2,registry.ActorTypes.Length);
 }
}


