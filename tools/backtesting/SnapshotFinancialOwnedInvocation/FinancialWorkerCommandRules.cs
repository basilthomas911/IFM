using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
namespace Ifm.SnapshotFinancialOwnedInvocation;
internal static class FinancialWorkerCommandRules
{
 internal static void Validate(FinancialOwnedInvocationEnvelope envelope,WorkerV2Command command)
 {
  var w=envelope.Worker;var s=envelope.Subject;
  if(command.Version!=2||command.RunId!=s.RunId||command.Generation!=s.ControlGeneration||command.OperationId==Guid.Empty||command.ControllerId!=w.ControllerId||command.ControllerEpoch!=w.ControllerEpoch||command.SubmittedRequestSha256!=w.Subject.SubmittedRequestSha256||command.ResolvedCaseSha256!=w.Subject.ResolvedCaseSha256||command.CapabilitySha256!=w.Capability.Sha256||!Enum.IsDefined(command.Kind))throw new InvalidDataException("FINANCIAL.CONTROL.COMMAND_SUBJECT");
 }
 internal static bool IsEstablishedExitEffect(WorkerEpochEffect effect,bool bound,bool business)=>bound&&business&&effect is WorkerEpochEffect.ReadSource or WorkerEpochEffect.AdvanceClock or WorkerEpochEffect.DispatchEstablished or WorkerEpochEffect.ReconcileAtCut or WorkerEpochEffect.Shutdown;
}
