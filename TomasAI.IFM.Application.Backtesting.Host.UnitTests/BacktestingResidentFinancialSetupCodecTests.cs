using System.Text.Json;
using System.Text.Json.Nodes;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;

public sealed class BacktestingResidentFinancialSetupCodecTests
{
 static byte[] Fixture()=>File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,"Fixtures","normal-financial-setup.candidate.json"));
 [Fact]
 public void Existing_PascalCase_authoring_reads_as_the_validated_backend_contract()
 {
  var setup=BacktestingResidentHost.ReadSavedFinancialSetup(Fixture());
  Assert.Equal(@"C:\IFM-Fixture\Workspace",setup.Workspace);
  Assert.Equal("not-a-real-credential",setup.ConfigurationTemplates["Nats:Password"]);
 }
 [Fact]
 public void Canonical_camelCase_snapshot_spelling_reads_the_same_financial_settings()
 {
  var original=BacktestingResidentHost.ReadSavedFinancialSetup(Fixture());
  var canonical=JsonSerializer.SerializeToUtf8Bytes(original,EsDailySnapshotJson.CreateOptions());
  var read=BacktestingResidentHost.ReadSavedFinancialSetup(canonical);
  Assert.Equal(original.FinancialSettings,read.FinancialSettings);Assert.Equal(original.FinancialRecipe,read.FinancialRecipe);
  Assert.Equal(original.Workspace,read.Workspace);
 }
 [Fact]
 public void Unknown_backend_setup_properties_are_still_rejected()
 {
  var value=JsonNode.Parse(Fixture())!;value["UnexpectedSetupField"]=true;
  Assert.Throws<JsonException>(()=>BacktestingResidentHost.ReadSavedFinancialSetup(JsonSerializer.SerializeToUtf8Bytes(value)));
 }
 [Fact]
 public void Numeric_enum_does_not_silently_relax_the_snapshot_contract()
 {
  var value=JsonNode.Parse(Fixture())!;value["Deployment"]!["Request"]!["Portfolio"]!["Environment"]=1;
  Assert.Throws<JsonException>(()=>BacktestingResidentHost.ReadSavedFinancialSetup(JsonSerializer.SerializeToUtf8Bytes(value)));
 }
 [Fact]
 public void Known_invalid_financial_values_still_fail_normal_validation()
 {
  var value=JsonNode.Parse(Fixture())!;value["FinancialSettings"]!["InitialCapitalUsd"]=0;
  Assert.Throws<InvalidDataException>(()=>BacktestingResidentHost.ReadSavedFinancialSetup(JsonSerializer.SerializeToUtf8Bytes(value)));
 }
}
