using System.Collections.Concurrent;
using System.Collections.Immutable;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using NATS.Client.Core;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.Backtesting.Control;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.Identity;
using TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Command.Actor;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Domain.Reference.ParameterSets.Model;
using TomasAI.IFM.Domain.Reference.ParameterSets.EsDaily;
using TomasAI.IFM.Framework.Messaging.NatsJetStream;
using TomasAI.IFM.Framework.SequenceId;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;

namespace TomasAI.IFM.Application.Backtesting.Worker.Trading;

public sealed partial class BacktestingPreparedRamNormalGraphCreator
{
 sealed class ResidentApplication(BacktestingPreparedRamNormalGraphCreator owner,Guid id)
 {
  public BacktestingPreparedRamNormalGraphCreator Owner{get;}=owner;
  public Guid Id{get;}=id;
  public readonly BacktestingResidentApplicationRuntime Runtime=new(new());
  public readonly ConcurrentDictionary<Guid,Allocation> Allocations=new();
  public readonly SemaphoreSlim Gate=new(1,1);
  public BacktestingNormalFinancialGraph? Graph;
  public Allocation? Bootstrap;
  public NatsConnectionManager? Nats;
  public EsDailyResidentExecutionHost? Executor;
  public ResidentPlanTemplate? Template;
  public TomasAI.IFM.Domain.MarketData.Shared.ViewModels.FuturesContractV3ReadModel? QualifiedFutureDefinition;
  public BacktestingResidentRuntimeSnapshot? ReadyIdentity;
  public readonly BacktestingResidentRuntimeDiagnostics Diagnostics=new();
  public bool Ready,Stopping;
  public Allocation Current=>Allocations.TryGetValue(Runtime.Router.RequireCurrent().RunId,out var allocation)
   ?allocation:throw new InvalidOperationException("BACKTEST.RESIDENT.ALLOCATION_NOT_BOUND");
 }

 /// <summary>Start all reusable owners once. This creates no strategy evaluation or trade.</summary>
 public async Task StartResidentAsync(BacktestingPreparedResidentContext prepared,
  IReadOnlyDictionary<string,string?> infrastructure,CancellationToken token)
 {
  if(residentApplication is not null)throw new InvalidOperationException("BACKTEST.RESIDENT.START_IS_ONE_SHOT");
  if(seedReceipt is null||prepareRunConfiguration is null)throw new InvalidOperationException("BACKTEST.RESIDENT.CLEAN_SNAPSHOT_REQUIRED");
  await BacktestingPreparedFinancialAdmission.RequireAsync(input,executionReleased,token).ConfigureAwait(false);
  var id=Guid.Parse(infrastructure["Backtesting:Financial:ResidentGroupId"]!);
  var app=new ResidentApplication(this,id);residentApplication=app;
  var run=new BacktestingResidentRunContext(Guid.NewGuid(),1,prepared.PreparedSessionId,prepared.Revision,
   BacktestingPreparedConfigurationValidation.Strategies.ToImmutableArray(),new(Guid.NewGuid(),prepared.SessionDate,
    prepared.SessionDate,input.FinancialSettings.InitialCapitalUsd,prepared.PayloadSha256,prepared.PayloadSha256));
  var state=await AllocateResidentStateAsync(app,prepared,run,token).ConfigureAwait(false);app.Bootstrap=state;
  using(state.EnterRunContext())
  {
   app.Nats=new(NatsRequestReplyMode.SharedInbox,new NatsAuthOpts{Username=state.Configuration!["Nats:Username"],Password=state.Configuration["Nats:Password"]});
   var graph=app.Runtime.CreateGraph(input.Workspace,state.Directory!,state.Configuration,app.Id,app.Nats,
    state.Configuration["IFM_TEST_NATS_URL"]!,input.FinancialSettings,input.Deployment.StopRiskPolicy,
    (builder,_,_)=>ConfigureResidentAudit(builder,app));
   app.Graph=graph;state.Graph=graph;
   state.RunServices!.Bind(app.Runtime.CreateRunServiceProvider(state.Context!,graph.Services));
   app.Diagnostics.Record(BacktestingResidentRuntimeOperation.GraphConstructed,graph);
   app.Diagnostics.Record(BacktestingResidentRuntimeOperation.ContainerConstructed,graph.Container);
   await graph.StartFromCleanSeedAsync(input,seedReceipt,
    ct=>BacktestingPreparedFinancialAdmission.RequireAsync(input,executionReleased,ct),
    (_,ct)=>InitializeResidentSourceAsync(state,ct),()=>state.Source!.EnterCurrentFrame(),token).ConfigureAwait(false);
   app.Diagnostics.Record(BacktestingResidentRuntimeOperation.GraphStarted,graph);
   foreach(var actor in graph.Services.GetRequiredService<IActorSupervisor>().Children.Values)
   {app.Diagnostics.Record(BacktestingResidentRuntimeOperation.ActorConstructed,actor);app.Diagnostics.Record(BacktestingResidentRuntimeOperation.ActorStarted,actor);}
   using(state.Source!.EnterCurrentFrame())
   {
    await ActorSystemBootstrap.For(state.Get<IActorSupervisor>()).ActivateAsync(token).ConfigureAwait(false);
    await ValidateSeedStateAsync(state,seedReceipt,token).ConfigureAwait(false);
    await StartFinancialBridgesAsync(state,Recipe(run,false)).ConfigureAwait(false);
    app.Template=await LoadResidentPlanTemplateAsync(state,prepared,Recipe(run,false),new(seedReceipt.DeploymentId),token).ConfigureAwait(false);
    var prototype=app.Template.CreatePlan();
    var profile=prototype.Draft(((EsDailyPortfolioParameterValue)app.Template.AssignedBundle.Root!.Parameters!).Value,
     app.Template.AssignedBundle.Root.Reference);
    var physical=new EsDailyExecutionRuntimeOptions(true,$"Emulator/{Uri.EscapeDataString(input.FinancialSettings.Account)}/ES/Daily",
     TimeSpan.FromMilliseconds(profile.MaximumEvidenceAgeMilliseconds),TimeSpan.FromSeconds(profile.ShutdownDeadlineSeconds))
    {DispatchSoftDeadline=TimeSpan.FromMilliseconds(profile.AcknowledgmentSoftDeadlineMilliseconds),OwnerStallDeadline=TimeSpan.FromSeconds(profile.OwnerStallDeadlineSeconds)};
    app.Executor=new(new EsDailyTradeExecutionCommandContext(state.Get<IActorSupervisor>()),physical,
     ActorSystemBootstrap.For(state.Get<IActorSupervisor>()),app.Runtime.FinancialAccessor,state.Get<Microsoft.Extensions.Logging.ILogger<EsDailyTradeExecutionCommandActor>>());
    await app.Executor.StartAsync(token).ConfigureAwait(false);
    await app.Executor.PrepareIdentifierPoolsAsync(state.Get<ISequenceIdApi>(),new(profile.IdentifierBlocksPerPool,profile.IdentifierLowWatermark),token).ConfigureAwait(false);
    app.Diagnostics.Record(BacktestingResidentRuntimeOperation.ActorConstructed,app.Executor.ExecutionActor);
    app.Diagnostics.Record(BacktestingResidentRuntimeOperation.ActorStarted,app.Executor.ExecutionActor);
   }
   await StopResidentBridgesAsync(state).ConfigureAwait(false);
   await state.Source.JoinUnusedPreparationAsync(token).ConfigureAwait(false);
  }
  app.ReadyIdentity=CaptureResidentIdentity(app,"Ready");
  File.WriteAllBytes(Path.Combine(state.Directory!,"resident-runtime-ready.json"),
   System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(app.ReadyIdentity));
  app.Ready=true;
 }

