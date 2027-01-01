using TomasAI.IFM.Application.Storage.EsDailySnapshot;
using System.Collections.Immutable;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.Backtesting.Control;
using TomasAI.IFM.Application.Backtesting.Worker.Preparation;
using TomasAI.IFM.Application.EventSourcing;
using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Application.Storage.EventSourceDb;
using TomasAI.IFM.Domain.Portfolio.Financial.Repository;
using TomasAI.IFM.Domain.Portfolio.Shared.Execution.EsDaily;
using TomasAI.IFM.Domain.Reference.ParameterSets.Model;
using TomasAI.IFM.Domain.Portfolio.OrderComposition.Model;
using TomasAI.IFM.Domain.Portfolio.OrderComposition.Repository;
using TomasAI.IFM.Domain.Reference.ParameterSets.Assignment.Command.Model;
using TomasAI.IFM.Domain.Reference.ParameterSets.EsDaily;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Domain.Reference.Shared.StrategyCatalog;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Capture;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Financial;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Evaluation;
namespace TomasAI.IFM.Application.Backtesting.Worker.Trading;
public sealed partial class BacktestingPreparedRamNormalGraphCreator
{
 async Task BindActualFinancialCompositionAsync(Allocation s,BacktestingPreparedResidentContext prepared,
  ReplayPortfolioFinancialBaselineRecipe recipe,EsDailyDeploymentId deployment,CancellationToken token)
 {
  var db=s.Get<IDbContextFactory>();var parameters=s.Get<IParameterSetsApi>();
  var template=s.Application?.Template??await LoadResidentPlanTemplateAsync(s,prepared,recipe,deployment,token).ConfigureAwait(false);
  var bundle=template.AssignedBundle;
  var scope=EsDailyParameterScopeModel.Create(s.Replay!.Account,recipe.FundId,recipe.PortfolioId);
  var plan=template.CreatePlan();s.Replay.Bind(plan);
  var request=new EsDailyFinancialPublicationRequest(input.SourceLimits.SnapshotNamespace,s.Run.RunId.ToString("D"),input.Instrument.ContractId,prepared.SessionDate);
  // Cold readiness must succeed before a standing grant can be activated. The normal Paper
  // transition publishes a new enabled root, which is resolved again below before cache publication.
  _=await RuntimeConfigurationsAsync(s,bundle,request,prepared.Payload.StrategyTemplates,prepared.Payload.Classification,token,publish:false).ConfigureAwait(false);
  var audit=s.Application is null?s.Get<IEsDailySnapshotDecisionSink>()as EsDailyBoundedAuditSink:
   (s.Audit??=CreateResidentAudit(s)).Sink;
  if(audit is null)throw new InvalidOperationException("Actual bounded audit binding required.");
  if(s.Application is null){_=s.Get<EsDailySnapshotAuditAppender>();_=s.Get<BacktestingRamIndependentAuditDelivery>();}
  var paper=s.Get<EsDailyPaperOwner>();
  await paper.EnsureSnapshotAsync(bundle,s.Request.SessionId,s.Request.Activation.RthOpenUtc,s.Request.Activation.FlattenUtc,token).ConfigureAwait(false);
  if(!paper.Ready||paper.ActiveGrant is not{} grant)throw new InvalidOperationException("Actual normal paper owner not ready.");
  var activeBundle=await parameters.AssignedEsDailyBundleAsync(scope,token).ConfigureAwait(false);
  if(!activeBundle.Success||activeBundle.Value is not{Failure:AssignedEsDailyBundleFailure.None,Root:{}} currentBundle)
   throw new InvalidOperationException("Actual enabled assignment readback required.");
  await s.Scheduler!.WaitForOwnersAsync(["EsDailyExecution.Monitor"],TimeSpan.FromSeconds(15),token).ConfigureAwait(false);
  var authority=s.Get<FinancialAuthorityPreparationStore>();var state=await authority.ReadAsync(plan.Portfolio,token).ConfigureAwait(false);
  var policies=await EsDailyExecutionStage.PreparePoliciesAsync(plan,bundle.Children,EsDailyExecutionStage.WithinStandingGrant(state,grant),db,s.Clock!.GetUtcNow().UtcDateTime,_=>{},token).ConfigureAwait(false);

  var runtime=await RuntimeConfigurationsAsync(s,currentBundle,request,prepared.Payload.StrategyTemplates,prepared.Payload.Classification,token).ConfigureAwait(false);

  var resources=new EsDailyNormalFinancialResources(s.Replay,paper,s.Get<PortfolioOrderCompositionStore>(),s.Get<PortfolioDecisionStateCache>(),authority,
   s.Get<IPostgresEventTransaction>(),s.Get<EsDailySnapshotFinancialOwner>(),s.Get<EsDailySnapshotFinancialMemory>(),audit,null,
   ct=>ValueTask.FromResult<IEsDailySnapshotFiniteTimerLease?>(new TimerLease(s,128,input.SourceLimits.MaximumTimerCallbacks)),policies)
   {RuntimeConfigurations=runtime,EnterRunContext=s.Application is null?null:()=>s.EnterRunContext()??EmptyRunScope.Instance};
  s.Financial=new(resources,request,s.Request.SessionId,new EsDailyHandoffCapability("PreparedHistoricalRAM",true,true),
   input.MaximumPreparedSubmissions,input.MaximumPreparedSubmissionBytes,_=>{},s.Lifetime.Token);
  await StartIndependentAuditAsync(audit,token).ConfigureAwait(false);
  await s.Financial.StartFinancialCacheAsync(token).ConfigureAwait(false);
 }
}
