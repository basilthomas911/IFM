using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using Ifm.SnapshotFinancialComposition;
using Ifm.SnapshotFinancialOwnedInvocation;
using Ifm.SnapshotFinancialPostgres;
using TomasAI.IFM.Application.Backtesting.CaseBindings;
using TomasAI.IFM.Application.Backtesting.CaseSupervision;
using TomasAI.IFM.Application.Backtesting.Control;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
using TomasAI.IFM.Application.HostLifecycle.StackOwnership;
namespace Ifm.SnapshotFinancialNormalRoot;

/// <summary>Retained OS-exit task for the actual already-owned native child. It neither starts/stops a
/// process nor proves native health, source readiness, financial success or reconciliation.</summary>
public sealed class FinancialNativeEstablishedLifetime:IAsyncDisposable
{
 readonly Process handle;readonly FileStream image;readonly TaskCompletionSource admitted=new(TaskCreationOptions.RunContinuationsAsynchronously);
 readonly Task<int> exited;bool disposed;
 public StackProcessIdentity Identity{get;}
 public Task<int> ActualExit=>exited;
 internal FinancialPostgresWorkPermit Permit{get;private set;}=default!;
 FinancialNativeEstablishedLifetime(Process handle,FileStream image,StackProcessIdentity identity)
 {this.handle=handle;this.image=image;Identity=identity;exited=WaitActualExitAsync();}
 async Task<int> WaitActualExitAsync(){await admitted.Task.ConfigureAwait(false);await handle.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false);return handle.ExitCode;}
 internal static void RequireIdentity(StackProcessIdentity expected,StackProcessIdentity observed,string selectedPath)
 {
  if(expected.ProcessId<=0||expected.StartedUtcTicks<=0||observed.ProcessId!=expected.ProcessId||observed.StartedUtcTicks!=expected.StartedUtcTicks||!Path.IsPathFullyQualified(selectedPath)||!string.Equals(Path.GetFullPath(expected.ExecutablePath),Path.GetFullPath(selectedPath),StringComparison.OrdinalIgnoreCase)||!string.Equals(Path.GetFullPath(observed.ExecutablePath),Path.GetFullPath(selectedPath),StringComparison.OrdinalIgnoreCase))
   throw new InvalidDataException("FINANCIAL.NATIVE.ACTUAL_RETAINED_PROCESS_IDENTITY_REQUIRED");
 }
 internal static async Task<FinancialNativeEstablishedLifetime> AttachAsync(BacktestingFileReplayProcess actual,
  FinancialNativeSourceOwners source,FinancialProtectionNativeRecipe selected,AttemptSupervisor originalOwner,
  FinancialEstablishedPostgres postgres,RuntimeBindingRequest resources,CancellationToken token)
 {
  ArgumentNullException.ThrowIfNull(actual);ArgumentNullException.ThrowIfNull(source);postgres.RequireOwnerBinding(originalOwner,resources);
  source.RequireActualNativeOwner(actual);var binding=source.SourceBinding;
  if(selected.Subject.RunId!=resources.RunId||selected.Subject.ControlGeneration!=resources.Generation||binding.RunId!=resources.RunId||binding.ControlGeneration!=resources.Generation||binding.WorkerGeneration!=selected.WorkerGeneration||binding.NativeTradeEpoch!=selected.NativeTradeEpoch||binding.Session!=selected.SourceSession||actual.Generation!=binding.WorkerGeneration||actual.SessionEpoch!=binding.NativeTradeEpoch||!actual.IsProcessRunning)
   throw new InvalidDataException("FINANCIAL.NATIVE.EXACT_ORIGINAL_SOURCE_PROCESS_REQUIRED");
  WorkerV2Files.RequireSafePath(selected.NativeExecutable.Path);
  Process? held=null;FileStream? image=null;FinancialNativeEstablishedLifetime? attached=null;
  try
  {
   held=Process.GetProcessById(actual.ProcessIdentity.ProcessId);_=held.SafeHandle;RequireIdentity(actual.ProcessIdentity,StackProcessIdentity.Capture(held),selected.NativeExecutable.Path);
   image=new FileStream(selected.NativeExecutable.Path,FileMode.Open,FileAccess.Read,FileShare.Read,65536,true);
   if(image.Length!=selected.NativeExecutable.Bytes)throw new InvalidDataException("FINANCIAL.NATIVE.IMAGE_LENGTH_CHANGED");
   var digest=await originalOwner.RunIoAsync(async ct=>{using var sha=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);var bytes=new byte[65536];int n;while((n=await image.ReadAsync(bytes,ct).ConfigureAwait(false))!=0)sha.AppendData(bytes,0,n);return Convert.ToHexStringLower(sha.GetHashAndReset());},token).ConfigureAwait(false);
   if(digest!=selected.NativeExecutable.Sha256||held.HasExited||!actual.IsProcessRunning)throw new InvalidDataException("FINANCIAL.NATIVE.IMAGE_OR_PROCESS_CHANGED");
   RequireIdentity(actual.ProcessIdentity,StackProcessIdentity.Capture(held),selected.NativeExecutable.Path);
   attached=new(held,image,actual.ProcessIdentity);held=null;image=null;
   var id=new Guid(SHA256.HashData(Encoding.UTF8.GetBytes($"FinancialNativeExit.v1/{resources.RunId:N}/{resources.Generation}/{attached.Identity.ProcessId}/{attached.Identity.StartedUtcTicks}/{binding.NativeTradeEpoch:N}")).AsSpan(0,16));
   // Registration reserves the SAME deferred OS task before WaitForExit can begin. No dummy lifetime replaces it.
   attached.Permit=await postgres.RegisterOriginalWorkAsync(id,attached.exited,WorkerEpochEffect.ReadSource,token).ConfigureAwait(false);
   attached.admitted.SetResult();return attached;
  }
  catch{if(attached is not null){attached.admitted.TrySetCanceled();attached.image.Dispose();attached.handle.Dispose();}image?.Dispose();held?.Dispose();throw;}
 }
 public ValueTask DisposeAsync()
 {
  if(disposed)return ValueTask.CompletedTask;
  if(!exited.IsCompleted||!exited.IsCompletedSuccessfully||!handle.HasExited)throw new InvalidOperationException("FINANCIAL.NATIVE.ACTUAL_EXIT_NOT_JOINED_RESOURCES_RETAINED");
  image.Dispose();handle.Dispose();disposed=true;return ValueTask.CompletedTask;
 }
}
