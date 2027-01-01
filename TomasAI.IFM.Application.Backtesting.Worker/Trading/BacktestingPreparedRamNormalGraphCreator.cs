using System.Collections.Immutable;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.Backtesting.Control;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.Backtesting.Trading;
using TomasAI.IFM.Application.Backtesting.Worker.Preparation;
using TomasAI.IFM.Application.TradeBroker.Contracts;
using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Domain.Portfolio.Shared.Financial;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.Workloads;
namespace TomasAI.IFM.Application.Backtesting.Worker.Trading;

/// <summary>Real normal application composition. Construction starts nothing; current
/// recovery/package admission and complete saved inputs are required before allocation.</summary>
public sealed partial class BacktestingPreparedRamNormalGraphCreator : IAsyncDisposable
{
 ResidentApplication? residentApplication;
 readonly BacktestingPreparedFinancialHostSetup input;
 readonly bool executionReleased;
 readonly Func<BacktestingResidentRunContext,CancellationToken,ValueTask<Dictionary<string,string?>>>? prepareRunConfiguration;
 readonly BacktestingPreparedFinancialSeedReceipt? seedReceipt;
 public BacktestingPreparedRamNormalGraphCreator(BacktestingPreparedFinancialHostSetup input,bool executionReleased=false,
  Func<BacktestingResidentRunContext,CancellationToken,ValueTask<Dictionary<string,string?>>>? prepareRunConfiguration=null)
  :this(input,executionReleased,prepareRunConfiguration,null){}
 public BacktestingPreparedRamNormalGraphCreator(BacktestingPreparedFinancialHostSetup input,bool executionReleased,
  Func<BacktestingResidentRunContext,CancellationToken,ValueTask<Dictionary<string,string?>>>? prepareRunConfiguration,
  BacktestingPreparedFinancialSeedReceipt? seedReceipt)
 {this.input=input;this.executionReleased=executionReleased;this.prepareRunConfiguration=prepareRunConfiguration;this.seedReceipt=seedReceipt;}
 // Private replay profile keeps normal protection/deployment owners, while the explicit cache owner replaces the duplicate periodic preparation producer.
 public static Type[] SelectedHostedServices => [typeof(EsDailyPaperOwner),typeof(TomasAI.IFM.Application.Api.Server.Core.Deployment.Validation.DeploymentIdentityEnforcementService)];
 public async ValueTask<BacktestingResidentFinancialGraph> CreateAsync(BacktestingPreparedResidentContext prepared,
  BacktestingResidentRunContext run,BacktestingResidentFinancialSetup setup,CancellationToken admission)
 {
  await BacktestingPreparedFinancialAdmission.RequireAsync(input,executionReleased,admission).ConfigureAwait(false);
  if(residentApplication is not null)return await CreateResidentRunAsync(prepared,run,setup,admission).ConfigureAwait(false);
  return await CreateCoreAsync(prepared,run,setup,
   ct=>BacktestingPreparedFinancialAdmission.RequireAsync(input,executionReleased,ct),admission).ConfigureAwait(false);
 }
 async ValueTask<BacktestingResidentFinancialGraph> CreateCoreAsync(BacktestingPreparedResidentContext prepared,
  BacktestingResidentRunContext run,BacktestingResidentFinancialSetup setup,Func<CancellationToken,ValueTask> requireAdmission,CancellationToken admission)
 {
  var state=await StartAllocationAsync(prepared,run,setup,requireAdmission,admission,false).ConfigureAwait(false);
  try{
   using(state.Source!.EnterCurrentFrame()){
    await ActorSystemBootstrap.For(state.Get<IActorSupervisor>()).ActivateAsync(admission).ConfigureAwait(false);
    var recipe=Recipe(run,false);
    if(seedReceipt is null)await BootstrapFinancialAsync(state,prepared,run,recipe,admission).ConfigureAwait(false);
    else{
     await ValidateSeedStateAsync(state,seedReceipt,admission).ConfigureAwait(false);
     await StartFinancialBridgesAsync(state,recipe).ConfigureAwait(false);
     await BindActualFinancialCompositionAsync(state,prepared,recipe,new(seedReceipt.DeploymentId),admission).ConfigureAwait(false);
    }
   }
   return new(state.Financial!,state.Source!,state,state.Get<EsDailyCanonicalLimits>());
  }catch(Exception error){state.Failure=error.GetType().Name;throw new BacktestingResidentFinancialScopeCreationFailure(
   "BACKTEST.FINANCIAL.NORMAL_STARTUP_RETAINED",state,error);}
 }
 ReplayPortfolioFinancialBaselineRecipe Recipe(BacktestingResidentRunContext run,bool seed)
  =>input.FinancialRecipe with{AccountAlias=seed||seedReceipt is not null?input.FinancialSettings.Account:input.FinancialSettings.Account+"-"+run.RunId.ToString("N"),
   BaselineIdentity=seedReceipt?.ConfigurationId??run.RunId};
 async ValueTask<Allocation> StartAllocationAsync(BacktestingPreparedResidentContext prepared,
  BacktestingResidentRunContext run,BacktestingResidentFinancialSetup setup,Func<CancellationToken,ValueTask> requireAdmission,
  CancellationToken admission,bool preparingSeed)
 {
  if(!setup.Enabled||setup.Host!=input||run.PreparedSessionId!=prepared.PreparedSessionId||
     prepared.SessionDate!=input.Deployment.Request.SessionId.Date||run.RunId==Guid.Empty||run.SourceEpoch==Guid.Empty)
   throw new InvalidDataException("BACKTEST.FINANCIAL.EXACT_SAVED_SESSION_REQUIRED");
  if(input.FinancialSettings.ResearchSessionDate is{} researchDate)
  {
   var expectedCost=TomasAI.IFM.Framework.TradeBroker.Contracts.ResearchIbkrCostProfile.RoundTripCost(researchDate);
   foreach(var template in prepared.Payload.StrategyTemplates.Where(t=>t.Strategy=="MorningBull"))
   {
    var protection=template.PolicyDeclarations?.ProtectionConstruction;
    if(protection is null||protection.DeclaredRoundTripCostUsd!=expectedCost||
       protection.CostModelId!=TomasAI.IFM.Framework.TradeBroker.Contracts.ResearchIbkrCostProfile.Version||
       string.IsNullOrWhiteSpace(protection.CostPriceBasis))
     throw new InvalidDataException("BACKTEST.FINANCIAL.RESEARCH_IBKR_PROTECTION_COST_BINDING_MISMATCH");
   }
  }
  if((prepared.Payload.CausalSource?.Trades.Length??prepared.Payload.ReplayRecords.Length)>input.SourceLimits.MaximumSourceFrames)
   throw new InvalidDataException("BACKTEST.FINANCIAL.SELECTED_SOURCE_EXCEEDS_EXPLICIT_BOUND");
  var state=new Allocation(run);
  try{
   seedReceipt?.Require(input,run.RunId);
   var p=prepared.Payload;var first=p.CausalSource?.Trades.First().AvailableNs??p.ReplayRecords.First().AvailableNs;
   var instant=preparingSeed?new DateTimeOffset(input.Deployment.Request.Activation.RthOpenUtc,TimeSpan.Zero):ReplayInputMerge.ClockInstant(first);
   state.Clock=new(instant,new(run.RunId,run.Generation));
   state.Barrier=new(state.Clock.Identity);state.Work=new(state.Clock,state.Barrier);state.Scheduler=new(state.Clock,state.Barrier,state.Work);
   state.EmulatorClock=new(state.Clock);
   var recipe=Recipe(run,preparingSeed);var account=recipe.AccountAlias;
   var settings=input.FinancialSettings with{Account=account};
   state.Request=ForRun(input.Deployment.Request,run,account,recipe);
   if(seedReceipt is not null)state.Request=state.Request with{Portfolio=state.Request.Portfolio with{ParameterSetId=seedReceipt.ConfigurationId,Version=seedReceipt.Root.Version}};
   state.Ram=new(new(EsDailyRamSourceKind.PreparedHistorical,run.RunId,run.SourceEpoch,state.Request.SessionId),input.MaximumRetainedObservations);
   state.Replay=new(state.Clock,state.Scheduler,account,recipe.PortfolioId,recipe.FundId,seedReceipt?.ConfigurationId??run.RunId);state.Replay.BindRamSource(state.Ram);
   state.Observations=new(state.Clock,state.Work,account);
   state.Directory=Path.Combine(input.MutableRoot,run.RunId.ToString("N"));
   var configuration=prepareRunConfiguration is null?input.Configuration(run.RunId):await prepareRunConfiguration(run,admission).ConfigureAwait(false);
   var target=new Npgsql.NpgsqlConnectionStringBuilder(configuration.GetValueOrDefault("Storage:PostgresConnection"));
   if(target.Database!="ifm_ram_"+run.RunId.ToString("N")||configuration.GetValueOrDefault("Nats:Username")!="ifm_ram_"+run.RunId.ToString("N")||
    !string.IsNullOrEmpty(target.Username)||!string.IsNullOrEmpty(target.Password)||string.IsNullOrWhiteSpace(configuration.GetValueOrDefault("Nats:Password")))
    throw new InvalidDataException("BACKTEST.FINANCIAL.FRESH_RUN_RESOURCE_BINDING_REQUIRED");
   state.PreparedHash=prepared.PayloadSha256;
   configuration["Logging:File:Path"]=Path.Combine(state.Directory,"application.log");
   configuration["AppSettings:IntrinsicTimeStrategyWorkflow:PortfolioId"]=recipe.PortfolioId.ToString();
   configuration["AppSettings:IntrinsicTimeStrategyWorkflow:FundId"]=recipe.FundId.ToString();
   configuration["TradeBroker:Emulator:AccountAlias"]=account;
   // Same scoped session-authority binding as the qualified financial root. Backtesting
   // remains outside the general Development provisioning environment/startup path.
   const string sessionPortfolio="AppSettings:IntrinsicTimeStrategyWorkflow:DevelopmentPortfolio:";
   configuration[sessionPortfolio+"Enabled"]="true";
   configuration[sessionPortfolio+"ExecutionAccountReference"]=account;
   state.ResourceHash=Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(configuration)));
   if(Directory.Exists(state.Directory))throw new InvalidOperationException("BACKTEST.FINANCIAL.FRESH_MUTABLE_SCOPE_REQUIRED");
   Directory.CreateDirectory(state.Directory);
   state.Graph=BacktestingNormalFinancialGraph.Create(input.Workspace,state.Directory,configuration,state.Clock,
    StorageWorkloadSelection.AuthenticatedFileReplay,(builder,container,logger)=>Configure(builder,container,logger,state,settings),
    SelectedHostedServices,new BacktestingRamFinancialActorRegistry().ImplementationTypes);
   Task Initialize(BacktestingNormalFinancialGraph graph,CancellationToken ct)=>InitializeSourceAsync(state,run,ct);
   if(seedReceipt is null)await state.Graph.StartAsync(requireAdmission,Initialize,()=>state.Source!.EnterCurrentFrame(),admission).ConfigureAwait(false);
   else await state.Graph.StartFromCleanSeedAsync(input,seedReceipt,requireAdmission,Initialize,()=>state.Source!.EnterCurrentFrame(),admission).ConfigureAwait(false);
   return state;
  }catch(Exception error){state.Failure=error.GetType().Name;throw new BacktestingResidentFinancialScopeCreationFailure(
   "BACKTEST.FINANCIAL.NORMAL_STARTUP_RETAINED",state,error);}
 }
 static EsDailyDeploymentRequest ForRun(EsDailyDeploymentRequest source,BacktestingResidentRunContext run,string account,ReplayPortfolioFinancialBaselineRecipe recipe)
  =>source with{SessionId=source.SessionId with{ScopeId=run.RunId},ExpectedAssignmentRevision=0,PublishExecutionCatalog=true,
   Portfolio=source.Portfolio with{ParameterSetId=run.RunId,Version=1,AccountAlias=account,PortfolioId=recipe.PortfolioId,FundId=recipe.FundId,SingleActorExecution=null},
   Strategies=source.Strategies.Select(s=>s with{ParameterSetId=Guid.NewGuid(),Version=1}).ToArray(),
   Filter=source.Filter with{ParameterSetId=Guid.NewGuid(),Version=1},GuardSetId=Guid.NewGuid(),GuardVersion=1,
   GuardCalculation=source.GuardCalculation is {} calculation ? calculation with{EntityId=(source.SessionId with{ScopeId=run.RunId}).HistoryId,CommandId=Guid.NewGuid(),
    Subject=new(ActorType.Command,CalculateEsDailyGuardCommand.Actor,CalculateEsDailyGuardCommand.Verb,(source.SessionId with{ScopeId=run.RunId}).HistoryId.Format())} : null!,
   Activation=source.Activation with{SourceEpoch=run.SourceEpoch,CaptureOnly=true}};
}

