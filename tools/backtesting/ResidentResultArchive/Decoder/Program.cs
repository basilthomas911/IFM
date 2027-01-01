using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using TomasAI.IFM.Application.EventSourcing;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Events;

if(args.Length!=2)throw new ArgumentException("archive.zip proof.json");
static void Require(bool condition,string message){if(!condition)throw new InvalidDataException(message);}
static string Text(JsonElement e,string key)=>e.GetProperty(key).GetString()!;
static string Hash(byte[] bytes)=>Convert.ToHexStringLower(SHA256.HashData(bytes));
using var zip=ZipFile.OpenRead(args[0]);
Require(zip.Entries.Sum(x=>x.Length)<=537919488,"Expanded archive exceeds bound");
var entry=zip.GetEntry("source-owned-audit.json")??throw new InvalidDataException("Missing audit");
using var input=entry.Open();using var audit=JsonDocument.Parse(input);
var projected=audit.RootElement.GetProperty("projectionEvents").EnumerateArray().ToDictionary(x=>(Text(x,"stream"),x.GetProperty("revision").GetInt64()));
var committed=audit.RootElement.GetProperty("committedEvents").EnumerateArray().ToArray();
Require(projected.Count==committed.Length,"Committed/projected count mismatch");
var seen=new HashSet<(string,long)>();var ids=new HashSet<Guid>();var types=new Dictionary<string,int>();
foreach(var row in committed)
{
 var stream=Text(row,"stream");var revision=row.GetProperty("streamversion").GetInt64();var key=(stream,revision);
 Require(seen.Add(key)&&projected.ContainsKey(key),"Duplicate/foreign committed stream revision");
 var p=projected[key];var name=Text(row,"eventTypeName");var bytes=Convert.FromHexString(Text(row,"eventpayload"));var version=row.GetProperty("eventversion").GetInt64();
 var codec=EventLogMessagePackCodec.Shared;
 EsDailyAuditEvent actual=name.Split(',')[0].Split('.').Last() switch
 {
  nameof(EsDailyStrategySignalDecisionRecordedEvent)=>codec.Deserialize<EsDailyStrategySignalDecisionRecordedEvent>(version,bytes),
  nameof(EsDailyStrategyPipelineDecisionRecordedEvent)=>codec.Deserialize<EsDailyStrategyPipelineDecisionRecordedEvent>(version,bytes),
  nameof(EsDailyStrategyEvaluationFinalizedEvent)=>codec.Deserialize<EsDailyStrategyEvaluationFinalizedEvent>(version,bytes),
  nameof(EsDailyStrategyEvaluationIncidentRecordedEvent)=>codec.Deserialize<EsDailyStrategyEvaluationIncidentRecordedEvent>(version,bytes),
  nameof(EsDailyStrategySelectionGroupResolvedEvent)=>codec.Deserialize<EsDailyStrategySelectionGroupResolvedEvent>(version,bytes),
  _=>throw new InvalidDataException("Unexpected audit event type")
 };
 Require(actual.GetType().AssemblyQualifiedName==name,"Exact normal event type mismatch");
 Require(actual.Id==Guid.Parse(Text(p,"event_identity"))&&ids.Add(actual.Id),"Event identity mismatch/duplicate");
 Require(actual.AggregateId==stream,"Event aggregate stream mismatch");
 var projectedHex=Text(p,"payload_utf8");Require(projectedHex.StartsWith("\\x"),"Missing projected bytea");
 var payload=Convert.FromHexString(projectedHex[2..]);
 Require(actual.PayloadUtf8.AsSpan().SequenceEqual(payload),"Committed/projected payload bytes differ");
 Require(actual.PayloadSha256==Text(p,"payload_hash")&&Hash(payload)==actual.PayloadSha256,"Payload hash mismatch");
 Require(actual.PayloadSchemaName==Text(p,"schema_name"),"Payload schema mismatch");
 using var document=JsonDocument.Parse(payload);
 Require(document.RootElement.GetProperty("eventId").GetGuid()==actual.Id,"Payload event identity mismatch");
 types[actual.PayloadSchemaName]=types.GetValueOrDefault(actual.PayloadSchemaName)+1;
}
Require(seen.SetEquals(projected.Keys),"Missing committed event");
using var archive=File.OpenRead(args[0]);
var report=new{Schema="IFM.IndependentNormalAuditEventDecodeProof.v1",ReadOnly=true,Passed=true,ArchivePath=Path.GetFullPath(args[0]),ArchiveSha256=Convert.ToHexStringLower(SHA256.HashData(archive)),Events=seen.Count,Types=types,Checks=new{ExactNormalConcreteEventTypes=true,ExactEventIdentities=true,ExactAggregateStreams=true,ExactPayloadBytes=true,ExactPayloadHashes=true,ExactPayloadSchemas=true,CompleteStreamRevisionKeySet=true},CodecAssembly=new{Path=typeof(EventLogMessagePackCodec).Assembly.Location,Sha256=Hash(File.ReadAllBytes(typeof(EventLogMessagePackCodec).Assembly.Location))},ToolSha256=Hash(File.ReadAllBytes(System.Reflection.Assembly.GetExecutingAssembly().Location)),SessionMutated=false,Replayed=false};
File.WriteAllText(args[1],JsonSerializer.Serialize(report,new JsonSerializerOptions{WriteIndented=true}));Console.WriteLine(JsonSerializer.Serialize(new{report.Passed,report.Events,report.Types,report.ArchiveSha256}));