 async ValueTask<BacktestingResidentFinancialGraph> CreateResidentRunAsync(BacktestingPreparedResidentContext prepared,
  BacktestingResidentRunContext run,BacktestingResidentFinancialSetup setup,CancellationToken token)
 {
  var app=residentApplication!;
  await app.Gate.WaitAsync(token).ConfigureAwait(false);
  try
  {
   if(!app.Ready||app.Stopping||!setup.Enabled||setup.Host!=input)throw new InvalidOperationException("BACKTEST.RESIDENT.STARTUP_REQUIRED");
   var state=await AllocateResidentStateAsync(app,prepared,run,token).ConfigureAwait(false);
   state.Graph=app.Graph;state.RunServices!.Bind(app.Runtime.CreateRunServiceProvider(state.Context!,app.Graph!.Services));
   try
   {
    using(state.EnterRunContext())
    {
     await InitializeResidentSourceAsync(state,token).ConfigureAwait(false);
     using(state.Source!.EnterCurrentFrame())
     {
      state.SeedPublication!.Bind(await state.Get<EsDailyDeploymentStore>().ReadAsync(new(seedReceipt!.DeploymentId),token).ConfigureAwait(false)
       ??throw new InvalidDataException("BACKTEST.RESIDENT.PREPARED_DEPLOYMENT_MISSING"));
      await StartFinancialBridgesAsync(state,Recipe(run,false)).ConfigureAwait(false);
      state.Monitor=state.Get<EsDailyPaperOwner>().InstallResidentRunMonitor();
      await BindActualFinancialCompositionAsync(state,prepared,Recipe(run,false),new(seedReceipt.DeploymentId),token).ConfigureAwait(false);
     }
     CaptureAndRequireResidentIdentity(app,"RunBound/"+run.RunId.ToString("N"));
     return new(state.Financial!,state.Source!,state,state.Get<TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.EsDailyCanonicalLimits>());
    }
   }
   catch(Exception error){state.Failure=error.GetType().Name;throw new BacktestingResidentFinancialScopeCreationFailure("BACKTEST.RESIDENT.RUN_BINDING_RETAINED",state,error);}
  }
  finally{app.Gate.Release();}
 }
}
