using System.Security.Cryptography;
using System.Text;
using Ifm.SnapshotFinancialComposition;
using Ifm.SnapshotFinancialPostgres;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
namespace Ifm.SnapshotFinancialNormalRoot;
public sealed partial class FinancialRootFacade
{
 Task? establishedServiceRegistration;FinancialPostgresWorkPermit? establishedAggregatePermit;
 /// <summary>Registers only the actual started normal actor, broker and monitor lifetimes plus the
 /// authenticated native OS-exit task. No caller-supplied task, synthetic Ready or entry grant.</summary>
 public async Task RegisterActualEstablishedServiceLifetimesAsync(FinancialNativeSourceOwners source,CancellationToken token)
 {
  await RequireActualEffectAsync(WorkerEpochEffect.DispatchEstablished,token).ConfigureAwait(false);
  if(!ReferenceEquals(nativeLifetimeSource,source)||nativeLifetimeAttachment is not{IsCompletedSuccessfully:true} attached||attached.Result.ActualExit.IsCompleted||establishedPostgres is null||paper?.Ready!=true||!monitorStarted||actors?.IsReady!=true||orderObservations is null||accountObservations?.IsHealthy!=true||!auditStarted||financialAudit is null)
   throw new InvalidOperationException("FINANCIAL.ROOT.ACTUAL_STARTED_LIFETIMES_REQUIRED");
  lock(nativeLifetimeGate)
  {
   if(establishedServiceRegistration is not null)throw new InvalidOperationException("FINANCIAL.ROOT.ESTABLISHED_SERVICE_REGISTRATION_ONE_SHOT");
   establishedServiceRegistration=RegisterActualServicesCoreAsync(attached.Result,token);
  }
  await establishedServiceRegistration.ConfigureAwait(false);
 }
 async Task RegisterActualServicesCoreAsync(FinancialNativeEstablishedLifetime native,CancellationToken token)
 {
  Guid Id(string role)=>new(SHA256.HashData(Encoding.UTF8.GetBytes($"FinancialStartedOwners.v1/{invocation.Subject.RunId:N}/{invocation.Subject.ControlGeneration}/{invocation.Subject.ClockGeneration:N}/{role}")).AsSpan(0,16));
  await establishedPostgres!.RegisterOriginalWorkAsync(Id("normal-actors"),actorLifetime.Task,WorkerEpochEffect.DispatchEstablished,token).ConfigureAwait(false);
  await establishedPostgres.RegisterOriginalWorkAsync(Id("broker-observations"),brokerLifetime.Task,WorkerEpochEffect.DispatchEstablished,token).ConfigureAwait(false);
  await establishedPostgres.RegisterOriginalWorkAsync(Id("paper-monitor"),monitorLifetime.Task,WorkerEpochEffect.AdvanceClock,token).ConfigureAwait(false);
  await RegisterIndependentAuditWriterAsync(token).ConfigureAwait(false);
  var actualAggregate=Task.WhenAll(native.ActualExit,actorLifetime.Task,brokerLifetime.Task,monitorLifetime.Task,actualAuditProjectorLifetime.Task,financialAudit!.WriterCompletion);
  establishedAggregatePermit=await establishedPostgres.RegisterOriginalWorkAsync(Id("actual-established-root"),actualAggregate,WorkerEpochEffect.DispatchEstablished,token).ConfigureAwait(false);
 }
}
