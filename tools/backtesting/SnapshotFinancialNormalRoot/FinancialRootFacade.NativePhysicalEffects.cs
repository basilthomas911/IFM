using Ifm.SnapshotFinancialComposition;
namespace Ifm.SnapshotFinancialNormalRoot;
public sealed partial class FinancialRootFacade
{
 /// <summary>Runs only the actual caller-held native RPC under this source's original lifetime.
 /// This grants no entry permission and does not replace a DB frame or change physical budgets.</summary>
 public async ValueTask<T> RunActualNativeSourceOperationAsync<T>(FinancialNativeSourceOwners actualSource,Func<CancellationToken,Task<T>> actualOperation,CancellationToken token)
 {
  ArgumentNullException.ThrowIfNull(actualOperation);ObjectDisposedException.ThrowIf(disposed,this);
  if(!ReferenceEquals(actualSource,actualNativeSourceOwners))throw new InvalidDataException("FINANCIAL.NATIVE_RPC.ACTUAL_SOURCE_OWNER_REQUIRED");actualSource.RequireActualClock(clock);
  if(TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2.WorkerEpochProtocolScope.Current is not Ifm.SnapshotFinancialOwnedInvocation.IFinancialOwnedWorkerControl protocol)throw new InvalidOperationException("FINANCIAL.NATIVE_RPC.ORIGINAL_CONTROL_REQUIRED");
  if(protocol.RunId!=invocation.Subject.RunId||protocol.Generation!=invocation.Subject.ControlGeneration)throw new InvalidDataException("FINANCIAL.NATIVE_RPC.ORIGINAL_CONTROL_SCOPE_REQUIRED");
  if(!protocol.BusinessAdmissionEstablished){await RequireActualFinancialFrameWorkAsync(token).ConfigureAwait(false);return await owner.RunIoAsync(actualOperation,token).ConfigureAwait(false);}
  protocol.RequireOriginalEnvelope(invocation,profile);
  await protocol.RequireAsync(TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2.WorkerEpochEffect.DispatchEstablished,token).ConfigureAwait(false);owner.Check();owner.CleanupToken.ThrowIfCancellationRequested();
  if(establishedPostgres is null||nativeLifetimeAttachment is not{IsCompletedSuccessfully:true} lifetime||lifetime.Result.ActualExit.IsCompleted||!ReferenceEquals(nativeLifetimeSource,actualSource))throw new InvalidOperationException("FINANCIAL.NATIVE_RPC.ACTUAL_LIVE_REGISTERED_SOURCE_REQUIRED");
  return await establishedPostgres.RunRegisteredWorkAsync(lifetime.Result.Permit,actualOperation,token).ConfigureAwait(false);
 }
}
