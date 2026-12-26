using Ifm.SnapshotNormalQualification;
using TomasAI.IFM.Application.Backtesting.CaseResources;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
namespace Ifm.FinancialPretradeInfrastructure;
/// <summary>Backend-owned launch provenance, not a claim that an optional helper remains live.</summary>
public static class FinancialPretradeHelperObservation
{
 public static void Validate(CaseOwnedProcessIdentity identity,IReadOnlyList<WorkerPinnedFile> declared)
 {
  if(identity.ProcessId<1||identity.StartedUtcTicks<1||identity.RequiredAlive)throw new InvalidDataException("NORMAL.OWNER.HELPER_LAUNCH_IDENTITY");
  var pin=declared.SingleOrDefault(p=>Path.GetFullPath(p.Path)==Path.GetFullPath(identity.ExecutablePath))??throw new InvalidDataException("NORMAL.OWNER.UNDECLARED_HELPER");
  WorkerV2Files.Verify(pin);if(pin.Sha256!=identity.ExecutableSha256)throw new InvalidDataException("NORMAL.OWNER.HELPER_IMAGE_CHANGED");
 }
}
