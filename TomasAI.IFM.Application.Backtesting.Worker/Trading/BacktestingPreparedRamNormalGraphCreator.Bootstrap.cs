using Microsoft.Extensions.Logging;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.Backtesting.Control;
using TomasAI.IFM.Application.Backtesting.Worker.Preparation;
using TomasAI.IFM.Application.MarketData.Contracts;
using TomasAI.IFM.Application.MarketData.Databento;
using TomasAI.IFM.Application.MarketData.TradeStrategySymbols;
using TomasAI.IFM.Domain.Portfolio.Shared.Financial;
using TomasAI.IFM.Domain.Portfolio.Persistence;
using TomasAI.IFM.Domain.Portfolio.Shared.ServiceApi;
using TomasAI.IFM.Domain.Reference.ParameterSets.EsDaily;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Domain.Reference.Shared.StrategyCatalog;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Realtime.Actor;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Framework.MarketData.DataBento;
using TomasAI.IFM.Shared.MarketData.Definitions;
namespace TomasAI.IFM.Application.Backtesting.Worker.Trading;
public sealed partial class BacktestingPreparedRamNormalGraphCreator
{
 async Task BootstrapFinancialAsync(Allocation s,BacktestingPreparedResidentContext prepared,BacktestingResidentRunContext run,
  ReplayPortfolioFinancialBaselineRecipe recipe,CancellationToken token)
 {
  await StartFinancialBridgesAsync(s,recipe).ConfigureAwait(false);
  var (deployment,_)=await PrepareFinancialBaselineAsync(s,prepared,recipe,token).ConfigureAwait(false);
  await BindActualFinancialCompositionAsync(s,prepared,recipe,deployment,token).ConfigureAwait(false);
 }
 async Task StartFinancialBridgesAsync(Allocation s,ReplayPortfolioFinancialBaselineRecipe recipe)
 {
  var broker=s.Get<TomasAI.IFM.Application.TradeBroker.Contracts.ITradeBroker>();
  var workflow=s.Get<IntrinsicTimeStrategyWorkflowOptions>();workflow.Enabled=true;workflow.EsDailyOnly=true;workflow.LocalDecisionRuntimeEnabled=false;
  workflow.PortfolioId=recipe.PortfolioId;workflow.FundId=recipe.FundId;workflow.AuthorizeBacktestingOpenings(s.Clock!,broker);
  if(s.Application is null){
   await s.Get<TomasAI.IFM.Domain.Trade.Order.Broker.Realtime.BrokerOrderObservationBridge>().StartAsync().ConfigureAwait(false);
   await s.Get<TomasAI.IFM.Domain.BrokerAccount.Realtime.BrokerAccountObservationBridge>().StartAsync().ConfigureAwait(false);
  }else{
   await s.Get<TomasAI.IFM.Domain.Trade.Order.Broker.Realtime.BrokerOrderObservationBridge>().AttachRunAsync().ConfigureAwait(false);
   await s.Get<TomasAI.IFM.Domain.BrokerAccount.Realtime.BrokerAccountObservationBridge>().AttachRunAsync().ConfigureAwait(false);
  }
 }
 async Task<(EsDailyDeploymentId Deployment,ReplayPortfolioFinancialReadiness Readiness)> PrepareFinancialBaselineAsync(
  Allocation s,BacktestingPreparedResidentContext prepared,ReplayPortfolioFinancialBaselineRecipe recipe,CancellationToken token)
 {
  using(var refresh=new InstrumentDefinitionRefresh(new Definitions(input.Definitions,s.Clock!),s.Get<IInstrumentDefinitionStore>(),
   new(){FeedOptions=DatabentoFeedOptions.ForProfile(FeedDeploymentProfile.Development,"GLBX.MDP3"),TradeStrategySymbolDatasets=input.Definitions.Select(d=>d.Dataset).Distinct().ToArray(),Contracts=[]},
   s.Clock!,s.Get<ILogger<InstrumentDefinitionRefresh>>()))await refresh.RefreshAsync(token).ConfigureAwait(false);
  var deployment=new EsDailyDeploymentId(Guid.NewGuid());var actors=s.Get<IActorService>();
  var begin=new BeginEsDailyDeploymentCommand{CommandId=Guid.NewGuid(),EntityId=deployment,Request=s.Request!,
   Subject=new(ActorType.Command,BeginEsDailyDeploymentCommand.Actor,BeginEsDailyDeploymentCommand.Verb,deployment.Format())};
  MessageOrigins.ForPublication(begin,s.Clock!);
  var result=await actors.RequestAsync<BeginEsDailyDeploymentCommand,EsDailyDeploymentId>(begin,token).ConfigureAwait(false);
  if(!result.Success)throw new InvalidOperationException("BACKTEST.FINANCIAL.NORMAL_DEPLOYMENT_REJECTED:"+result.ErrorMessage);
  var store=s.Get<EsDailyDeploymentStore>();
  await WaitAsync(async()=> (await store.ReadAsync(deployment,token).ConfigureAwait(false))?.Receipt.Phase>=EsDailyDeploymentPhase.Assigned,token).ConfigureAwait(false);
  var catalogs=new List<StoredStrategyCatalogDefinition>();
  foreach(var strategy in s.Request!.Strategies){
   var key=strategy.Workflow!.Deployment;var row=await s.Get<TomasAI.IFM.Application.Storage.IDbContextFactory>().ConfigurationDb.GetStrategyCatalogAsync(key,token).ConfigureAwait(false);
   if(row?.Status!=CatalogLifecycleStatus.Published)throw new InvalidOperationException("Actual published execution catalog required.");catalogs.Add(row);
  }
  var baseline=recipe.Author(input.FinancialSettings.InitialCapitalUsd,catalogs,includeMorningBear:true);
  var financialInput=new ReplayPortfolioFinancialInput(1,FinancialSeedKey.Compute(input),FinancialCanonicalHash.Compute(baseline),baseline,prepared.SessionDate,
   input.FinancialSettings.InitialCapitalUsd,Guid.NewGuid(),Guid.NewGuid(),Guid.NewGuid());
  var opening=new ReplayOpeningCapitalAuthority(s.Clock!,s.Barrier!,ReplayPortfolioFinancialPreparation.CreateGrant(financialInput));s.Opening.Bind(opening);
  var financial=new ReplayPortfolioFinancialPreparation(s.Clock!,s.Barrier!,()=>ActorSystemBootstrap.For(s.Get<IActorSupervisor>()).BusinessIsActive,
   s.Get<IPortfolioCommandApi>(),s.Get<IPortfolioFundCommandApi>(),s.Get<IPortfolioFinancialPolicyCommandApi>(),s.Get<IPortfolioFinancialApi>(),
   s.Get<IPortfolioEventStore>(),s.Get<TomasAI.IFM.Application.Storage.PortfolioDb.IPortfolioDbReadContext>(),opening);
  var readiness=await financial.PrepareAsync(financialInput,token).ConfigureAwait(false);
  return(deployment,readiness);
 }
 static async Task WaitAsync(Func<Task<bool>> ready,CancellationToken token)
 {
  using var bounded=CancellationTokenSource.CreateLinkedTokenSource(token);bounded.CancelAfter(TimeSpan.FromSeconds(60));
  while(!await ready().WaitAsync(bounded.Token).ConfigureAwait(false))await Task.Delay(25,bounded.Token).ConfigureAwait(false);
 }
 sealed class Definitions(ExactInstrumentDefinition[] rows,TimeProvider clock):IInstrumentDefinitionProvider
 {
  public async IAsyncEnumerable<ExactInstrumentDefinition> ReadLatestAsync(string dataset,[System.Runtime.CompilerServices.EnumeratorCancellation]CancellationToken token=default)
  {
   var now=checked((ulong)(clock.GetUtcNow().UtcTicks-DateTimeOffset.UnixEpoch.UtcTicks)*100);
   foreach(var row in rows.Where(r=>r.Dataset==dataset)){
    token.ThrowIfCancellationRequested();if(row.Deleted||row.InstrumentClass!="F"||row.Asset is not("ES"or"VX")||Math.Max(row.EventNanoseconds,row.ReceivedNanoseconds)>now)
     throw new InvalidDataException("Actual as-of prepared futures definition required.");yield return row;
   }
   await Task.CompletedTask;
  }
 }
}
