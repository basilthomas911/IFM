using System.Text.Json.Nodes;
using TomasAI.IFM.Application.Backtesting.CaseContracts;
public sealed class ReferenceAcceptanceScopeTests
{
 static JsonObject Fixture()=>JsonNode.Parse(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,"Fixtures","ReferenceManifest.v1.json")))!.AsObject();
 [Fact]public void Preserved_W01_reference_shape_remains_valid()=>CaseContractValidator.Validate(Fixture(),"ReferenceManifest.v1");
 [Fact]public void Source_and_component_reference_has_explicit_nonfinal_scope_and_inventory()
 {
  var value=Fixture();value["sourceIdentity"]!["acceptanceScope"]="SourceAndComponentQualified";value["sourceIdentity"]!["modifications"]!["schemaId"]="Json.ReferenceIdentityInventory.v1";
  CaseContractValidator.Validate(value,"ReferenceManifest.v1");Assert.True(CaseSchemaCatalog.IsOpaque("Json.ReferenceIdentityInventory.v1"));
 }
 [Theory][InlineData("FullyTradingReady")][InlineData("SourceAndComponentQualified")]
 public void Unknown_scope_or_relabelled_W01_inventory_cannot_claim_new_acceptance(string scope)
 {
  var value=Fixture();value["sourceIdentity"]!["acceptanceScope"]=scope;
  Assert.Throws<CaseContractException>(()=>CaseContractValidator.Validate(value,"ReferenceManifest.v1"));
 }
}
