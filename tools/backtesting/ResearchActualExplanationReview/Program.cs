using System.Security.Cryptography;
using System.Text.Json;
if(args.Length!=3)throw new ArgumentException("<aggregate.json> <exact-sha256> <NEW-proof.json>");
var aggregatePath=Path.GetFullPath(args[0]);var aggregateBytes=File.ReadAllBytes(aggregatePath);if(Convert.ToHexStringLower(SHA256.HashData(aggregateBytes))!=args[1])throw new InvalidDataException("Aggregate pin changed");
using var aggregate=JsonDocument.Parse(aggregateBytes);var sessions=new List<object>();var gaps=new List<object>();long records=0,missing=0;
foreach(var session in aggregate.RootElement.GetProperty("Sessions").EnumerateArray()){
 var name=session.GetProperty("Session").GetString()!;var pin=session.GetProperty("Pins").GetProperty("Workflow");var path=pin.GetProperty("path").GetString()!;long actual=0,lineNumber=0;
 foreach(var line in File.ReadLines(path)){
  lineNumber++;using var group=JsonDocument.Parse(line);foreach(var record in group.RootElement.GetProperty("actual").GetProperty("decisions").EnumerateArray()){
   actual++;records++;bool NonEmpty(string key)=>record.TryGetProperty(key,out var v)&&v.ValueKind==JsonValueKind.String&&!string.IsNullOrWhiteSpace(v.GetString());
   var reason=NonEmpty("reasonCode");var explanation=NonEmpty("explanation");if(reason&&explanation)continue;
   missing++;if(gaps.Count<100)gaps.Add(new{Session=name,Line=lineNumber,Operator=record.GetProperty("operator").GetString(),SnapshotHash=record.GetProperty("snapshotHash").GetString(),ReasonCodeNonEmpty=reason,ExplanationNonEmpty=explanation});
  }
 }
 var expected=20L*session.GetProperty("Groups").GetInt64();if(actual!=expected)throw new InvalidDataException("Previously verified operator coverage changed: "+name);
 sessions.Add(new{Session=name,OperatorRecordsChecked=actual,ExpectedFromPriorFullReadback=expected,WorkflowPin=pin.Clone()});
}
var result=new{Contract="ResearchAllOperatorExplanationsReadback.v1",Verdict=missing==0?"Passed":"MissingActualExplanationOrReason",Aggregate=new{Path=aggregatePath,Sha256=args[1]},OperatorRecordsChecked=records,MissingOrWhitespaceFields=missing,FailureDetails=gaps,FailureDetailsTruncated=missing>gaps.Count,Sessions=sessions,Check="Narrow actual operator ReasonCode and Explanation nonempty string check only; no counts/hash/financial rerun",WorkflowHashesRecomputed=false,FinancialActionsPerformed=false,FieldsAutofilled=false};
using(var output=new FileStream(Path.GetFullPath(args[2]),FileMode.CreateNew,FileAccess.Write,FileShare.None))JsonSerializer.Serialize(output,result,new JsonSerializerOptions{WriteIndented=true});
Console.WriteLine(JsonSerializer.Serialize(new{result.Verdict,result.OperatorRecordsChecked,result.MissingOrWhitespaceFields}));return missing==0?0:2;
