using System.Collections.Immutable;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using Ifm.SnapshotFinancialComposition;
using Ifm.SnapshotFinancialCaseSetup;
using TomasAI.IFM.Application.EventProjector.Contracts;
using TomasAI.IFM.Shared.EventProjector;
using TomasAI.IFM.Shared.EventSourcing;
using Microsoft.Extensions.DependencyInjection;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.EventSourcing;
using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Domain.Reference.ParameterSets.EsDaily;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
namespace Ifm.SnapshotFinancialNormalRoot;
public sealed record FinancialPreparedCaseBinding(FinancialPreparedOwnerBinding Owners,EsDailyAuthorizedSnapshotProjection Configuration);
public sealed record FinancialPreparedOwnerBinding(FinancialCaseActualExecutionInputs Inputs,IEsDailySnapshotProtectionAdmission Protection);
public sealed partial class FinancialRootFacade
{
 EsDailyDeploymentDefinition? actualPreparedConfigurationDeployment;
 bool preparedDeploymentEntered;
 EsDailyDeploymentDefinition RequireActualConfigurationDeployment()=>actualPreparedConfigurationDeployment??actualPreparedHistory?.ActualAssignedDeployment??throw new InvalidOperationException("FINANCIAL.SETUP.ACTUAL_ASSIGNED_PREPARATION_REQUIRED");
 public async Task<EsDailyDeploymentDefinition> ImportPreparedDeploymentAsync(BeginEsDailyDeploymentCommand authored,TimeSpan maximumWait,CancellationToken token)
 {
  ArgumentNullException.ThrowIfNull(authored);var encoded=MessagePack.MessagePackSerializer.Serialize(authored);if(encoded.Length>4194304)throw new InvalidDataException("FINANCIAL.PREPARED_DEPLOYMENT.INPUT_BYTE_BOUND");var input=MessagePack.MessagePackSerializer.Deserialize<BeginEsDailyDeploymentCommand>(encoded);
  await RequireActualFinancialFrameWorkAsync(token).ConfigureAwait(false);
  if(maximumWait<=TimeSpan.Zero||maximumWait>TimeSpan.FromSeconds(30)||startup is not{IsCompletedSuccessfully:true}||actors?.IsReady!=true||input.Request.PreparedConfiguration is null||input.Request.SessionId.ScopeId!=invocation.Subject.RunId||input.Request.SessionId.Contract!=invocation.Subject.Contract)
   throw new InvalidOperationException("FINANCIAL.PREPARED_DEPLOYMENT.CURRENT_STARTED_INPUT_REQUIRED");
  provider.GetRequiredService<IEsDailyPreparedDeploymentScope>().RequireCurrent(input.Request);
  lock(financialPreparationGate){if(preparedDeploymentEntered||financialPreparationEntered||actualPreparedHistory is not null)throw new InvalidOperationException("FINANCIAL.PREPARED_DEPLOYMENT.ONE_SHOT_REQUIRED");preparedDeploymentEntered=true;}
  MessageOrigins.ForPublication(input,clock);
  using var deadline=new CancellationTokenSource(maximumWait,owner.PhysicalTime);using var stop=CancellationTokenSource.CreateLinkedTokenSource(token,deadline.Token);
  var accepted=await owner.RunIoAsync(async ct=>await provider.GetRequiredService<IActorService>().RequestAsync<BeginEsDailyDeploymentCommand,EsDailyDeploymentId>(input,ct),stop.Token).ConfigureAwait(false);
  if(!accepted.Success)throw new InvalidOperationException("FINANCIAL.PREPARED_DEPLOYMENT.REJECTED:"+accepted.ErrorMessage);
  var store=new EsDailyDeploymentStore(provider.GetRequiredService<IEventSourceActorDbContext>(),provider.GetRequiredService<IDbContextFactory>());
  while(true)
  {
   await RequireActualFinancialFrameWorkAsync(stop.Token).ConfigureAwait(false);provider.GetRequiredService<IEsDailyPreparedDeploymentScope>().RequireCurrent(input.Request);
   await RequireNoPreparedDeploymentFailureAsync(input.EntityId,stop.Token).ConfigureAwait(false);
   var actual=await owner.RunIoAsync(ct=>store.ReadAsync(input.EntityId,ct),stop.Token).ConfigureAwait(false);
   if(actual is not null&&EsDailyDeploymentCommands.Hash(actual.Request)!=EsDailyDeploymentCommands.Hash(input.Request))throw new InvalidDataException("FINANCIAL.PREPARED_DEPLOYMENT.ORIGINAL_REQUEST_CHANGED");
   if(actual?.Receipt.Phase==EsDailyDeploymentPhase.Activated||actual?.Receipt.Guard is not null||actual?.Receipt.Activation is not null)throw new InvalidDataException("FINANCIAL.PREPARED_DEPLOYMENT.UNEXPECTED_HISTORY_OR_ACTIVATION");
   if(actual is{Receipt.Phase:EsDailyDeploymentPhase.Assigned,Receipt.Portfolio:not null,Receipt.AssignmentRevision:>0,Receipt.MarketPermissionVersion:1})return actualPreparedConfigurationDeployment=actual;
   await Task.Delay(TimeSpan.FromMilliseconds(50),owner.PhysicalTime,stop.Token).ConfigureAwait(false);
  }
 }
 async Task RequireNoPreparedDeploymentFailureAsync(EsDailyDeploymentId id,CancellationToken token)
 {
  var projector=injector.GetInstance<IEventProjector<EsDailyDeploymentCommandActor>>();var source=provider.GetRequiredService<IEventSourceActorDbContext>();
  foreach(var status in new[]{EventProjectorOperationalStatus.Failed,EventProjectorOperationalStatus.Blocked})
  {
   long cursor=0;while(true)
   {
    var rows=await projector.GetOperationalStatesAsync(status,cursor,128,token).ConfigureAwait(false);
    foreach(var row in rows){var original=await source.GetEventLogByEventIdAsync(row.EventId,token).ConfigureAwait(false);if(original?.ToDomainEvent() is EsDailyDeploymentStateSnapshottedEvent fact&&fact.EntityId==id)throw new InvalidOperationException("FINANCIAL.PREPARED_DEPLOYMENT.ORIGINAL_PROJECTOR_FAILURE:"+System.Text.Json.JsonSerializer.Serialize(row));}
    if(rows.Count<128)break;cursor=rows[^1].EventId;
   }
  }
 }
 public async Task<FinancialPreparedCaseBinding> BindPreparedFinancialCaseAsync(BeginEsDailyDeploymentCommand deployment,FinancialCaseExecutionIntent intent,FinancialNativeSourceOwners source,DateTime openUtc,DateTime flattenUtc,ImmutableArray<EsDailyStrategySnapshot> snapshots,EsDailyBoundFundingRecipe funding,TimeSpan maximumWait,CancellationToken token)
 {
  if(maximumWait<=TimeSpan.Zero||maximumWait>TimeSpan.FromSeconds(30))throw new ArgumentOutOfRangeException(nameof(maximumWait));
  using var attempt=new CancellationTokenSource(maximumWait,owner.PhysicalTime);using var linked=CancellationTokenSource.CreateLinkedTokenSource(token,attempt.Token);
  var bound=await BindPreparedFinancialOwnersAsync(deployment,intent,source,openUtc,flattenUtc,maximumWait,linked.Token).ConfigureAwait(false);
  var configuration=await ExportPreparedSnapshotInputsAsync(snapshots,funding,clock.GetTimestamp(),linked.Token).ConfigureAwait(false);
  return new(bound,configuration);
 }
 public async Task<FinancialPreparedOwnerBinding> BindPreparedFinancialOwnersAsync(BeginEsDailyDeploymentCommand deployment,FinancialCaseExecutionIntent intent,FinancialNativeSourceOwners source,DateTime openUtc,DateTime flattenUtc,TimeSpan maximumWait,CancellationToken token)
 {
  if(maximumWait<=TimeSpan.Zero||maximumWait>TimeSpan.FromSeconds(30))throw new ArgumentOutOfRangeException(nameof(maximumWait));
  using var attempt=new CancellationTokenSource(maximumWait,owner.PhysicalTime);using var linked=CancellationTokenSource.CreateLinkedTokenSource(token,attempt.Token);token=linked.Token;
  await ImportPreparedDeploymentAsync(deployment,maximumWait,token).ConfigureAwait(false);
  await PublishActualPreparedFillAtrAsync(maximumWait,token).ConfigureAwait(false);
  await ImportPreparedCaseFinancialSetupAsync([],null,null,token).ConfigureAwait(false);
  var actual=await ReadActualCaseExecutionInputsAsync(intent,token).ConfigureAwait(false);
  BindExecutionPlan(actual.DetachedPlan);
  await InitializePaperAndMonitorAsync(actual.ActualAssignedBundle,deployment.Request.SessionId,openUtc,flattenUtc,source,token).ConfigureAwait(false);
  var protection=await RequireActualProtectionAdmissionAsync(source,token).ConfigureAwait(false);
  return new(actual,protection);
 }
}
