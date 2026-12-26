using System.Text.Json.Nodes;
using TomasAI.IFM.Application.Backtesting.CaseContracts;
public class HarnessProfileTests
{
 static JsonObject Read(string name)=>JsonNode.Parse(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,"Fixtures",name+".json")))!.AsObject();
 [Theory][InlineData("ordering","Json.ReplayOrderingProfile.v1")][InlineData("equivalence","Json.BusinessEquivalenceProfile.v1")][InlineData("supervisionPlan","Json.CaseSupervisionPlan.v1")]
 public void Optional_profiles_have_exact_known_byte_codecs(string name,string codec)
 {var descriptor=Read("HarnessProfiles.v1")["ordering"]!.DeepClone();descriptor["schemaId"]=codec;Assert.True(CaseSchemaCatalog.IsOpaque(codec));var root=Read("ApplicationBacktestCase.v1");root["harnessProfiles"]=new JsonObject{[name]=descriptor};Assert.NotNull(CaseContractValidator.Validate(root));}
 [Theory][InlineData("empty")][InlineData("unknown")][InlineData("codec")][InlineData("version")][InlineData("selfReady")]
 public void Profile_extensions_cannot_supply_unbounded_or_self_qualifying_shapes(string mode)
 {var root=Read("ApplicationBacktestCase.v1");var profile=Read("HarnessProfiles.v1");switch(mode){case "empty":profile.Clear();break;case "unknown":profile["futureCapability"]=profile["ordering"]!.DeepClone();break;case "codec":profile["ordering"]!["schemaId"]="Json.NormalFinancialRecipe.v1";break;case "version":profile["ordering"]!["schemaVersion"]=2;break;case "selfReady":profile["Complete"]=true;break;}root["harnessProfiles"]=profile;Assert.Throws<CaseContractException>(()=>CaseContractValidator.Validate(root));}
}
