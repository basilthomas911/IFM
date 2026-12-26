using TomasAI.IFM.Application.Backtesting.CaseControl.WorkerBridge;
using System.Text.Json;
namespace TomasAI.IFM.Application.Backtesting.CaseResources;
public sealed partial class CaseOwnedResourceBackend
{
 readonly object selectionGate=new();readonly Dictionary<(Guid,long,string),CaseBackendResourceSelection?> selections=new();
 internal static void ValidateSelection(CaseBackendResourceSelection value)
 {
  bool? nats=value.ProfileId switch{"SnapshotDecision.Runtime.v1" or "StatefulSnapshotSequence.Runtime.v1" or "SnapshotWorkflowResearchComparison.Runtime.v1"=>false,"ApplicationLifecycle.Runtime.v1" or "FeedIntegration.Runtime.v1" or "NormalAuditComponent.v1" or "NormalPreparedHistoryComponent.v1" or "NormalPresentationComponent.v1"=>true,_=>null};
  if(value.Version!=1||!WorkerBridgeFiles.IsHash(value.ProfileManifestSha256)||nats is null||value.RequiresNats!=nats)throw new InvalidDataException("RESOURCE.PROFILE_SELECTION.INVALID");
 }
 CaseBackendResourceSelection? Selection(CaseResourcePlan plan,Action fence)
 {
  fence();var selected=options.ResourcesForPlan?.Invoke(plan);fence();
  if(options.ResourcesForPlan is not null&&selected is null)throw new InvalidDataException("RESOURCE.PROFILE_SELECTION.NULL");
  if(selected is not null)ValidateSelection(selected);
  var key=(plan.Attempt.RunId,plan.Attempt.Generation,plan.Attempt.SubmittedRequestSha256);
  lock(selectionGate){if(selections.TryGetValue(key,out var prior)){if(prior!=selected)throw new InvalidDataException("RESOURCE.PROFILE_SELECTION.CHANGED");}
   else{if(selections.Count>=1024)throw new InvalidDataException("RESOURCE.PROFILE_SELECTION.CAPACITY");selections.Add(key,selected);}}
  return selected;
 }
 bool RequiresNats(CaseResourcePlan plan)=>Selection(plan,()=>{})?.RequiresNats??true;
 async Task<CaseBackendResourceSelection?> RequireSelectionAsync(CaseResourcePlan plan,CaseResourceClaim claim,string root,Action fence,CancellationToken token,bool create=false)
 {
  var expected=Selection(plan,fence);var path=Path.Combine(root,"resource-selection.json");WorkerBridgeFiles.RequireNoLinks(path);
  if(expected is null){if(File.Exists(path))throw new InvalidDataException("RESOURCE.PROFILE_SELECTION.REQUIRED_FOR_EXISTING_SCOPE");return null;}
  if(create){Access("owned-file",path,"Write",fence);await WorkerBridgeFiles.WriteImmutableAsync(path,new CaseBackendSelectionReceipt(1,claim,expected),token);fence();}
  Access("owned-file",path,"Read",fence);var receipt=await ReadStrictResourceAsync<CaseBackendSelectionReceipt>(path,token);fence();ValidateSelection(receipt.Selection);
  if(receipt.Version!=1||receipt.Selection!=expected||receipt.Claim.RunId!=claim.RunId||receipt.Claim.Generation!=claim.Generation||receipt.Claim.SubmittedRequestSha256!=claim.SubmittedRequestSha256||receipt.Claim.TargetRegistrySha256!=claim.TargetRegistrySha256)throw new InvalidDataException("RESOURCE.PROFILE_SELECTION.SUBJECT_OR_PIN");
  return expected;
 }
 static CaseOwnedNatsIdentity RequireNatsIdentity(CaseResourceBackendReceipt receipt)=>receipt.NatsProcessIdentity??throw new InvalidDataException("RESOURCE.NATS.PROCESS_RECEIPT_REQUIRED");
 internal static bool NonFinancial(CaseBackendResourceSelection? selection)=>selection is not null&&selection.ProfileId!="ApplicationLifecycle.Runtime.v1";
 static async Task<T> ReadStrictResourceAsync<T>(string path,CancellationToken token)
 {
  var bytes=await WorkerBridgeFiles.ReadAsync(path,token);using var doc=JsonDocument.Parse(bytes,new JsonDocumentOptions{MaxDepth=32});
  Check(doc.RootElement);return JsonSerializer.Deserialize<T>(bytes,WorkerBridgeFiles.Json)??throw new InvalidDataException("RESOURCE.PROFILE_SELECTION.NULL");
  static void Check(JsonElement node){if(node.ValueKind==JsonValueKind.Object){var names=new HashSet<string>(StringComparer.Ordinal);foreach(var p in node.EnumerateObject()){if(!names.Add(p.Name))throw new InvalidDataException("RESOURCE.PROFILE_SELECTION.DUPLICATE_PROPERTY");Check(p.Value);}}else if(node.ValueKind==JsonValueKind.Array)foreach(var item in node.EnumerateArray())Check(item);}
 }
 internal static void ValidateNonFinancialProof(CaseNonFinancialEffectProof proof,CaseResourceClaim claim,CaseBackendResourceSelection selection)
 {
  ValidateSelection(selection);
  if(!NonFinancial(selection)||proof.Version!=1||proof.RunId!=claim.RunId||proof.Generation!=claim.Generation||proof.RequestSha256!=claim.SubmittedRequestSha256||proof.TargetRegistrySha256!=claim.TargetRegistrySha256||proof.ProfileManifestSha256!=selection.ProfileManifestSha256
   ||proof.ExecutableFinancialCredentialsBound||proof.FinancialAdapterBound||proof.FinancialEffectAttempts!=0||proof.FinancialMutationsObserved!=0
   ||!WorkerBridgeFiles.IsHash(proof.FinancialStateBeforeSha256)||proof.FinancialStateBeforeSha256!=proof.FinancialStateAfterSha256)throw new InvalidDataException("RESOURCE.RETIRE.NONFINANCIAL_PROOF_INVALID");
 }
}
