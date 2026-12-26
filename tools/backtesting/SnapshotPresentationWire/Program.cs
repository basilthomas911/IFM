using System.Security.Cryptography;
using System.Collections.Immutable;
using System.Text.Json;
using Ifm.SnapshotReadModelQuery;
using Ifm.SnapshotPresentationWire;
using TomasAI.IFM.Application.Storage.EsDailySnapshot;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;

if(args.Length!=3)throw new ArgumentException("<exact retained evaluations.json> <expected SHA256> <new output file>");
if(File.Exists(args[2]))throw new IOException("Output must be new; prior evidence cannot be overwritten.");
var input=new FileInfo(args[0]);if(input.Length is <1 or >32*1_048_576)throw new InvalidDataException("Input byte bound.");
var bytes=File.ReadAllBytes(args[0]);if(Convert.ToHexStringLower(SHA256.HashData(bytes))!=args[1])throw new InvalidDataException("Retained input hash conflict.");
var limits=new EsDailyCanonicalLimits(128,1_048_576,100000);var mapper=new SnapshotReadModelMapper(limits,new());var json=EsDailySnapshotJson.CreateOptions();
using var document=JsonDocument.Parse(bytes);if(document.RootElement.GetArrayLength()>100)throw new InvalidDataException("Input evaluation bound.");
var views=new List<SnapshotEvaluationView>();
foreach(var e in document.RootElement.EnumerateArray())
{
    var results=e.GetProperty("operators").EnumerateArray().Select(r=>r.Deserialize<EsDailyOperatorResult>(json)!).ToArray();
    var links=JsonSerializer.Serialize(results.ToDictionary(r=>((int)r.Operator).ToString(System.Globalization.CultureInfo.InvariantCulture),r=>new{r.DecisionId,r.ExecutionStatus,r.BusinessDecision}),json);
    var row=new EsDailySignalAuditRow(e.GetProperty("evaluationId").GetString()!,e.GetProperty("snapshotHash").GetString()!,e.GetProperty("snapshot").GetRawText(),links,
        e.GetProperty("actualRecordingState").GetString()!,e.GetProperty("finalization").ValueKind==JsonValueKind.Null?null:e.GetProperty("finalization").GetRawText(),null);
    views.Add(mapper.Map(row,results.Select(r=>new SnapshotPersistedOperatorRow((int)r.Operator,r.DecisionId,
        EsDailyCanonical.Hash(EsDailyCanonical.FromJson(JsonSerializer.SerializeToElement(r,json)),limits),JsonSerializer.Serialize(r,json),
        EsDailyCanonical.Encode(EsDailyCanonical.FromJson(JsonSerializer.SerializeToElement(r,json)),limits))).ToArray()));
}
var page=PresentationWire.Create(new(views.OrderBy(v=>v.Identity.EvaluationId,StringComparer.Ordinal).ToImmutableArray(),false,null));var output=PresentationWire.Serialize(page);
using(var stream=new FileStream(args[2],FileMode.CreateNew,FileAccess.Write,FileShare.Read))stream.Write(output);
Console.WriteLine(JsonSerializer.Serialize(new{Schema=PresentationWire.Version,InputSha256=args[1],Bytes=output.Length,Sha256=Convert.ToHexStringLower(SHA256.HashData(output)),Evaluations=page.Evaluations.Length,Operators=page.Evaluations.Sum(e=>e.Operators.Length),Scope="Offline genuine retained read-model presentation only; no strategy/DB/UI host invocation"}));
