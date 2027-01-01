using Microsoft.Extensions.DependencyInjection;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Domain.BrokerAccount.Realtime;
using TomasAI.IFM.Domain.Trade.Order.Broker.Realtime;
using TomasAI.IFM.Domain.Portfolio.OrderComposition.Model;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
namespace TomasAI.IFM.Application.Backtesting.Worker.Trading;
public sealed partial class BacktestingPreparedRamNormalGraphCreator
{
 sealed class EmptyRunScope:IDisposable
 {public static readonly EmptyRunScope Instance=new();public void Dispose(){}}
 static async Task StopResidentBridgesAsync(Allocation state)
 {
  await state.Get<BrokerOrderObservationBridge>().StopRunAsync().ConfigureAwait(false);
  await state.Get<BrokerAccountObservationBridge>().StopRunAsync().ConfigureAwait(false);
 }
 static BacktestingResidentRuntimeSnapshot CaptureResidentIdentity(ResidentApplication app,string boundary)
 {
  var graph=app.Graph!;var supervisor=graph.Services.GetRequiredService<IActorSupervisor>();
  return app.Diagnostics.Capture(boundary,graph,graph.Container,supervisor,supervisor.Children.Values,
   app.Executor!.ExecutionActor,new Dictionary<string,object>{["NATS"]=app.Nats!,["StorageSettings"]=graph.Services.GetRequiredService<TomasAI.IFM.Shared.Storage.IDbConnectionSettings>()});
 }
 static void CaptureAndRequireResidentIdentity(ResidentApplication app,string boundary)
 {
  var value=CaptureResidentIdentity(app,boundary);
  BacktestingResidentRuntimeDiagnostics.RequireUnchanged(app.ReadyIdentity!,value);
  var directory=app.Current.Directory!;
  File.WriteAllBytes(Path.Combine(directory,"resident-runtime-identity.json"),System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(value));
 }
 async ValueTask ReleaseResidentRunAsync(Allocation state)
 {
  if(state.Released)return;
  var app=state.Application!;
  using(state.EnterRunContext())
  {
   if(state.CleanupPhase==0){
   _=state.FinancialView;
   await state.Financial!.StopFinancialCacheAsync(state.Lifetime.Token).ConfigureAwait(false);
   state.Monitor?.Dispose();state.Monitor=null;
   await StopResidentBridgesAsync(state).ConfigureAwait(false);
   await app.Runtime.Router.StopIndependentRunsAsync(state.Context!,state.Lifetime.Token).ConfigureAwait(false);
   app.Runtime.Router.RequireReleaseReady(state.Context!);
   CaptureAndRequireResidentIdentity(app,"RunJoined/"+state.RunId.ToString("N"));
   state.Get<PortfolioDecisionStateCache>().RetireRun(state.RunId);
   state.Get<EsDailySnapshotPreparationMemory>().RetireRun(state.RunId);
   state.Get<EsDailySnapshotFinancialMemory>().Retire(new(input.SourceLimits.SnapshotNamespace,state.RunId.ToString("D"),
    input.Instrument.ContractId,input.Deployment.Request.SessionId.Date));
   state.CleanupPhase=1;
   }
   if(state.CleanupPhase==1){
   await state.Storage!.DisposeAsync().ConfigureAwait(false);
   await TomasAI.IFM.Framework.Storage.Postgres.PostgresObjectDataRepositoryConnection.RetireDatabaseDataSourcesAsync(
    state.Configuration!.GetValueOrDefault("IFM_TEST_POSTGRES_CONNECTION")??state.Configuration["Storage:PostgresConnection"]!).ConfigureAwait(false);
   state.CleanupPhase=2;
   }
   if(state.CleanupPhase==2){
   state.Store?.Dispose();state.Observations!.Dispose();state.Scheduler!.Dispose();
   state.Lifetime.Cancel();state.Lifetime.Dispose();
   state.CleanupPhase=3;
   }
  }
  app.Runtime.Router.Release(state.Context!);state.ServiceBinding!.Dispose();
  app.Allocations.TryRemove(state.RunId,out _);state.Released=true;
 }
 public async ValueTask DisposeAsync()
 {
  var app=residentApplication;if(app is null)return;
  await app.Gate.WaitAsync().ConfigureAwait(false);
  try
  {
   app.Stopping=true;
   if(app.Allocations.Keys.Any(id=>id!=app.Bootstrap?.RunId))throw new InvalidOperationException("BACKTEST.RESIDENT.RUN_OWNERS_RETAINED");
   if(app.Executor is not null)await app.Executor.DisposeAsync().ConfigureAwait(false);
   var state=app.Bootstrap;
   if(state is null)return;
   using(state.EnterRunContext())
   {
    await app.Runtime.Router.StopIndependentRunsAsync(state.Context!).ConfigureAwait(false);
    if(app.Graph is not null)await app.Graph.DisposeAsync().ConfigureAwait(false);
    if(state.Storage is not null)await state.Storage.DisposeAsync().ConfigureAwait(false);
    state.Store?.Dispose();state.Observations?.Dispose();state.Scheduler?.Dispose();
   }
   app.Runtime.Router.Release(state.Context!);state.ServiceBinding?.Dispose();state.Released=true;
   if(app.Nats is not null)await app.Nats.DisposeAsync().ConfigureAwait(false);
   app.Allocations.TryRemove(state.RunId,out _);residentApplication=null;
  }
  finally{app.Gate.Release();}
 }
}
