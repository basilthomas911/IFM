using Microsoft.Extensions.DependencyInjection;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.EventProjector.Contracts;
using TomasAI.IFM.Application.Storage.EsDailySnapshot;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Command.Actor;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Command.EventProjector;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
namespace Ifm.SnapshotFinancialNormalRoot;
public sealed record FinancialSnapshotAuditEvidence(string ActualProjector,bool Started,bool Stopped,bool ActualWriterJoined,EsDailyAuditSinkStatus Status);
public sealed partial class FinancialRootFacade
{
 FinancialCausalAuditSink? financialAudit;bool auditStarted,auditStopped;
 readonly TaskCompletionSource actualAuditProjectorLifetime=new(TaskCreationOptions.RunContinuationsAsynchronously);
 public async Task StartSnapshotAuditAsync(CancellationToken token)
 {
  await RequireActualEffectAsync(WorkerEpochEffect.Startup,token).ConfigureAwait(false);
  if(auditStarted||financialAudit is not null||actors?.IsReady!=true)throw new InvalidOperationException("FINANCIAL.AUDIT.ACTUAL_ACTORS_AND_ONE_SHOT_START_REQUIRED");
  financialAudit=provider.GetRequiredService<FinancialCausalAuditSink>();
  await owner.RunIoAsync(async ct=>{await provider.GetRequiredService<EsDailySnapshotSchemaDb>().CreateAllAsync();return true;},token).ConfigureAwait(false);
  auditStarted=true;await financialAudit.StartAsync(token).ConfigureAwait(false);
 }
 async Task RegisterIndependentAuditWriterAsync(CancellationToken token)
 {
  if(establishedPostgres is null||financialAudit is null)throw new InvalidOperationException("FINANCIAL.AUDIT.ACTUAL_DATABASE_AND_WRITER_REQUIRED");
  var permit=await establishedPostgres.RegisterOriginalWorkAsync(Guid.NewGuid(),financialAudit.WriterCompletion,WorkerEpochEffect.DispatchEstablished,token).ConfigureAwait(false);
  var (appender,delivery)=FinancialRootAuditContexts.CreateAppender(provider,establishedPostgres,owner,provider.GetRequiredService<TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.EsDailyCanonicalLimits>(),clock);
  financialAudit.BindIndependentAppend((source,ct)=>establishedPostgres.RunRegisteredWorkAsync(permit,async inner=>delivery.ConfirmKnownProjection(source,await appender.TryAppendAsync(source,inner).ConfigureAwait(false)),ct));
 }
 public async Task<FinancialSnapshotAuditEvidence> DrainSnapshotAuditAsync(CancellationToken token)
 {
  await RequireActualEffectAsync(WorkerEpochEffect.ReconcileAtCut,token).ConfigureAwait(false);
  if(!auditStarted||auditStopped||financialAudit is null)throw new InvalidOperationException("FINANCIAL.AUDIT.ACTUAL_STARTED_OWNERS_REQUIRED");
  var status=await financialAudit.DrainCurrentFrameAsync(token).ConfigureAwait(false);return new(typeof(FinancialIndependentAuditDelivery).FullName!,true,false,false,status);
 }
 public async Task<FinancialSnapshotAuditEvidence> StopSnapshotAuditAsync(CancellationToken token)
 {
  await RequireActualEffectAsync(WorkerEpochEffect.Shutdown,token).ConfigureAwait(false);
  if(!auditStarted||financialAudit is null)throw new InvalidOperationException("FINANCIAL.AUDIT.ACTUAL_STARTED_OWNERS_REQUIRED");
  if(!auditStopped)
  {
   await financialAudit.StopAsync(token).ConfigureAwait(false);
   if(!financialAudit.WriterCompletion.IsCompleted)throw new InvalidOperationException("FINANCIAL.AUDIT.ACTUAL_WRITER_UNJOINED");
   await financialAudit.WriterCompletion.ConfigureAwait(false);auditStopped=true;actualAuditProjectorLifetime.TrySetResult();
  }
  return new(typeof(FinancialIndependentAuditDelivery).FullName!,true,auditStopped,financialAudit.WriterCompletion.IsCompletedSuccessfully,financialAudit.Status);
 }
}
