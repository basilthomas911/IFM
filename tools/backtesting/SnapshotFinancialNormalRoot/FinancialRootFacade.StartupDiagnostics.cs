using System.Text.Json;
namespace Ifm.SnapshotFinancialNormalRoot;
public sealed partial class FinancialRootFacade
{
 public void RequireActualStartupTransportNotFaulted()=>normalEventTransport?.RequireNoActualTaskFault();
 /// <summary>Read-only postmortem counters, including after cancellation. No owner is constructed or settled.</summary>
 public JsonElement CaptureActualStartupOwnershipDiagnostics()
 {
  var actual=observations.Inspect();object? transport=null,callbacks=null;string? transportFailure=null,callbackFailure=null;
  try{transport=normalEventTransport?.Inspect();}catch(Exception failure){transportFailure=failure.Message.Length>1024?failure.Message[..1024]:failure.Message;}
  try
  {
   if(actors is not null)
   {
    static bool Callback(string name)=>name is "BrokerAccountEvent" or "BrokerAccountCommand" or "BrokerOrderEvent" or "BrokerOrderCommand";
    var runtime=actors.RuntimeContext.CaptureSnapshot();
    callbacks=new
    {
     BusinessBootstrapActive=TomasAI.IFM.Shared.EventModelActor.ActorSystemBootstrap.For(actors).BusinessIsActive,
     Actors=runtime.Actors.Where(a=>Callback(a.ActorId.Name)).Take(4).Select(a=>a with{Mailboxes=a.Mailboxes.Take(16).ToArray()}).ToArray(),
     Workers=runtime.Workers?.Where(w=>w.IsFaulted||w.CurrentMailbox is{} id&&Callback(id.Name)).Take(16)
      .Select(w=>w with{FailureReason=w.FailureReason.Length>1024?w.FailureReason[..1024]:w.FailureReason}).ToArray(),
     Failures=runtime.Failures.Where(f=>Callback(f.ActorId.Name)).Take(16).Select(f=>new{f.FailureId,f.FailedUtc,f.ActorId,f.ThreadId,f.Verb,f.Stage,f.ExceptionType,Error=f.Error.Length>1024?f.Error[..1024]:f.Error,f.Outcome,f.DeliveryOutcome}).ToArray()
    };
   }
  }catch(Exception failure){callbackFailure=failure.Message.Length>1024?failure.Message[..1024]:failure.Message;}
  return JsonSerializer.SerializeToElement(new
  {
   Contract="FinancialActualStartupOwnershipDiagnostics.v1",invocation.Subject.RunId,invocation.Subject.ControlGeneration,
   ClockGeneration=clock.Generation,ActualClockFrame=clock.ReplayFrameId,
   Observations=new{actual.Observations,actual.UnsettledOrders,actual.UnsettledAccounts,actual.Retired},
   AccountBridgeConstructed=accountObservations is not null,AccountBridgeHealthy=accountObservations?.IsHealthy,
   AccountBridgeConfirmedSnapshots=accountObservations?.ConfirmedSnapshots,
   AccountBridgeLastFailure=accountObservations?.LastFailure is{} reason?(reason.Length>1024?reason[..1024]:reason):null,
   ActorsReady=actors?.IsReady,ActualActorCount=actors?.Children.Count,ActualNormalTransport=transport,TransportInspectionFailure=transportFailure,
   BrokerCallbackRuntime=callbacks,CallbackInspectionFailure=callbackFailure,
   SocketFirstReadFault=TomasAI.IFM.Framework.Messaging.NatsJetStream.NatsAuditSocketProfile.FirstReadFault,
   SocketReadFaultObserverFailed=TomasAI.IFM.Framework.Messaging.NatsJetStream.NatsAuditSocketProfile.ReadFaultObserverFailed,
   FinancialAuthorityInferred=false
  });
 }
}
