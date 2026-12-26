using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using Ifm.SnapshotPreparationController;
public sealed class OriginalMetadataAllocationTests
{
 [Fact]public void Authentic_catalog_product_rows_and_two_metadata_allocations_are_classified_without_financial_exemption()
 {
  var root=new DirectoryInfo(AppContext.BaseDirectory);while(root!=null&&!Directory.Exists(Path.Combine(root.FullName,".artifacts/sp11c/prepb497-retained-readonly-inspection-v1")))root=root.Parent;Assert.NotNull(root);var path=Path.Combine(root.FullName,".artifacts/sp11c/prepb497-retained-readonly-inspection-v1/metadata-rows-readonly-v1.json");var b=File.ReadAllBytes(path);Assert.Equal("25517be41aa5f3185e3c7b644397a1ae46d77aaa32cd3c7ce8df440b8e876d68",Convert.ToHexStringLower(SHA256.HashData(b)));using var doc=JsonDocument.Parse(b);var tables=doc.RootElement.GetProperty("Tables");var run=Guid.NewGuid();
  foreach(var row in tables.GetProperty("EventNames").EnumerateArray())Assert.True(PreparationMetadataPolicy.IsMetadataRow("public.event_name_id",row,run,1));
  foreach(var row in tables.GetProperty("LookupDefinition").EnumerateArray())Assert.True(PreparationMetadataPolicy.IsMetadataRow("reference_configuration.lookup_definition",row,run,1));
  var product=tables.GetProperty("TradeStrategySymbol")[0];Assert.True(PreparationMetadataPolicy.IsMetadataRow("reference.trade_strategy_symbol",product,run,1));
  foreach(var pair in new[]{("symbol",JsonValue.Create("VX")),("exchange",JsonValue.Create("Other")),("family",JsonValue.Create(2)),("id",JsonValue.Create(0))}){var changed=JsonNode.Parse(product.GetRawText())!;changed[pair.Item1]=pair.Item2;Assert.False(PreparationMetadataPolicy.IsMetadataRow("reference.trade_strategy_symbol",JsonSerializer.SerializeToElement(changed),run,1));}
  var name=JsonNode.Parse(tables.GetProperty("EventNames")[7].GetRawText())!;name["eventtypename"]=name["eventtypename"]!.GetValue<string>().Replace("TomasAI.IFM.Domain.Reference.Shared,","Foreign.Assembly,");Assert.False(PreparationMetadataPolicy.IsMetadataRow("public.event_name_id",JsonSerializer.SerializeToElement(name),run,1));
  Assert.True(PreparationMetadataPolicy.IsAllowedSequence("public.reference_tradestrategysymbolid",1,100,1,true));Assert.False(PreparationMetadataPolicy.IsAllowedSequence("public.reference_tradestrategysymbolid",1,100,101,true));Assert.False(PreparationMetadataPolicy.IsAllowedSequence("public.reference_tradestrategysymbolid",1,1,1,true));
  Assert.True(PreparationMetadataPolicy.IsAllowedSequence("reference_configuration.lookup_definition_id_seq",1,1,12,true));Assert.True(PreparationMetadataPolicy.IsAllowedSequence("reference_configuration.lookup_definition_id_seq",1,1,1,false));Assert.False(PreparationMetadataPolicy.IsAllowedSequence("reference_configuration.lookup_definition_id_seq",1,1,13,true));Assert.False(PreparationMetadataPolicy.IsAllowedSequence("reference_configuration.lookup_definition_id_seq",1,2,12,true));
 }
}
