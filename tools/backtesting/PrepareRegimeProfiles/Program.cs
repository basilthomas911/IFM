using System.Security.Cryptography;
using System.Text.Json;
using TomasAI.IFM.Application.Backtesting.MarketData;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.Configuration.RegimeDiscovery;

if(args.Length!=4)throw new ArgumentException("Usage: PrepareRegimeProfiles <raw-export> <sha256> <utc-cut> <new-output-directory>");
var source=Path.GetFullPath(args[0]);if(new FileInfo(source).Length is <1 or >32*1024*1024)throw new InvalidDataException("Bounded raw export required.");
var original=File.ReadAllBytes(source);
var sourceSha=Convert.ToHexStringLower(SHA256.HashData(original));if(sourceSha!=args[1])throw new InvalidDataException("Captured baseline snapshot hash mismatch.");
var cut=DateTimeOffset.Parse(args[2]);if(cut.Offset!=TimeSpan.Zero)throw new InvalidDataException("Explicit UTC publication cut required.");
var destination=Path.GetFullPath(args[3]);Directory.CreateDirectory(destination);
using var document=JsonDocument.Parse(original);
if(document.RootElement.GetProperty("Snapshot").GetProperty("ReadOnly").GetString()!="on")throw new InvalidDataException("Read-only source provenance required.");
var rows=document.RootElement.GetProperty("Tables").EnumerateArray().Single(table=>table.GetProperty("Table").GetString()=="regime_discovery_parameter_set").GetProperty("Rows");
var candidates=new List<ReplayRegimeProfileInput>();
foreach(var row in rows.EnumerateArray().Where(row=>row.GetProperty("status").GetInt32()==1))
{
    var effective=DateTimeOffset.Parse(row.GetProperty("effective_from_utc").GetString()!).UtcDateTime;
    if(effective>cut.UtcDateTime)continue;
    var payload=row.GetProperty("payload_json");
    if(payload.ValueKind!=JsonValueKind.String)throw new InvalidDataException("Original payload text must be retained as a string.");
    var profile=JsonSerializer.Deserialize<RegimeDiscoveryParameterSet>(payload.GetString()!)??throw new InvalidDataException("Missing original typed profile.");
    if(profile.ParameterSetId!=row.GetProperty("parameter_set_id").GetGuid()||profile.Version!=row.GetProperty("version").GetInt32()
        ||profile.SchemaVersion!=row.GetProperty("schema_version").GetInt32())throw new InvalidDataException("Normal profile metadata differs from payload identity.");
    var expected=row.GetProperty("payload_sha256").GetString()!;
    if(!string.Equals(RegimeDiscoveryParameterPayload.ComputeSha256(profile),expected,StringComparison.OrdinalIgnoreCase))
    {
        File.WriteAllText(Path.Combine(destination,"rejected-source-profile.json"),row.GetProperty("payload_json").GetRawText());
        File.WriteAllText(Path.Combine(destination,"rejected-normal-profile.json"),RegimeDiscoveryParameterPayload.Serialize(profile));
        throw new InvalidDataException($"Normal profile content fingerprint differs from captured projection: {profile.ParameterSetId}; stored={expected}; normal={RegimeDiscoveryParameterPayload.ComputeSha256(profile)}");
    }
    candidates.Add(new(profile,expected,effective,row.GetProperty("description").GetString()??"",row.GetProperty("created_by").GetString()??""));
}
var selected=new List<ReplayRegimeProfileInput>();
foreach(var horizon in new[]{TimeFrameType.Daily,TimeFrameType.Weekly,TimeFrameType.Monthly})
{
    var group=candidates.Where(profile=>profile.Parameters.TargetHorizon==horizon).OrderByDescending(profile=>profile.EffectiveFromUtc).ThenByDescending(profile=>profile.Parameters.Version).ToArray();
    if(group.Length==0||group.Count(profile=>profile.EffectiveFromUtc==group[0].EffectiveFromUtc&&profile.Parameters.Version==group[0].Parameters.Version)!=1)throw new InvalidDataException("Missing/ambiguous normal profile: "+horizon);
    selected.Add(group[0]);
}
var bytes=ReplayRegimeProfileArchive.Write(selected.ToArray());var hash=Convert.ToHexStringLower(SHA256.HashData(bytes));
var archive=new ReplayRegimeProfileArchive(bytes,hash);archive.RequireAvailable(new(cut,new(Guid.NewGuid(),1)));
var output=Path.Combine(destination,"regime-profiles.messagepack");using(var file=new FileStream(output,FileMode.CreateNew,FileAccess.Write,FileShare.Read))file.Write(bytes);
var manifest=new {Version=1,SourceSnapshot=source,SourceSnapshotSha256=sourceSha,CutUtc=cut,Selection="Unique latest published effective profile for each ordinary horizon; ties rejected",
    Artifact=new ReplayLocalFile(output,bytes.Length,hash),Profiles=selected.Select(input=>new{input.Parameters.ParameterSetId,input.Parameters.Version,input.Parameters.TargetHorizon,input.PayloadSha256,input.EffectiveFromUtc}),
    ApplicationCodeChanged=false,DatabaseReadOrWritten=false,AppliedStartupGenerationQualified=false};
using(var file=new FileStream(Path.Combine(destination,"manifest.json"),FileMode.CreateNew,FileAccess.Write,FileShare.Read))JsonSerializer.Serialize(file,manifest,new JsonSerializerOptions{WriteIndented=true});
Console.WriteLine($"Prepared {selected.Count} unchanged effective profiles through {cut:O}; no database/application startup performed.");
