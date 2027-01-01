using System.Security.Cryptography;
using System.Text.Json;
using TomasAI.IFM.Application.Api.Server.Core.Startup.Application;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.Backtesting.Control;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.Backtesting.Worker.Preparation;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
namespace TomasAI.IFM.Application.Backtesting.Worker.Trading;
public sealed partial class BacktestingPreparedRamNormalGraphCreator
{
 void InitializeResidentData(ResidentApplication app,Allocation state,BacktestingPreparedResidentContext prepared,Dictionary<string,string?> cfg)
 {
  var run=state.Run;var payload=prepared.Payload;
  var first=payload.CausalSource?.Trades.First().AvailableNs??payload.ReplayRecords.First().AvailableNs;
  state.Clock=new(ReplayInputMerge.ClockInstant(first),new(run.RunId,run.Generation));
  state.Barrier=new(state.Clock.Identity);state.Work=new(state.Clock,state.Barrier);state.Work.RequireFrames();
  state.Scheduler=new(state.Clock,state.Barrier,state.Work);state.EmulatorClock=new(state.Clock);
  var recipe=Recipe(run,false);var settings=input.FinancialSettings;
  state.Request=ForRun(input.Deployment.Request,run,settings.Account,recipe);
  state.Request=state.Request with{Portfolio=state.Request.Portfolio with{ParameterSetId=seedReceipt!.ConfigurationId,Version=seedReceipt.Root.Version}};
  state.Ram=new(new(EsDailyRamSourceKind.PreparedHistorical,run.RunId,run.SourceEpoch,state.Request.SessionId),input.MaximumRetainedObservations);
  state.Replay=new(state.Clock,state.Scheduler,settings.Account,recipe.PortfolioId,recipe.FundId,seedReceipt.ConfigurationId);
  state.Replay.BindRamSource(state.Ram);state.Observations=new(state.Clock,state.Work,settings.Account);
  state.Directory=Path.Combine(input.MutableRoot,run.RunId.ToString("N"));
  if(Directory.Exists(state.Directory))throw new InvalidOperationException("BACKTEST.RESIDENT.FRESH_DATA_DIRECTORY_REQUIRED");
  Directory.CreateDirectory(state.Directory);
  foreach(var pair in BacktestingRunStoragePaths.Create(state.Directory))cfg[pair.Key]=pair.Value;
  cfg["Logging:File:Path"]=Path.Combine(state.Directory,"application.log");
  cfg["AppSettings:IntrinsicTimeStrategyWorkflow:PortfolioId"]=recipe.PortfolioId.ToString(System.Globalization.CultureInfo.InvariantCulture);
  cfg["AppSettings:IntrinsicTimeStrategyWorkflow:FundId"]=recipe.FundId.ToString(System.Globalization.CultureInfo.InvariantCulture);
  cfg["TradeBroker:Emulator:AccountAlias"]=settings.Account;
  cfg["AppSettings:IntrinsicTimeStrategyWorkflow:DevelopmentPortfolio:Enabled"]="true";
  cfg["AppSettings:IntrinsicTimeStrategyWorkflow:DevelopmentPortfolio:ExecutionAccountReference"]=settings.Account;
  state.ResourceHash=Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(cfg)));
  var expected=new EsDailyPreparedDeploymentConfiguration(run.RunId,run.Generation,state.Clock.WorkerGenerationId,
   state.ResourceHash,state.PreparedHash!,state.PreparedHash!,input.Deployment.Guard with{ParameterSetId=state.Request.GuardSetId,Version=state.Request.GuardVersion});
  state.Request=state.Request with{PreparedConfiguration=expected};
  var scope=new BacktestingPreparedDeploymentScope(run,state.Clock,expected,
   new(state.Request with{PreparedConfiguration=null},expected.Guard,input.Deployment.StopRiskPolicy),()=>state.Lifetime.Token.ThrowIfCancellationRequested());
  state.SeedPublication=new(scope,state,input,seedReceipt);
  InitializeResidentBroker(app,state,cfg);
 }
}
