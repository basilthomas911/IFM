using Microsoft.Extensions.Logging.Abstractions;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.Backtesting.Trading;
using TomasAI.IFM.Application.Backtesting.Worker.Preparation;
using TomasAI.IFM.Application.Storage.Composition;
using TomasAI.IFM.Application.TradeBroker;
using TomasAI.IFM.Application.TradeBroker.Contracts;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Realtime.Actor;
using TomasAI.IFM.Framework.Storage;
using TomasAI.IFM.Framework.TradeBroker.InteractiveBrokers.Emulator.Engine;
using TomasAI.IFM.Framework.TradeBroker.InteractiveBrokers.Emulator.OrderExecution;
using TomasAI.IFM.Framework.TradeBroker.InteractiveBrokers.Emulator.BrokerAccount;
namespace TomasAI.IFM.Application.Backtesting.Worker.Trading;
public sealed partial class BacktestingPreparedRamNormalGraphCreator
{
 void InitializeResidentBroker(ResidentApplication app,Allocation state,Dictionary<string,string?> cfg)
 {
  var settings=input.FinancialSettings;var run=state.Run;
  var scenario=state.EmulatorClock!.CreateScenario(settings.Account,settings.InitialCapitalUsd,settings.CommissionPerContractSideUsd,
   settings.MaximumQuoteAge,settings.FuturesCashPolicy,settings.IntradayFuturesMarginPerContractUsd,settings.SlippageTicks,settings.BrokerResponseLatency)
   with{CapitalPolicyVersion=settings.CapitalPolicyVersion};
  scenario=settings.BindResearchCosts(scenario);
  state.Store=new(cfg["TradeBroker:Emulator:LedgerPath"]!);
  var ledger=new EmulatorLedger(scenario,state.EmulatorClock,state.Store,state.Observations);
  var broker=new InteractiveBrokersEmulatorTradeBroker(new EmulatedOrderExecutionBroker(ledger),new EmulatedBrokerAccount(ledger),
   app.Graph?.Logger??NullLogger.Instance,state.Clock!,state.Observations,BrokerQuoteIngressOwner.NativeReplay);
  var workflow=new IntrinsicTimeStrategyWorkflowOptions{Enabled=true,EsDailyOnly=true,LocalDecisionRuntimeEnabled=false,
   PortfolioId=input.FinancialRecipe.PortfolioId,FundId=input.FinancialRecipe.FundId};
  var paper=new EsDailyPaperOwner.RunContext(state.RunServices!,broker,workflow,state.Replay!){ExecutionHost=app.Executor};
  state.ResidentState=new(state.Scheduler!,paper,new(state.EmulatorClock,ledger,broker));
  state.Context=app.Runtime.Router.Register(state.Clock!,state.Barrier!,state.Work!,state.ResidentState);
  var named=ApplicationStorageConnections.Create(cfg.GetValueOrDefault("IFM_TEST_POSTGRES_CONNECTION")??cfg["Storage:PostgresConnection"]!,
   cfg["ConnectionStrings:TradeTickQuoteDbConnection"]!);
  var connections=new TomasAI.IFM.Shared.Storage.DbConnectionSettings();
  foreach(var name in BacktestingResidentApplicationRuntime.ConnectionNames)
  {
   var value=named[name];
   var actual=name=="SequenceIdDbConnection"&&app.Bootstrap?.Configuration is{} bootstrap
    ?bootstrap.GetValueOrDefault("IFM_TEST_POSTGRES_CONNECTION")??bootstrap["Storage:PostgresConnection"]!:value.ConnectionString;
   connections.Add(name,actual,value.ProviderName);
  }
  state.Storage=new(run.RunId,connections,BacktestingResidentApplicationRuntime.ConnectionNames,state.Clock!);
  state.ServiceBinding=app.Runtime.BindRun(state.Context,new(new BacktestingRamMetadataAccessPolicy(new(run.RunId,run.Generation),
   state.Clock!,state.Barrier!,state.Lifetime.Token),state.SeedPublication!,state.Opening,scenario,state.Observations!,state.Store,state.Storage));
  app.Runtime.Router.EnableIndependentRuns(state.Context);
 }
 async Task InitializeResidentSourceAsync(Allocation state,CancellationToken token)
 {
  token.ThrowIfCancellationRequested();
  var ledger=state.ResidentState!.Emulator.Ledger;var broker=state.ResidentState.Paper.Broker;var paper=state.Get<EsDailyPaperOwner>();
  state.Source=new(state.Run,new(state.Clock!,state.Barrier!,state.Work!,state.EmulatorClock!,ledger,input.Instrument,paper,broker,
   state.Observations!,state.Ram!,state.Replay!,state.Scheduler!,()=>{paper.NotifyRamFinancialChange();state.Financial?.NotifyFinancialChanged();},
   async ct=>{if(state.Financial is{} financial)await financial.AwaitCurrentFinancialBoundaryAsync(ct).ConfigureAwait(false);}){IdleCoalescingBoundaryUtc=new DateTimeOffset(DateTime.SpecifyKind(state.Request.Activation.FlattenUtc,DateTimeKind.Utc))},
   input.SourceLimits with{EvidencePath=Path.Combine(state.Directory!,"source-join.json")},state.Lifetime.Token);
  state.Source.BindResidentRunScope(state.EnterRunContext);
  using(state.Source.EnterCurrentFrame())
  {var head=ledger.CommitBacktestingAccountRefresh(state.EmulatorClock!);state.Observations!.RequestAccountRefresh(head.Generation,head.SourceSequence);}
  await Task.CompletedTask;
 }
}
