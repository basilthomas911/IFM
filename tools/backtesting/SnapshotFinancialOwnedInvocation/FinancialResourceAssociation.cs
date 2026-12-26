using TomasAI.IFM.Application.Backtesting.CaseBindings;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
namespace Ifm.SnapshotFinancialOwnedInvocation;
public sealed record FinancialOwnedResourceRecipe(int Version,string Contract,FinancialOwnedSubject Subject,string NamespaceKey,string PostgresDatabase,string RuntimePrincipal,string NatsAccount,string BrokerRoute,string BrokerLedgerDirectory,WorkerPinnedFile OwnedResourceQualification);
public static class FinancialResourceAssociation
{
 public static FinancialOwnedResourceRecipe Require(FinancialOwnedInvocationEnvelope envelope)
 {
  var w=envelope.Worker;var request=WorkerV2Files.ReadJson<RuntimeBindingRequest>(w.RuntimeBindings.Path,1048576);var target=request.Validate();var recipe=WorkerV2Files.ReadJson<FinancialOwnedResourceRecipe>(envelope.FinancialResourceRecipe.Path,1048576);
  if(request.RunId!=envelope.Subject.RunId||request.Generation!=envelope.Subject.ControlGeneration||request.RequestSha256!=w.Subject.SubmittedRequestSha256||target.MutableDirectory!=w.MutableDirectory||recipe.Version!=1||recipe.Contract!="FinancialOwnedResources.v1"||recipe.Subject!=envelope.Subject||recipe.NamespaceKey!=target.NamespaceKey||recipe.PostgresDatabase!=target.PostgresDatabase||recipe.RuntimePrincipal!=target.RuntimePrincipal||recipe.NatsAccount!=target.NatsAccount||recipe.BrokerRoute!="OwnedEmulatorOnly"||Path.GetFullPath(recipe.BrokerLedgerDirectory)!=Path.Combine(target.MutableDirectory,"broker"))throw new InvalidDataException("FINANCIAL.OWNED.EXACT_RESOURCE_SCOPE_REQUIRED");
  WorkerV2Files.Within(w.MutableDirectory,recipe.OwnedResourceQualification.Path);WorkerV2Files.Verify(recipe.OwnedResourceQualification);return recipe;
 }
}
