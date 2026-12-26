using System.Text.Json;
using Ifm.SnapshotControllerProbe;
using TomasAI.IFM.Application.Backtesting.CaseResources;
namespace Ifm.SnapshotPresentationStreamOwner;
public static class PresentationObservedDatabaseIdentity
{
 public static void Require(PrivateSnapshotObservationResult actual,CaseResourceClaim original)
 {
  var marker=JsonSerializer.Serialize(new{Instance=original.InfrastructureInstance,RunId=original.RunId,Generation=original.Generation,TargetSha256=original.TargetRegistrySha256});
  if(actual.Database!=original.PostgresDatabase||actual.DatabaseOwner!=original.RuntimePrincipal||actual.OwnershipMarker!=marker||!actual.ReadOnly||actual.Isolation!="RepeatableRead")throw new InvalidDataException("PRESENTATION.OBSERVER.ACTUAL_DATABASE_OWNER_MARKER_OR_READONLY_MISMATCH");
 }
}
