using System.Collections.Immutable;
using TomasAI.IFM.Application.Backtesting.Control;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using Xunit;
namespace TomasAI.IFM.Application.Backtesting.UnitTests.Control;
public sealed class BacktestingPreparedConfigurationTests
{
 static readonly DateOnly Day=new(2026,11,3);
 static BacktestingPreparedRangeDefinition Definition()=>new(Guid.NewGuid(),1,"test",Day,Day,"trusted-test",1,BacktestingPreparedConfigurationValidation.Strategies.Select(s=>new BacktestingPreparedStrategySettings(s,true,new("America/New_York",new(9,30),new(11,0)),[])).ToImmutableArray(),new());
 static EsDailyNumber Number(string text,string unit)=>new(EsDailyNumericType.Decimal,unit,"test",text);
 static BacktestingPreparedSessionPayload Payload(BacktestingPreparedRangeDefinition d,DateOnly? date=null)
 {
  var day=date??Day;var open=BacktestingPreparedConfigurationValidation.WindowNs(day,new(9,30),"America/New_York");
  var p=new BacktestingPreparedProvenance("trusted-test",new string('a',64),"test",true,"explicit-test-availability");
  return new(1,day,BacktestingPreparedSourceClassification.SyntheticControlled,new("America/New_York",open,open+3600000000000,false,new(),new(),new()),[new("ES","ES20261218",1,Number("0.25","points"),Number("50","USD/point"))],[],[],[],d.Strategies.Select(s=>new BacktestingPreparedStrategyBinding(s.Strategy,BacktestingPreparedConfigurationValidation.WindowNs(day,s.Window.StartInclusive,s.Window.TimeZone),BacktestingPreparedConfigurationValidation.WindowNs(day,s.Window.EndExclusive,s.Window.TimeZone),[])).ToImmutableArray(),[new(1,190523,open,open+1,open+1,1,BacktestingPreparedReplayKind.Trade,Number("6000","points"),1,[],[],p,42)],new("EmptyDetector",open,[]),[],d.Strategies.Select(s=>new BacktestingPreparedStrategyTemplate(s.Strategy,new(),new(),new(),new(),new(),p)).ToImmutableArray(),[]);
 }
 [Fact] public async Task ExplicitPrepareThenNoOpRenameAndSelectionNeverPrepareAgain()
 {
  var d=Definition();var p=new Preparer(Payload(d));var store=new Store();await using var session=new BacktestingResidentSession(TimeProvider.System);var c=new BacktestingPreparedConfigurationCoordinator(store,session,[p]);
  var first=await c.ApplyAsync(new(Guid.NewGuid(),0,d,Day,[],"input"),true,default);Assert.Equal(1,p.Calls);Assert.Equal("MorningBull",Assert.Single(first.Selection.Configuration.SelectedStrategies));
  var noop=await c.ApplyAsync(new(Guid.NewGuid(),1,d,Day,["MorningBull"],null),false,default);Assert.Equal("NoOp",noop.Action);
  var rename=await c.ApplyAsync(new(Guid.NewGuid(),2,d with{Name="renamed"},Day,["MorningBull"],null),false,default);Assert.Equal("MetadataOnly",rename.Action);
  await c.SelectAsync(3,d.ProfileId,1,Day,["MorningBear"],default);Assert.Equal(1,p.Calls);Assert.Equal(first.Selection.Configuration.Sessions[0].PayloadSha256,rename.Selection.Configuration.Sessions[0].PayloadSha256);
 }
 [Fact] public async Task DateExtensionPreparesOnlyMissingAndPreservesOldReference()
 {
  var d=Definition();var p=new Preparer(Payload(d));var store=new Store();await using var session=new BacktestingResidentSession(TimeProvider.System);var c=new BacktestingPreparedConfigurationCoordinator(store,session,[p]);
  var first=await c.ApplyAsync(new(Guid.NewGuid(),0,d,Day,[],"input"),true,default);
  var next=d with{Revision=2,EndDateInclusive=Day.AddDays(1)};p.Payloads=[Payload(next,Day.AddDays(1))];
  var result=await c.ApplyAsync(new(Guid.NewGuid(),1,next,Day,[],"input"),true,default);
  Assert.Equal(Day.AddDays(1),Assert.Single(p.Last!.Sessions));Assert.Equal(first.Selection.Configuration.Sessions[0],result.Selection.Configuration.Sessions[0]);
 }
 [Fact] public async Task NarrowerWindowRebindsInputsWithoutRepreparingHistory()
 {
  var d=Definition();var p=new Preparer(Payload(d));var store=new Store();await using var session=new BacktestingResidentSession(TimeProvider.System);var c=new BacktestingPreparedConfigurationCoordinator(store,session,[p]);
  await c.ApplyAsync(new(Guid.NewGuid(),0,d,Day,[],"input"),true,default);
  var next=d with{Revision=2,Strategies=d.Strategies.Select(s=>s with{Window=s.Window with{EndExclusive=new(10,30)}}).ToImmutableArray()};
  var result=await c.ApplyAsync(new(Guid.NewGuid(),1,next,Day,[],null),false,default);Assert.Equal("BindingsOnly",result.Action);Assert.Equal(1,p.Calls);
  var data=await store.LoadSessionAsync(d.ProfileId,2,Day);Assert.Equal(BacktestingPreparedConfigurationValidation.WindowNs(Day,new(10,30),"America/New_York"),data.StrategyBindings[0].WindowEndNs);
 }
 [Fact] public async Task FailedPreparationPreservesPreviousSelectionAndRequiresExplicitAction()
 {
  var d=Definition();var p=new Preparer(Payload(d));var store=new Store();await using var session=new BacktestingResidentSession(TimeProvider.System);var c=new BacktestingPreparedConfigurationCoordinator(store,session,[p]);await c.ApplyAsync(new(Guid.NewGuid(),0,d,Day,[],"input"),true,default);
  var next=d with{Revision=2,SourceId="different"};await Assert.ThrowsAsync<BacktestingControlFailure>(()=>c.ApplyAsync(new(Guid.NewGuid(),1,next,Day,[],"input"),false,default));Assert.Equal(1,p.Calls);
  p.Fail=true;await Assert.ThrowsAsync<InvalidDataException>(()=>c.ApplyAsync(new(Guid.NewGuid(),1,next,Day,[],"input"),true,default));Assert.Equal(1,store.Current!.Configuration.Definition.Revision);
 }
 [Fact] public void ExactEncodingMissingQuotesAndOriginalCoordinatesSurviveRoundtrip()
 {
  var d=Definition();var p=Payload(d);BacktestingPreparedConfigurationValidation.Payload(p,d);
  var bytes=BacktestingPreparedPayloadEncoding.Encode(p);var copy=System.Text.Json.JsonSerializer.Deserialize<BacktestingPreparedSessionPayload>(bytes)!;
  Assert.Equal(BacktestingPreparedPayloadEncoding.Sha256(copy),BacktestingPreparedConfigurationValidation.PayloadSha256(p));var row=Assert.Single(copy.ReplayRecords);Assert.Empty(row.Bids);Assert.Equal(190523,row.OriginalSequence);Assert.Equal(42,row.ProviderSequence);Assert.Equal(BacktestingPreparedSourceClassification.SyntheticControlled,copy.Classification);
  Assert.Throws<BacktestingControlFailure>(()=>BacktestingPreparedConfigurationValidation.Payload(p with{StrategyBindings=p.StrategyBindings.SetItem(0,p.StrategyBindings[0] with{WindowStartNs=1})},d));
 }
 [Fact] public async Task UnconfiguredPreparerCannotPretendPrepared()
 {var d=Definition();await using var session=new BacktestingResidentSession(TimeProvider.System);var c=new BacktestingPreparedConfigurationCoordinator(new Store(),session,[]);var e=await Assert.ThrowsAsync<BacktestingControlFailure>(()=>c.ApplyAsync(new(Guid.NewGuid(),0,d,Day,[],"input"),true,default));Assert.Equal(503,e.Status);}
 [Fact] public async Task ConfigurationLeaseBlocksRunDuringAsyncSaveAndReleasesAfterward()
 {
  await using var session=new BacktestingResidentSession(TimeProvider.System);
  using(session.AcquireConfigurationChange()){Assert.False(session.Status().CanStart);var error=Assert.Throws<BacktestingControlFailure>(()=>session.Start(new(Guid.NewGuid(),Day,Day,50000,new('a',64),new('b',64))));Assert.Equal("BACKTEST.RESIDENT.CONFIGURATION_CHANGING",error.Message);Assert.Throws<BacktestingControlFailure>(()=>session.AcquireConfigurationChange());}
  Assert.Equal("ConfigurationRequired",session.Status().SessionState);using var second=session.AcquireConfigurationChange();
 }
 [Fact] public async Task UnboundSettingAndWrongSourceAreRejectedAndRangeShrinkDoesNotPrepare()
 {
  var d=Definition();var p=new Preparer(Payload(d));var store=new Store();await using var session=new BacktestingResidentSession(TimeProvider.System);var c=new BacktestingPreparedConfigurationCoordinator(store,session,[p]);await c.ApplyAsync(new(Guid.NewGuid(),0,d,Day,[],"input"),true,default);
  var enabled=d with{Revision=2,Strategies=d.Strategies.SetItem(0,d.Strategies[0] with{Enabled=false})};await Assert.ThrowsAsync<BacktestingControlFailure>(()=>c.ApplyAsync(new(Guid.NewGuid(),1,enabled,Day,[],"input"),true,default));Assert.Equal(1,p.Calls);
  var wrong=d with{Revision=2,SourceId="wrong-source"};var mismatch=await Assert.ThrowsAsync<BacktestingControlFailure>(()=>c.ApplyAsync(new(Guid.NewGuid(),1,wrong,Day,[],"input"),true,default));Assert.Equal("BACKTEST.PREPARED.SOURCE_BINDING_MISMATCH",mismatch.Message);Assert.Equal(1,store.Current!.Configuration.Definition.Revision);
  var extended=d with{Revision=2,EndDateInclusive=Day.AddDays(1)};p.Payloads=[Payload(extended,Day.AddDays(1))];await c.ApplyAsync(new(Guid.NewGuid(),1,extended,Day,[],"input"),true,default);var calls=p.Calls;
  var result=await c.ApplyAsync(new(Guid.NewGuid(),2,d with{Revision=3},Day,[],null),false,default);Assert.Equal(calls,p.Calls);Assert.Single(result.Selection.Configuration.Sessions);
 }
 [Fact] public void InitialUnboundParametersAndDeclaredEnabledMismatchCannotBeSaved()
 {
  var d=Definition();var parameters=d with{Strategies=d.Strategies.SetItem(0,d.Strategies[0] with{Parameters=[new("ignored",Number("1","ratio"),"Unbound",false)]})};Assert.Throws<BacktestingControlFailure>(()=>BacktestingPreparedConfigurationValidation.Definition(parameters));
  var p=Payload(d);var wrong=p.StrategyTemplates[0] with{Configuration=EsDailyField<EsDailyResolvedConfiguration>.Present(new(){Enabled=EsDailyField<EsDailyFlag>.Present(new(false))})};Assert.Throws<BacktestingControlFailure>(()=>BacktestingPreparedConfigurationValidation.Payload(p with{StrategyTemplates=p.StrategyTemplates.SetItem(0,wrong)},d));
  var missing=p with{Calendar=p.Calendar with{CalendarId=null}};Assert.Throws<BacktestingControlFailure>(()=>BacktestingPreparedConfigurationValidation.Payload(missing,d));
 }
 sealed class Preparer(params BacktestingPreparedSessionPayload[] payloads):IBacktestingPreparedInputPreparer
 {public int Calls;public bool Fail;public ImmutableArray<BacktestingPreparedSessionPayload> Payloads=payloads.ToImmutableArray();public BacktestingPreparedPreparationRequest? Last;public Task<ImmutableArray<BacktestingPreparedSessionPayload>> PrepareAsync(BacktestingPreparedPreparationRequest r,CancellationToken t){Calls++;Last=r;if(Fail)throw new InvalidDataException("test");return Task.FromResult(Payloads);}}
 sealed class Store:IBacktestingPreparedStore
 {
  public BacktestingPreparedStoreSelection? Current;readonly List<BacktestingPreparedSavedConfiguration> configs=[];readonly Dictionary<string,BacktestingPreparedSessionPayload> payloads=[];
  public Task<BacktestingPreparedStoreSelection?> LoadSelectedAsync(CancellationToken token=default)=>Task.FromResult(Current);
  public Task<IReadOnlyList<BacktestingPreparedSavedConfiguration>> ListAsync(CancellationToken token=default)=>Task.FromResult<IReadOnlyList<BacktestingPreparedSavedConfiguration>>(configs.ToArray());
  public Task<BacktestingPreparedSessionPayload> LoadSessionAsync(Guid profileId,long revision,DateOnly session,CancellationToken token=default)=>Task.FromResult(payloads[configs.Last(x=>x.Definition.ProfileId==profileId&&x.Definition.Revision==revision).Sessions.Single(x=>x.SessionDate==session).PayloadSha256]);
  public Task<BacktestingPreparedStoreSelection> SaveCompletedAsync(long expected,BacktestingPreparedSavedConfiguration c,ImmutableArray<BacktestingPreparedSessionPayload> data,CancellationToken token=default){foreach(var p in data)payloads[BacktestingPreparedPayloadEncoding.Sha256(p)]=p;configs.RemoveAll(x=>x.Definition.ProfileId==c.Definition.ProfileId&&x.Definition.Revision==c.Definition.Revision);configs.Add(c);Current=new((Current?.SelectionVersion??0)+1,c);return Task.FromResult(Current);}
  public Task<BacktestingPreparedStoreSelection> SelectAsync(long expected,Guid id,long revision,DateOnly session,ImmutableArray<string> strategies,CancellationToken token=default)=>SaveCompletedAsync(expected,configs.Single(x=>x.Definition.ProfileId==id&&x.Definition.Revision==revision) with{SelectedSessionDate=session,SelectedStrategies=strategies},[],token);
 }
}
