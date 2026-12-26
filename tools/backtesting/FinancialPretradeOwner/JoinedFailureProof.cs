using System.Text.Json;
using Ifm.SnapshotFinancialOwnedInvocation;
using TomasAI.IFM.Application.Backtesting.CaseControl;
using TomasAI.IFM.Application.Backtesting.CaseSupervision;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
namespace Ifm.FinancialPretradeOwner;
public static class JoinedFailureProof
{
 public static void Require(JsonElement x,FinancialOwnedSubject subject,ControlAttemptAddress at,Guid token,WorkerProcessIdentity child)
 {
  bool B(JsonElement e,string n)=>e.GetProperty(n).GetBoolean();bool TrueWhen(JsonElement e,string when,string then)=>!B(e,when)||B(e,then);
  if(x.GetProperty("Version").GetInt32()!=1||x.GetProperty("Contract").GetString()!="FinancialPretradeFailureCleanup.v1"||x.GetProperty("Subject").Deserialize<FinancialOwnedSubject>(WorkerV2Files.Json)!=subject||subject.RunId!=at.RunId||subject.ControlGeneration!=at.Generation||x.GetProperty("WorkerToken").GetGuid()!=token||x.GetProperty("ActualChild").Deserialize<WorkerProcessIdentity>(WorkerV2Files.Json)!=child||!B(x,"NativeProcessAbsent")||!B(x,"NativeReleased")||!B(x,"PhysicalReleased"))throw new InvalidDataException("PRETRADE.FAILURE.CURRENT_ORIGINAL_JOINED_OWNERS_REQUIRED");
  if(x.GetProperty("ActualNative").ValueKind!=JsonValueKind.Null&&WorkerV2Files.IsAlive(x.GetProperty("ActualNative").Deserialize<WorkerProcessIdentity>(WorkerV2Files.Json)!))throw new InvalidDataException("PRETRADE.FAILURE.NATIVE_STILL_ALIVE");
  var s=x.GetProperty("Supervision").Deserialize<SupervisionSnapshot>(WorkerV2Files.Json)!;if(s.Identity.RunId!=at.RunId||s.Identity.Generation!=at.Generation||s.Identity.StartOperationId!=at.EffectOperationId||s.Identity.SubmittedRequestSha256!=at.SubmittedRequestSha256||s.UnjoinedEffects!=0||s.OwnedExpectedWaits!=0||s.UntrackedPhysicalEffects)throw new InvalidDataException("PRETRADE.FAILURE.UNJOINED_PHYSICAL_OWNERS");
  var work=x.GetProperty("CausalWork");if(work.GetProperty("PendingReceipts").GetInt64()!=0||work.GetProperty("CurrentPendingCausalWork").GetInt64()!=0)throw new InvalidDataException("PRETRADE.FAILURE.UNJOINED_CAUSAL_OWNERS");
  var root=x.GetProperty("ActualRoot");if(root.GetProperty("Subject").Deserialize<FinancialOwnedSubject>(WorkerV2Files.Json)!=subject||!B(root,"RootDisposed")||!TrueWhen(root,"ActorStartupPresent","ActorLifetimeCompleted")||!TrueWhen(root,"MonitorStarted","MonitorLifetimeCompleted")||!TrueWhen(root,"AuditStarted","AuditStopped")||(B(root,"AuditStarted")&&!B(root,"AuditWriterCompleted"))||B(root,"OrderObservationOwnerPresent")||B(root,"AccountObservationOwnerPresent"))throw new InvalidDataException("PRETRADE.FAILURE.UNJOINED_ROOT_OWNERS");
  var transport=root.GetProperty("ActualNormalTransport");if(transport.ValueKind!=JsonValueKind.Null&&(B(transport,"Running")||B(transport,"Started")&&!B(transport,"Joined")))throw new InvalidDataException("PRETRADE.FAILURE.UNJOINED_NORMAL_TRANSPORT");var callbacks=root.GetProperty("Callbacks");if(callbacks.GetProperty("UnsettledOrders").GetInt64()!=0||callbacks.GetProperty("UnsettledAccounts").GetInt64()!=0)throw new InvalidDataException("PRETRADE.FAILURE.UNJOINED_CALLBACKS");
  if(x.GetProperty("ActualFinancialReadback").GetProperty("Contract").GetString()!="FinancialPartialStartupCleanup.v1")throw new InvalidDataException("PRETRADE.FAILURE.ORIGINAL_PARTIAL_READBACK_REQUIRED");
 }
}
