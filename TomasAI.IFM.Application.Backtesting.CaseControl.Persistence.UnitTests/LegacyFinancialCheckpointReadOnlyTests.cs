using System.Text.Json.Nodes;
using System.Text;
using TomasAI.IFM.Application.Backtesting.CaseControl.LegacyBridge;
namespace TomasAI.IFM.Application.Backtesting.CaseControl.Persistence.UnitTests;
public sealed class LegacyFinancialCheckpointReadOnlyTests
{
 [Theory][InlineData("f745dfa0-bf57-35ff-d073-2cf41c26b4f1","e2fe63a663d38de64bbbe29cdde8f1dd")][InlineData("64c44c2b-4d12-bd77-f934-c63a5148b27c","e5cba91f62a46c782f89c51bf124a0fa")]
 public void Retained_checkpoint_uses_frozen_normal_canonical_hash_without_creating_store(string run,string key)
 {
  var path=$"E:/IFM/Backtesting/runs/{key}/emulator-ledger.json";var original=File.ReadAllBytes(path);var evidence=JsonNode.Parse(File.ReadAllBytes($"E:/IFM/Backtesting/control/workers/{run.Replace("-","")}/completion-evidence.json"))!;var hash=evidence["Financial"]!["EmulatorLedgerSha256"]!.GetValue<string>();var result=LegacyFinancialCheckpointReadOnly.Inspect(original,Guid.Parse(run),1,"IFM-BACKTEST-ESDAILY-QUALIFICATION",hash);
  Assert.False(result["normalReconciliationHashMatches"]!.GetValue<bool>());Assert.True(LegacyFinancialCheckpointReadOnly.Inspect(original,Guid.Parse(run),1,"IFM-BACKTEST-ESDAILY-QUALIFICATION",result["normalTypedCheckpointSha256"]!.GetValue<string>())["normalReconciliationHashMatches"]!.GetValue<bool>());
  var output=Path.Combine(FindRoot(),".artifacts/w03/evidence/normal-retained-checkpoint-"+run+"-v1.json");if(!File.Exists(output))File.WriteAllText(output,result.ToJsonString());Assert.Equal(0,result["pendingReplayOperationCount"]!.GetValue<int>());Assert.Equal(original,File.ReadAllBytes(path));
 }
 static string FindRoot(){var d=new DirectoryInfo(AppContext.BaseDirectory);while(d is not null&&!Directory.Exists(Path.Combine(d.FullName,".artifacts/w03")))d=d.Parent;return d?.FullName??throw new InvalidOperationException();}
 [Fact]public void Foreign_scope_and_duplicate_checkpoint_are_rejected()
 {
  var path="E:/IFM/Backtesting/runs/e2fe63a663d38de64bbbe29cdde8f1dd/emulator-ledger.json";var original=File.ReadAllBytes(path);Assert.Throws<InvalidDataException>(()=>LegacyFinancialCheckpointReadOnly.Inspect(original,Guid.NewGuid(),1,"IFM-BACKTEST-ESDAILY-QUALIFICATION",new string('a',64)));var json=Encoding.UTF8.GetString(original);Assert.Throws<InvalidDataException>(()=>LegacyFinancialCheckpointReadOnly.Inspect(Encoding.UTF8.GetBytes(json.Insert(1,"\"Cash\":0,")),Guid.Parse("f745dfa0-bf57-35ff-d073-2cf41c26b4f1"),1,"IFM-BACKTEST-ESDAILY-QUALIFICATION",new string('a',64)));
 }
 [Fact]public void All_retained_checkpoint_originals_are_catalogued_by_scope_with_frozen_normal_hash()
 {
  var root=FindRoot();var sql=JsonNode.Parse(File.ReadAllBytes(Path.Combine(root,".artifacts/w03/private/legacy-sql-export-20261217-01/sql-qualified-snapshot-v2.json")))!;var rows=sql["operations"]!.AsArray().ToDictionary(r=>r!["runId"]!.GetValue<string>());var proofs=new JsonArray();
  foreach(var path in File.ReadAllLines(Path.Combine(root,".artifacts/w03/evidence/financial-original-discovery-paths-v1.txt")).Where(p=>p.EndsWith("emulator-ledger.json",StringComparison.OrdinalIgnoreCase)))
  {
   var original=File.ReadAllBytes(path);var raw=JsonNode.Parse(original)!;var scope=raw["IsolationScope"]?.GetValue<string>()?.Split('/');if(scope is not {Length:3}||!Guid.TryParse(scope[1],out var run)||!long.TryParse(scope[2],out var generation))continue;var expected="";
   if(rows.TryGetValue(run.ToString(),out var row)){var report=Path.Combine("E:/IFM/Backtesting/control/workers",run.ToString("N"),"completion-evidence.json");if(File.Exists(report))expected=JsonNode.Parse(File.ReadAllBytes(report))!["Financial"]?["EmulatorLedgerSha256"]?.GetValue<string>()??"";}
   var proof=LegacyFinancialCheckpointReadOnly.Inspect(original,run,generation,raw["AccountAlias"]!.GetValue<string>(),expected);proof["originalPath"]=path;proof["acceptedCatalogSubject"]=rows.ContainsKey(run.ToString());proof["archivedReconciliationHashAvailable"]=expected.Length==64;proofs.Add(proof);
  }
  Assert.True(proofs.Count>=77);var output=Path.Combine(root,".artifacts/w03/evidence/all-retained-normal-checkpoint-proofs-v1.json");if(!File.Exists(output))File.WriteAllText(output,new JsonObject{["schema"]="IFM.Backtesting.AllRetainedNormalCheckpoints.v1",["rows"]=proofs}.ToJsonString());
 }

}
