using System.Security.Cryptography;
using System.Text.Json;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
namespace TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
public sealed record SnapshotRunProfileRegistration(int Version,Guid RunId,long Generation,string SubmittedRequestSha256,EsDailyProfile Profile,WorkerPinnedFile ProfileManifest,WorkerPinnedFile EffectPolicy);
/// <summary>Controller-owned frozen registration, retained unchanged for provisioning/authentication/retirement.</summary>
public sealed class SnapshotRunProfileOwner:IDisposable
{
 readonly List<FileStream> held=[];bool disposed;public SnapshotRunProfileRegistration Registration{get;}public SnapshotRuntimeProfileBinding Binding{get;}
 public SnapshotRunProfileOwner(WorkerPinnedFile registration,EsDailyCanonicalLimits limits)
 {
  try{Hold(registration);Registration=WorkerV2Files.ReadJson<SnapshotRunProfileRegistration>(registration.Path,65536);if(Registration.Version!=1||Registration.RunId==Guid.Empty||Registration.Generation<=0||Registration.SubmittedRequestSha256.Length!=64||!Registration.SubmittedRequestSha256.All(char.IsAsciiHexDigitLower))throw new InvalidDataException("SNAPSHOT.RUN_PROFILE.IDENTITY");
   Hold(Registration.ProfileManifest);Hold(Registration.EffectPolicy);var policy=JsonSerializer.Deserialize<EsDailyEffectPolicy>(WorkerV2Files.Read(Registration.EffectPolicy.Path),EsDailySnapshotJson.CreateOptions())??throw new InvalidDataException("SNAPSHOT.RUN_PROFILE.POLICY_NULL");Binding=SnapshotRuntimeProfiles.Resolve(Registration.ProfileManifest,Registration.Profile,policy,limits);Hold(Binding.Manifest.Resources);
  }catch{Dispose();throw;}
 }
 void Hold(WorkerPinnedFile pin){if(pin.Bytes is <1 or >1048576)throw new InvalidDataException("SNAPSHOT.RUN_PROFILE.PIN_BOUND");WorkerV2Files.RequireSafePath(pin.Path);var lease=new FileStream(pin.Path,FileMode.Open,FileAccess.Read,FileShare.Read);try{if(lease.Length!=pin.Bytes||Convert.ToHexStringLower(SHA256.HashData(lease))!=pin.Sha256)throw new InvalidDataException("SNAPSHOT.RUN_PROFILE.PIN_CHANGED");held.Add(lease);}catch{lease.Dispose();throw;}}
 public SnapshotRuntimeProfileBinding Require(Guid run,long generation,string submittedRequestHash){ObjectDisposedException.ThrowIf(disposed,this);if(run!=Registration.RunId||generation!=Registration.Generation||submittedRequestHash!=Registration.SubmittedRequestSha256)throw new InvalidDataException("SNAPSHOT.RUN_PROFILE.ATTEMPT_MISMATCH");return Binding;}
 public void Dispose(){if(disposed)return;disposed=true;foreach(var file in held)file.Dispose();held.Clear();}
}
