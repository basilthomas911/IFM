using Ifm.SnapshotPreparedHistoryOwner;
using Microsoft.Extensions.DependencyInjection;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Application.MarketData.Contracts.Historical;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
namespace Ifm.SnapshotFinancialNormalRoot;
public sealed partial class FinancialRootFacade
{
 readonly object financialPreparationGate=new();bool financialPreparationEntered;
 public FinancialPreparationClockBoundary? LastActualPreparationClockBoundary{get;private set;}
 FinancialPreparedHistoryBinding? preparedHistoryBinding;NormalPreparedHistorySetupReceipt? actualPreparedHistory;
 internal void BindPreparedHistoryInputs(FinancialPreparedHistoryBinding? binding)
 {if(preparedHistoryBinding is not null)throw new InvalidOperationException("FINANCIAL.PREPARATION.ONE_SHOT_INPUT_BINDING");binding?.Require(clock,owner);preparedHistoryBinding=binding;}
 public async Task<NormalPreparedHistorySetupReceipt> ImportAndPublishActualPreparedHistoryAsync(NormalPreparedHistorySetupInput input,CancellationToken token)
 {
  await RequireActualFinancialFrameWorkAsync(token).ConfigureAwait(false);
  var binding=preparedHistoryBinding??throw new InvalidOperationException("FINANCIAL.PREPARATION.HELD_ORIGINAL_INPUTS_NOT_INSTALLED");binding.Require(clock,owner);
  if(startup is not{IsCompletedSuccessfully:true}||actors?.IsReady!=true||input.RunId!=invocation.Subject.RunId||input.ControlGeneration!=invocation.Subject.ControlGeneration||input.ClockGeneration!=invocation.Subject.ClockGeneration||actualPreparedHistory is not null)throw new InvalidOperationException("FINANCIAL.PREPARATION.CURRENT_STARTED_SCOPE_REQUIRED");
  var container=provider.GetRequiredService<IContainerInstance>();
  if(!ReferenceEquals(provider.GetRequiredService<IEsDailyArchiveImportReader>(),binding.Reader)||!ReferenceEquals(container.Resolve<IEsDailyArchiveImportReader>(),binding.Reader)||!ReferenceEquals(provider.GetRequiredService<IEsDailyDeploymentActivationGate>(),binding.Gate)||!ReferenceEquals(container.Resolve<IEsDailyDeploymentActivationGate>(),binding.Gate))throw new InvalidOperationException("FINANCIAL.PREPARATION.NORMAL_INPUT_OWNER_SPLIT");
  NormalPreparedHistorySetupOwner.Validate(input);lock(financialPreparationGate){if(financialPreparationEntered||preparedDeploymentEntered)throw new InvalidOperationException("FINANCIAL.PREPARATION.ONE_SHOT_IMPORT_REQUIRED");financialPreparationEntered=true;}
  var actual=new NormalPreparedHistorySetupOwner(clock,provider.GetRequiredService<IActorService>(),provider.GetRequiredService<IEventSourceActorDbContext>(),provider.GetRequiredService<IDbContextFactory>(),provider.GetRequiredService<IMarketSessionCalendar>(),binding.Gate,provider.GetRequiredService<IEsDailyDeploymentEffects>(),binding.Reader);
  return actualPreparedHistory=await actual.ImportAndPublishAssignedAsync(input,binding.Sources,owner,token).ConfigureAwait(false);
 }
 public async Task<EsDailyAuthorizedSnapshotProjection?> ExportAssignedSnapshotInputsAsync(string contract,DateOnly date,long knowledgeCutNs,CancellationToken token)
 {
  await RequireActualFinancialFrameWorkAsync(token).ConfigureAwait(false);
  var actual=actualPreparedHistory??throw new InvalidOperationException("FINANCIAL.PREPARATION.ACTUAL_ASSIGNED_IMPORT_REQUIRED");preparedHistoryBinding!.Require(clock,owner);
  if(actors?.IsReady!=true||actual.RunId!=invocation.Subject.RunId||actual.ControlGeneration!=invocation.Subject.ControlGeneration||actual.ActualAssignedDeployment.Request.SessionId.Date!=date||actual.ActualAssignedDeployment.Request.SessionId.Contract!=contract||knowledgeCutNs<=0||knowledgeCutNs>clock.GetTimestamp())throw new InvalidDataException("FINANCIAL.PREPARATION.EXACT_CAUSAL_ASSIGNED_EXPORT_REQUIRED");
  await owner.RunIoAsync(async ct=>{await provider.GetRequiredService<EsDailySnapshotPreparationOwner>().RefreshAsync(contract,date,ct).ConfigureAwait(false);return true;},token).ConfigureAwait(false);
  var mapped=FinancialPreparationClockBoundary.FromOriginal(knowledgeCutNs);if(clock.GetTimestamp()!=knowledgeCutNs)throw new InvalidDataException("FINANCIAL.PREPARATION.CURRENT_ORIGINAL_CUT_REQUIRED");
  LastActualPreparationClockBoundary=mapped;var projection=provider.GetRequiredService<EsDailySnapshotPreparationMemory>().Read(contract,date,mapped.LogicalUtcNanoseconds);
  if(projection is not null&&projection.AvailableNs>mapped.LogicalUtcNanoseconds)throw new InvalidDataException("FINANCIAL.PREPARATION.EXPORT_AFTER_LOGICAL_CUT");return projection;
 }
}
