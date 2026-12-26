using System.Text.Json;
using TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
namespace Ifm.SnapshotFinancialOwnedInvocation;
/// <summary>Holds the actual file pin; canonical policy identity is independently resolved.</summary>
public sealed class FinancialEffectPolicyFileLease:IDisposable
{
 readonly FileStream file;FinancialEffectPolicyFileLease(FileStream file){this.file=file;}
 public static FinancialEffectPolicyFileLease Open(SnapshotRuntimeProfileBinding binding,WorkerPinnedFile pin)
 {if(pin.Bytes is <1 or >1048576)throw new InvalidDataException("FINANCIAL.POLICY.FILE_BOUND");WorkerV2Files.RequireSafePath(pin.Path);var file=new FileStream(pin.Path,FileMode.Open,FileAccess.Read,FileShare.Read);try{WorkerV2Files.Verify(pin);var b=WorkerV2Files.Read(pin.Path,1048576);WorkerV2Files.RejectDuplicateProperties(b);var policy=JsonSerializer.Deserialize<EsDailyEffectPolicy>(b,EsDailySnapshotJson.CreateOptions())??throw new InvalidDataException("FINANCIAL.POLICY.NULL");var t=binding.Manifest.TransportLimits??throw new InvalidDataException("FINANCIAL.POLICY.TRANSPORT_LIMITS_REQUIRED");var capability=SnapshotProfileEffects.Resolve(binding.Manifest.Profile,policy,binding.Manifest.EffectPolicySha256,new(t.MaximumDepth,t.MaximumSnapshotBytes,t.MaximumCollectionCount));if(capability!=binding.Capability)throw new InvalidDataException("FINANCIAL.POLICY.CAPABILITY_CHANGED");return new(file);}catch{file.Dispose();throw;}}
 public void Dispose()=>file.Dispose();
}
