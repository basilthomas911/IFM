using System.Text.Json;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
if(args.Length!=2)throw new ArgumentException("Input fixtures; NEW output directory");
var output=Path.GetFullPath(args[1]);if(Directory.Exists(output))throw new IOException("New output required");Directory.CreateDirectory(output);
var wire=EsDailySnapshotJson.CreateOptions();using var input=JsonDocument.Parse(File.ReadAllBytes(args[0]));var fixedCases=new List<object>();var results=new List<object>();bool passed=true;
foreach(var c in input.RootElement.GetProperty("Cases").EnumerateArray()){
 var name=c.GetProperty("Name").GetString()!;var expected=c.GetProperty("Expected").GetBoolean();var snapshot=c.GetProperty("Snapshot").Deserialize<EsDailyStrategySnapshot>(wire)!;var record=c.GetProperty("Record").Deserialize<EsDailyOperatorResult>(wire)!;var source=c.GetProperty("SourceSha256").GetString()!;
 bool canonicalRejected=false;try{snapshot=snapshot with{SnapshotHash=null};snapshot=snapshot with{SnapshotHash=EsDailySnapshotWire.Hash(snapshot,new(128,4*1024*1024,100000))};if(name!="snapshotHash")record=record with{SnapshotHash=snapshot.SnapshotHash!};}catch(Exception error)when(error is InvalidDataException or JsonException){canonicalRejected=true;}
 var actual=!canonicalRejected&&ResearchSourceReadinessQualification.TryClassify(snapshot,record,source,out _);passed&=actual==expected;results.Add(new{Name=name,Expected=expected,Actual=actual,Passed=actual==expected,CanonicalRepresentationRejected=canonicalRejected});fixedCases.Add(new{Name=name,Expected=expected,Snapshot=JsonSerializer.SerializeToElement(snapshot,wire),Record=JsonSerializer.SerializeToElement(record,wire),SourceSha256=source});
}
File.WriteAllBytes(Path.Combine(output,"canonical-fixtures.json"),JsonSerializer.SerializeToUtf8Bytes(new{Contract="ResearchReadinessCanonicalCrossFixtures.v1",Cases=fixedCases}));
File.WriteAllBytes(Path.Combine(output,"csharp-results.json"),JsonSerializer.SerializeToUtf8Bytes(new{Contract="ResearchReadinessCSharpCrossResults.v1",Passed=passed,Results=results}));
Console.WriteLine(JsonSerializer.Serialize(new{Passed=passed,Cases=results.Count}));return passed?0:3;
