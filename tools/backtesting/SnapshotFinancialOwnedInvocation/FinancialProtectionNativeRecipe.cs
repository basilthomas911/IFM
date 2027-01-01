using TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using System.Security.Cryptography;
using TomasAI.IFM.Application.Backtesting.CaseSupervision;
using System.Text.Json;
namespace Ifm.SnapshotFinancialOwnedInvocation;

/// <summary>Mandatory exit-protection resource, distinct from a full market-feed/indicator startup profile.
/// All coordinates and policies are authored inputs; none is a readiness or financial receipt.</summary>
public sealed record FinancialProtectionNativeRecipe(int Version,string Contract,FinancialOwnedSubject Subject,
 bool ProtectionNativeRequired,bool FullFeedIntegrationRequired,EsDailySessionEntityId SourceSession,
 Guid WorkerGeneration,Guid NativeTradeEpoch,ulong RequiredPrefixRawOrdinal,long RequiredSignalEventNs,
 int MaximumRawFrames,int MaximumJournalFrames,int MaximumCommandsPerFrame,
 WorkerPinnedFile NativeOwnerPackage,WorkerPinnedFile NativeExecutable,WorkerPinnedFile NativeClosure,
 WorkerPinnedFile OriginalRawSource,WorkerPinnedFile RawSourceIndex,WorkerPinnedFile Calibration,
 WorkerPinnedFile ClockAndCausalTape,WorkerPinnedFile OriginalBudget,WorkerPinnedFile ResourceProfile,
 WorkerPinnedFile ProcessLeaseRecipe,WorkerPinnedFile OwnershipQualification,WorkerPinnedFile InitializationPolicy);

public static class FinancialProtectionNativeResources
{
 public static async Task<FinancialProtectionNativeRecipe> RequireAsync(FinancialOwnedInvocationEnvelope envelope,SnapshotRuntimeProfileBinding profile,AttemptSupervisor owner,CancellationToken caller)
 {
  return await owner.RunIoAsync(async token=>
  {
   var pin=envelope.NativeRecipe;if(pin.Bytes is <1 or >1048576)throw new InvalidDataException("FINANCIAL.PROTECTION_NATIVE.RECIPE_BOUND");
   var bytes=WorkerV2Files.Read(pin.Path,1048576);if(bytes.LongLength!=pin.Bytes||WorkerV2Files.Hash(bytes)!=pin.Sha256)throw new InvalidDataException("FINANCIAL.PROTECTION_NATIVE.PIN_CHANGED");
   WorkerV2Files.RejectDuplicateProperties(bytes);var recipe=JsonSerializer.Deserialize<FinancialProtectionNativeRecipe>(bytes,WorkerV2Files.Json)??throw new InvalidDataException("FINANCIAL.PROTECTION_NATIVE.RECIPE_REQUIRED");ValidateIdentity(recipe,envelope,profile);
   foreach(var file in Files(recipe)){if(file.Bytes is <1 or >536870912)throw new InvalidDataException("FINANCIAL.PROTECTION_NATIVE.PIN_BOUND");await VerifyAsync(file,token);}
   return recipe;
  },caller).ConfigureAwait(false);
 }
 static async Task VerifyAsync(WorkerPinnedFile pin,CancellationToken token)
 {
  WorkerV2Files.RequireSafePath(pin.Path);await using var stream=new FileStream(pin.Path,FileMode.Open,FileAccess.Read,FileShare.Read,65536,true);
  if(stream.Length!=pin.Bytes)throw new InvalidDataException("FINANCIAL.PROTECTION_NATIVE.PIN_CHANGED");
  using var hash=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);var buffer=new byte[65536];int count;
  while((count=await stream.ReadAsync(buffer,token).ConfigureAwait(false))!=0)hash.AppendData(buffer,0,count);
  if(Convert.ToHexStringLower(hash.GetHashAndReset())!=pin.Sha256)throw new InvalidDataException("FINANCIAL.PROTECTION_NATIVE.PIN_CHANGED");
 }
 public static void ValidateIdentity(FinancialProtectionNativeRecipe r,FinancialOwnedInvocationEnvelope e,SnapshotRuntimeProfileBinding p)
 {
  if(r.Version!=1||r.Contract!="FinancialProtectionNativeResources.v1"||r.Subject!=e.Subject||!r.ProtectionNativeRequired||r.FullFeedIntegrationRequired||
   p.Manifest.Profile!=TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.EsDailyProfile.ApplicationLifecycle||!p.Capability.AllowFinancialCommit||
   p.Manifest.Recipe.RequiresNativeMarketData||!p.Manifest.Recipe.RequiresPostgres||!p.Manifest.Recipe.RequiresNats||p.Manifest.Recipe.BrokerRoute!="OwnedEmulatorOnly"||
   r.SourceSession.ScopeId!=e.Subject.RunId||r.SourceSession.Contract!=e.Subject.Contract||r.SourceSession.Date==default||r.SourceSession.CommandStream!=e.Subject.SourceSessionId||string.IsNullOrWhiteSpace(r.SourceSession.SourceLineage)||
   r.WorkerGeneration==Guid.Empty||r.WorkerGeneration!=e.Subject.ClockGeneration||r.NativeTradeEpoch==Guid.Empty||r.RequiredPrefixRawOrdinal==0||
   r.RequiredSignalEventNs<=0||r.MaximumRawFrames is <1 or >1000000||r.MaximumJournalFrames is <1 or >1000000||r.MaximumCommandsPerFrame is <1 or >64||
   r.ClockAndCausalTape!=e.ClockAndCausalTape||r.OriginalBudget!=e.Worker.OriginalBudget||r.ResourceProfile!=p.Manifest.Resources)
   throw new InvalidDataException("FINANCIAL.PROTECTION_NATIVE.EXACT_MANDATORY_OWNERSHIP_RECIPE_REQUIRED");
 }
 public static void ValidatePreparedIdentity(FinancialProtectionNativeRecipe recipe,FinancialPreparedOwners prepared)
 {
  if(prepared.Subject!=recipe.Subject||prepared.ActualProducerEpoch!=recipe.NativeTradeEpoch||
   !Path.GetFullPath(prepared.NativeProcess.ExecutablePath).Equals(Path.GetFullPath(recipe.NativeExecutable.Path),StringComparison.OrdinalIgnoreCase)||
   prepared.NativeProcess.ExecutableSha256!=recipe.NativeExecutable.Sha256)
   throw new InvalidDataException("FINANCIAL.PROTECTION_NATIVE.ACTUAL_PREPARED_IDENTITY_MISMATCH");
 }
 public static WorkerPinnedFile[] Files(FinancialProtectionNativeRecipe r)=>[r.NativeOwnerPackage,r.NativeExecutable,r.NativeClosure,
  r.OriginalRawSource,r.RawSourceIndex,r.Calibration,r.ClockAndCausalTape,r.OriginalBudget,r.ResourceProfile,r.ProcessLeaseRecipe,r.OwnershipQualification,r.InitializationPolicy];
}
