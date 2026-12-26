using System.Text.Json;
namespace Ifm.SnapshotFinancialNormalRoot;
public sealed partial class FinancialRootFacade
{
 public JsonElement ReadActualPretradeCleanupOwnership()=>JsonSerializer.SerializeToElement(new{
  Subject=invocation.Subject,RootDisposed=disposed,ActualPretradeRetired=actualPretradeRetired,
  ActorStartupPresent=startup is not null,ActorSupervisorReady=actors?.IsReady,
  ActorLifetimeCompleted=actorLifetime.Task.IsCompletedSuccessfully,MonitorStarted=monitorStarted,
  MonitorLifetimeCompleted=monitorLifetime.Task.IsCompletedSuccessfully,
  OrderObservationOwnerPresent=orderObservations is not null,AccountObservationOwnerPresent=accountObservations is not null,
  BrokerLifetimeCompleted=brokerLifetime.Task.IsCompletedSuccessfully,AuditStarted=auditStarted,AuditStopped=auditStopped,
  AuditWriterCompleted=financialAudit?.WriterCompletion.IsCompletedSuccessfully,
  ActualNormalTransport=normalEventTransport?.Inspect(),Callbacks=observations.Inspect()});
}
