using System.Collections.Immutable;
using TomasAI.IFM.Application.Backtesting.Control;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
namespace TomasAI.IFM.Application.Backtesting.UnitTests.Control;
public sealed class BacktestingPreparedResidentLoaderTests
{
 static readonly DateOnly Day=new(2026,11,4);
 static BacktestingPreparedSessionPayload Payload(DateOnly day)=>new(1,day,BacktestingPreparedSourceClassification.SyntheticControlled,new("America/New_York",1,2,false,new(),new(),new()),[],[],[],[],[],[],new("DeclaredFreshSourcePrefix",1,[]),[],[]){LoadedByteLength=128};
 static BacktestingPreparedSavedConfiguration Configuration()
 {
  var settings=BacktestingPreparedConfigurationValidation.Strategies.Select(s=>new BacktestingPreparedStrategySettings(s,true,new("America/New_York",new(9,30),new(11,0)),[])).ToImmutableArray();
  return new(new(Guid.NewGuid(),1,"Saved",Day,Day.AddDays(1),"source",1,settings,new()),[new(Day,new('a',64),settings.Select(x=>x.Strategy).ToImmutableArray()),new(Day.AddDays(1),new('b',64),settings.Select(x=>x.Strategy).ToImmutableArray())],Day,["MorningBull"]);
 }
 [Fact]public async Task StartupLoadsOneSavedSessionAndExactRepeatUsesSameReferenceWithZeroStoreCalls()
 {
  var store=new Store(Configuration());await using var session=new BacktestingResidentSession(TimeProvider.System);var loader=new BacktestingPreparedResidentLoader(session,[store]);
  var first=await loader.LoadSelectedAsync();Assert.NotNull(first);Assert.Same(store.Payloads[Day],first.Payload);Assert.Equal(2,store.SelectedReads);Assert.Equal(1,store.PayloadReads);
  Assert.Same(first,await loader.LoadSelectedAsync());Assert.Equal(2,store.SelectedReads);Assert.Equal(1,store.PayloadReads);Assert.Equal("DataReady",loader.Status().State);Assert.False(session.Status().CanStart);Assert.Equal("BACKTEST.RESIDENT.RUNNER_NOT_BOUND",session.Status().UnavailableReason);
  var input=session.Inputs().Single();Assert.Equal(Day,input.FirstDate);Assert.Equal(Day,input.LastDate);var e=Assert.Throws<BacktestingControlFailure>(()=>session.Start(new(Guid.NewGuid(),Day,Day,50000,input.SourceManifestSha256,input.StrategyPresetSha256)));Assert.Equal("BACKTEST.RESIDENT.RUNNER_NOT_BOUND",e.Message);
 }
 [Fact]public async Task RememberedCoveredSubsetReusesPayloadAndExactSelectionSkipsMetadataStoreToo()
 {
  var store=new Store(Configuration());await using var session=new BacktestingResidentSession(TimeProvider.System);var loader=new BacktestingPreparedResidentLoader(session,[store]);var first=await loader.LoadSelectedAsync();
  await loader.SelectAsync(1,first!.ProfileId,1,Day,["MorningBull"]);Assert.Equal(0,store.Selections);
  await loader.SelectAsync(1,first.ProfileId,1,Day,["MorningBear"]);Assert.Equal(1,store.Selections);Assert.Equal(1,store.PayloadReads);Assert.Same(first,loader.Current);Assert.Equal("MorningBear",Assert.Single(loader.Status().SelectedStrategies));
 }
 [Fact]public async Task RunStrategySubsetSelectionUsesOnlyResidentContextAndPreservesSavedSelection()
 {
  var store=new Store(Configuration());await using var session=new BacktestingResidentSession(TimeProvider.System);var loader=new BacktestingPreparedResidentLoader(session,[store]);var first=await loader.LoadSelectedAsync();var reads=store.SelectedReads;
  var selected=loader.SelectResidentStrategies(["MorningBear"]);Assert.Same(first,loader.Current);Assert.Equal(reads,store.SelectedReads);Assert.Equal(1,store.PayloadReads);Assert.Equal(0,store.Selections);Assert.Equal("MorningBear",Assert.Single(selected.SelectedStrategies));Assert.Equal("MorningBull",Assert.Single(selected.SavedSelectedStrategies));
  await loader.SelectAsync(1,first!.ProfileId,1,Day,["MorningBull"]);Assert.Equal("MorningBull",Assert.Single(loader.Status().SelectedStrategies));Assert.Equal(reads,store.SelectedReads);Assert.Equal(0,store.Selections);Assert.Same(first,loader.Current);
 }
 [Fact]public async Task DifferentSessionClearsOldBindingBeforeAwaitAndBlocksConcurrentRun()
 {
  var store=new Store(Configuration());await using var session=new BacktestingResidentSession(TimeProvider.System);var loader=new BacktestingPreparedResidentLoader(session,[store]);var first=await loader.LoadSelectedAsync();store.Pause=new(TaskCreationOptions.RunContinuationsAsynchronously);
  var pending=loader.SelectAsync(1,first!.ProfileId,1,Day.AddDays(1),["MorningBull"]);await store.Entered.Task;Assert.Null(loader.Current);Assert.False(session.Status().CanStart);
  Assert.Throws<BacktestingControlFailure>(()=>session.Start(new(Guid.NewGuid(),Day,Day,50000,new('a',64),new('a',64))));store.Pause.SetResult();await pending;Assert.Equal(Day.AddDays(1),loader.Current!.SessionDate);Assert.NotSame(first,loader.Current);
 }
 [Fact]public async Task FailedReplacementInvalidatesOldReadyDataAndDoesNotRepair()
 {
  var store=new Store(Configuration());await using var session=new BacktestingResidentSession(TimeProvider.System);var loader=new BacktestingPreparedResidentLoader(session,[store]);var first=await loader.LoadSelectedAsync();store.Fail=true;
  await Assert.ThrowsAsync<InvalidDataException>(()=>loader.SelectAsync(1,first!.ProfileId,1,Day.AddDays(1),["MorningBull"]));Assert.Null(loader.Current);Assert.Empty(session.Inputs());Assert.Equal("LoadFailed",loader.Status().State);Assert.Equal(2,store.PayloadReads);
 }
 [Fact]public async Task ExternalSelectionChangeDuringLoadCannotInstallStaleContext()
 {
  var store=new Store(Configuration()){ChangeAfterPayload=true};await using var session=new BacktestingResidentSession(TimeProvider.System);var loader=new BacktestingPreparedResidentLoader(session,[store]);Assert.Null(await loader.LoadSelectedAsync());Assert.Equal("BACKTEST.PREPARED.STALE_LOAD",loader.Status().UnavailableReason);Assert.Empty(session.Inputs());
 }
 [Fact]public async Task SavedNewRevisionInvalidatesOldContextWithoutLoadingOrPreparing()
 {
  var store=new Store(Configuration());await using var session=new BacktestingResidentSession(TimeProvider.System);var loader=new BacktestingPreparedResidentLoader(session,[store]);await loader.LoadSelectedAsync();using(session.AcquireConfigurationChange())loader.SavedSelectionChanged(new(2,store.Selected.Configuration with{Definition=store.Selected.Configuration.Definition with{Revision=2}}));Assert.Null(loader.Current);Assert.Equal(1,store.PayloadReads);Assert.Empty(session.Inputs());
 }
 [Fact]public async Task AmbiguousSaveAcknowledgmentInvalidatesOldContextAndRequiresExplicitLoad()
 {
  var store=new Store(Configuration());await using var session=new BacktestingResidentSession(TimeProvider.System);var loader=new BacktestingPreparedResidentLoader(session,[store]);await loader.LoadSelectedAsync();store.AmbiguousSave=true;var coordinator=new BacktestingPreparedConfigurationCoordinator(store,session,[],loader);
  var draft=new BacktestingPreparedDraft(Guid.NewGuid(),1,store.Selected.Configuration.Definition with{Name="Renamed"},Day,["MorningBull"]);
  var error=await Assert.ThrowsAsync<BacktestingControlFailure>(()=>coordinator.ApplyAsync(draft,false,default));Assert.Equal("BACKTEST.SETUP.SAVE_OUTCOME_UNKNOWN_CHECK_SAVED_SELECTION",error.Message);Assert.Null(loader.Current);Assert.Empty(session.Inputs());Assert.Equal(2,store.Selected.SelectionVersion);Assert.Equal(1,store.PayloadReads);
 }
 [Fact]public async Task MissingStoreOrSavedSelectionNeedsConfigurationAndLoadedByteMetadataIsNotPersisted()
 {
  await using var session=new BacktestingResidentSession(TimeProvider.System);var loader=new BacktestingPreparedResidentLoader(session,[]);Assert.Null(await loader.LoadSelectedAsync());Assert.Equal("ConfigurationRequired",loader.Status().State);
  var json=System.Text.Json.JsonSerializer.Serialize(Payload(Day));Assert.DoesNotContain("LoadedByteLength",json);loader.ReportLoadFailure("TRUSTED_ENV_MISSING");Assert.Equal("TRUSTED_ENV_MISSING",loader.Status().UnavailableReason);
 }
 [Fact]public async Task ExplicitLoadHttpKeepsAuthenticationAndMaintenanceConflictInsteadOfServerError()
 {
  const string token="aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";await using var services=new ServiceCollection().AddLogging().AddRouting().AddBacktestingResidentSession().BuildServiceProvider(new ServiceProviderOptions{ValidateOnBuild=true,ValidateScopes=true});var routes=new Routes(services);routes.MapBacktestingResidentControl(new(token));
  var endpoint=routes.DataSources.SelectMany(x=>x.Endpoints).OfType<RouteEndpoint>().Single(x=>x.RoutePattern.RawText=="/api/backtesting/configuration/load");
  var denied=new DefaultHttpContext{RequestServices=services};denied.Connection.RemoteIpAddress=System.Net.IPAddress.Loopback;denied.Request.Method="POST";denied.Response.Body=new MemoryStream();await endpoint.RequestDelegate!(denied);Assert.Equal(401,denied.Response.StatusCode);
  using var lease=services.GetRequiredService<BacktestingResidentSession>().AcquireConfigurationChange();var http=new DefaultHttpContext{RequestServices=services};http.Connection.RemoteIpAddress=System.Net.IPAddress.Loopback;http.Request.Method="POST";http.Request.Headers.Authorization="Bearer "+token;http.Response.Body=new MemoryStream();await endpoint.RequestDelegate!(http);Assert.Equal(409,http.Response.StatusCode);
 }
 sealed class Routes(IServiceProvider services):IEndpointRouteBuilder
 {public IServiceProvider ServiceProvider=>services;public ICollection<EndpointDataSource> DataSources{get;}=[];public IApplicationBuilder CreateApplicationBuilder()=>new ApplicationBuilder(services);}
 sealed class Store(BacktestingPreparedSavedConfiguration config):IBacktestingPreparedStore
 {
  public BacktestingPreparedStoreSelection Selected=new(1,config);public int SelectedReads,PayloadReads,Selections;public bool Fail,ChangeAfterPayload,AmbiguousSave;public TaskCompletionSource? Pause;public TaskCompletionSource Entered=new(TaskCreationOptions.RunContinuationsAsynchronously);public Dictionary<DateOnly,BacktestingPreparedSessionPayload> Payloads=new(){[Day]=Payload(Day),[Day.AddDays(1)]=Payload(Day.AddDays(1))};
  public Task<BacktestingPreparedStoreSelection?> LoadSelectedAsync(CancellationToken token=default){SelectedReads++;return Task.FromResult<BacktestingPreparedStoreSelection?>(Selected);}
  public async Task<BacktestingPreparedSessionPayload> LoadSessionAsync(Guid profile,long revision,DateOnly day,CancellationToken token=default){PayloadReads++;Entered.TrySetResult();if(Pause is not null)await Pause.Task.WaitAsync(token);if(Fail)throw new InvalidDataException("Saved data unreadable");if(ChangeAfterPayload)Selected=Selected with{SelectionVersion=Selected.SelectionVersion+1};return Payloads[day];}
  public Task<IReadOnlyList<BacktestingPreparedSavedConfiguration>> ListAsync(CancellationToken token=default)=>Task.FromResult<IReadOnlyList<BacktestingPreparedSavedConfiguration>>([Selected.Configuration]);
  public Task<BacktestingPreparedStoreSelection> SaveCompletedAsync(long expected,BacktestingPreparedSavedConfiguration c,ImmutableArray<BacktestingPreparedSessionPayload> payloads,CancellationToken token=default){Selected=new(Selected.SelectionVersion+1,c);if(AmbiguousSave)throw new BacktestingControlFailure(503,"BACKTEST.SETUP.SAVE_OUTCOME_UNKNOWN_CHECK_SAVED_SELECTION");return Task.FromResult(Selected);}
  public Task<BacktestingPreparedStoreSelection> SelectAsync(long expected,Guid id,long revision,DateOnly date,ImmutableArray<string> strategies,CancellationToken token=default){Selections++;Selected=new(Selected.SelectionVersion+1,Selected.Configuration with{SelectedSessionDate=date,SelectedStrategies=strategies});return Task.FromResult(Selected);}
 }
}
