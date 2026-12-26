using Ifm.SnapshotNormalQualification;
using System.Text.Json.Nodes;
using TomasAI.IFM.Application.Backtesting.CaseControl;
using TomasAI.IFM.Application.Backtesting.CaseControl.WorkerBridge;
using TomasAI.IFM.Application.Backtesting.CaseResources;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
namespace Ifm.SnapshotPresentationStreamOwner;
public sealed partial class PresentationW04Resources
{
 public CaseResourcePlan AdoptExisting(ControlAttemptAddress at)
 {
  if(plans.TryGetValue((at.RunId,at.Generation),out var known))return known with{Attempt=at};
  var plan=BuildPlan(at);var target=plan.Validate();
  var directory=Path.Combine(claims,"owned-backends",target.NamespaceKey);
  var receipt=WorkerV2Files.ReadJson<CaseResourceBackendReceipt>(Path.Combine(directory,"backend-prepared.receipt.json"),1048576);
  var selection=WorkerV2Files.ReadJson<CaseBackendSelectionReceipt>(Path.Combine(directory,"resource-selection.json"),1048576);
  var claim=receipt.Claim;
  if(claim.RunId!=at.RunId||claim.Generation!=at.Generation||claim.SubmittedRequestSha256!=at.SubmittedRequestSha256||claim.ResolvedCaseSha256!=at.ResolvedCaseSha256||claim.TargetRegistrySha256!=plan.TargetRegistrySha256||claim.InfrastructureInstance!=Text("InfrastructureInstance")||claim.NamespaceKey!=target.NamespaceKey||claim.PostgresDatabase!=target.PostgresDatabase||claim.RuntimePrincipal!=target.RuntimePrincipal||claim.NatsAccount!=target.NatsAccount||claim.MutableDirectory!=target.MutableDirectory||receipt.PostgresSystemIdentifier!=Text("PostgresSystemIdentifier")||selection.Selection!=new CaseBackendResourceSelection(1,NormalAuditComponentProfile.ProfileId,component.Binding.ManifestSha256,true)||selection.Claim!=claim)throw new InvalidDataException("NORMAL.OWNER.EXISTING_SCOPE_NOT_OWNED");
  if(!plans.TryAdd((at.RunId,at.Generation),plan)||!receipts.TryAdd((at.RunId,at.Generation),receipt))throw new InvalidDataException("NORMAL.OWNER.DUPLICATE_ADOPTION");AddSession(plan);return plan;
 }
}
