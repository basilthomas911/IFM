using System.Text.Json;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Composition;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.RiskManagement;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.RiskManager.Model;
public class LifecycleFundingTests
{
 const string Repo=@"C:\Users\basil\.codex\worktrees\ifm-snapshot-sp02\ifm";
 [Theory][InlineData(50000,0)][InlineData(51000.99,0)][InlineData(51001,1)][InlineData(100000,1)]
 public void Actual_risk_sizing_enforces_new_funding_boundary_without_reserve_waivers(decimal cash,int expected)
 {
  var c=JsonSerializer.Deserialize<EsDailySnapshotCase>(File.ReadAllBytes(Path.Combine(Repo,".artifacts/sp12/lifecycle-fixtures/morning-bull-profit-v4/case.json")),EsDailySnapshotJson.CreateOptions())!;var s=c.Snapshots[0];
  var policyNode=(EsDailyCanonicalValue.Map)s.Extensions["ES.Daily.ResolvedRiskPolicy.v1"];var fields=policyNode.Entries.ToDictionary(x=>x.Key,x=>x.Value);var policy=RiskParameterSet.Read(((EsDailyCanonicalValue.String)fields["payloadJson"]).Value);Assert.Equal(policy.Hash(),s.Configuration.Value!.RiskPolicy.Value);Assert.Equal(50000,policy.MarginPerGrossContract);Assert.Equal(1000,policy.VariationReservePerGrossContract);Assert.Equal(1,policy.FeePerGrossContract);
  var captured=EsDailyCapturedRiskAuthorityCodec.Read(s.Extensions[EsDailyCapturedRiskAuthorityCodec.ExtensionKey]);Assert.Equal(100000,captured.Authority.AvailableCash);
  var old=Directory.GetFiles(Path.Combine(Repo,".artifacts/w04/private/components/sp10-batch-fb3cd0a62cdc40b5b3d53bce519571ad/runtime/preserved"),"prepared-*.risk-v1",SearchOption.AllDirectories).Select(File.ReadAllBytes).Select(EsDailySnapshotRiskInputCodec.Decode).First(e=>e.Snapshot.Identity.StrategyCode==EsDailyStrategyCode.MorningBull);
  var actual=EsDailySnapshotRiskProposalCodec.Read(old.ActualResults.Single(r=>r.Operator==EsDailyOperator.RiskManagement));
  var authority=captured.Authority with{AvailableCash=cash};var quotes=EmulatorMarginModel.QuoteSnapshot(policy,new string('a',64),1,captured.AccountAlias,policy.Environment,authority.EvaluatedAtUtc,authority.ValidUntilUtc);var quote=Assert.Single(quotes);Assert.Equal(51001,quote.MarginFunding+quote.EntryFees+quote.VariationReserve);Assert.Equal(0,actual.Unit.SettlementCash);
  var result=RiskSizingModel.Calculate(actual.Unit,policy.Sizing(),authority,1,quotes,1m);Assert.Equal(expected,result.StrategyUnits);
 }
 [Fact]public void Independent_financial_oracle_preserves_original_bytes_and_new_cash_delta()
 {
  var root=Path.Combine(Repo,".artifacts/sp12/lifecycle-fixtures/morning-bull-profit-v4");var original=File.ReadAllBytes(Path.Combine(root,"assertions/independent-expected.json"));Assert.Equal("0b461918355f78d807718617125b572ede91c9ad9be50fddfadf2e1bea21afef",Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(original)));using var supplement=JsonDocument.Parse(File.ReadAllBytes(Path.Combine(root,"assertions/financial-funding-supplement.json")));var expected=(6010.25m-6002.25m)*50m-2m;Assert.Equal(398m,expected);Assert.Equal(100000m+expected,supplement.RootElement.GetProperty("endingCash").GetDecimal());Assert.False(supplement.RootElement.GetProperty("actualFinancialOutputsRead").GetBoolean());
 }
 [Fact]public void New_financial_fixture_snapshot_hashes_and_case_contract_are_technically_roundtrippable_without_evaluation()
 {
  var bytes=File.ReadAllBytes(Path.Combine(Repo,".artifacts/sp12/lifecycle-fixtures/morning-bull-profit-v4/case.json"));var options=EsDailySnapshotJson.CreateOptions();var value=JsonSerializer.Deserialize<EsDailySnapshotCase>(bytes,options)!;Assert.Equal(EsDailyProfile.ApplicationLifecycle,value.Profile);Assert.Equal(4,value.Snapshots.Length);
  foreach(var snapshot in value.Snapshots){var wire=EsDailySnapshotWire.Serialize(snapshot,new(128,1048576,100000));Assert.Equal(snapshot.SnapshotHash,EsDailySnapshotWire.Deserialize(wire,new(128,1048576,100000)).SnapshotHash);}
  Assert.Equal(value.ContentHash,EsDailyCanonical.Hash(EsDailyCanonical.FromJson(JsonSerializer.SerializeToElement(value with{ContentHash=""},options),true),new(128,33554432,100000)));
 }
}

