using System.Security.Cryptography;
using System.Text.Json;
using Ifm.SnapshotMatrixVerifier;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
if(args.Length!=2||File.Exists(args[1]))throw new ArgumentException("<expected-index.json> <new-receipt.json>");
var json=EsDailySnapshotJson.CreateOptions();using var index=JsonDocument.Parse(File.ReadAllBytes(args[0]));var rows=new List<object>();var total=0;
foreach(var row in index.RootElement.GetProperty("expected").EnumerateArray()){
 var path=row.GetProperty("expectedPath").GetString()!;var bytes=File.ReadAllBytes(path);var hash=Convert.ToHexStringLower(SHA256.HashData(bytes));if(bytes.Length>1048576||hash!=row.GetProperty("expectedSha256").GetString())throw new InvalidDataException("EXPECTED.PIN");
 var e=JsonSerializer.Deserialize<MatrixExpected>(bytes,json)!;var cb=File.ReadAllBytes(Path.Combine(Path.GetDirectoryName(path)!,"case.json"));var raw=Convert.ToHexStringLower(SHA256.HashData(cb));var c=JsonSerializer.Deserialize<EsDailySnapshotCase>(cb,json)!;
 if(e.Schema!="IFM.SP10.SnapshotMatrixExpected.v1"||e.CaseSha256!=raw||raw!=row.GetProperty("caseSha256").GetString()||!c.Assertions.IsEmpty||e.Groups.Length*4!=c.Snapshots.Length)throw new InvalidDataException("EXPECTED.CASE_BINDING_OR_INJECTION");
 var ids=c.Scenario.OrderBy(i=>long.Parse(i.EventNs.ExactText!)).ThenBy(i=>i.Priority).ThenBy(i=>long.Parse(i.SourceSequence.ExactText!)).ThenBy(i=>i.ItemId,StringComparer.Ordinal).Select(i=>((EsDailyCanonicalValue.String)i.Input).Value).Distinct();if(!ids.SequenceEqual(e.Groups.Select(g=>g.GroupId)))throw new InvalidDataException("EXPECTED.GROUP_ORDER");
 foreach(var g in e.Groups){if(!g.Targets.Select(t=>t.Target).Order().SequenceEqual(Enum.GetValues<EsDailyStrategyCode>()))throw new InvalidDataException("EXPECTED.ROSTER");foreach(var t in g.Targets)if(!t.Operators.Select(o=>o.Operator).SequenceEqual(Enum.GetValues<EsDailyOperator>())||t.Operators.Any(o=>o.ExecutionStatus!=EsDailyExecutionStatus.Evaluated||!Enum.IsDefined(o.Decision)||string.IsNullOrWhiteSpace(o.ReasonCode)))throw new InvalidDataException("EXPECTED.TUPLES");}
 foreach(var p in e.Prepared)if(p.Direction is not(-1 or 1)||p.Units!=1||p.BrokerLimit<=0||p.BrokerLimit%.25m!=0)throw new InvalidDataException("EXPECTED.PRICE");total+=e.Groups.Length;rows.Add(new{c.CaseId,RawCaseSha256=raw,ExpectedSha256=hash,Groups=e.Groups.Length,Targets=c.Snapshots.Length,OperatorTuples=c.Snapshots.Length*5});
}
File.WriteAllBytes(args[1],JsonSerializer.SerializeToUtf8Bytes(new{Schema="IFM.SP10.MatrixVerifierSchemaCompatibility.v1",Scope="Authored JSON and typed expectation compatibility only",Cases=rows,Groups=total,StrategyEvaluations=0,DatabaseOperations=0,LoadedVerifier=typeof(MatrixVerifier).Assembly.Location},new JsonSerializerOptions{WriteIndented=true}));Console.WriteLine($"Typed schema: {rows.Count} cases, {total} groups; no strategy evaluation.");
