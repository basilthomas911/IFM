using System.Security.Cryptography;
using System.Text.Json;
using TomasAI.IFM.Application.Backtesting.MarketData;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.MarketCondition.Assessment;
if(args.Length!=5)throw new ArgumentException("Usage: PrepareAssessmentProfiles <raw-export> <sha256> <utc-cut> <market-profile> <new-output-directory>");
var source=Path.GetFullPath(args[0]);if(new FileInfo(source).Length is <1 or >32*1024*1024)throw new InvalidDataException("Bounded raw export required");
var raw=File.ReadAllBytes(source);var sha=Convert.ToHexStringLower(SHA256.HashData(raw));
if(sha!=args[1])throw new InvalidDataException("Pinned raw-text source mismatch");
var cut=DateTimeOffset.Parse(args[2]);if(cut.Offset!=TimeSpan.Zero)throw new InvalidDataException("Explicit UTC cut required");
var marketProfile=args[3];var root=Path.GetFullPath(args[4]);Directory.CreateDirectory(root);
using var document=JsonDocument.Parse(raw);
if(document.RootElement.GetProperty("Snapshot").GetProperty("ReadOnly").GetString()!="on")throw new InvalidDataException("Read-only source provenance required");
var rows=document.RootElement.GetProperty("Tables").EnumerateArray().Single(t=>t.GetProperty("Table").GetString()=="market_condition_assessment_parameter_set").GetProperty("RawRows");
var candidates=new List<ReplayAssessmentProfileInput>();var checkedHashes=0;
foreach(var encoded in rows.EnumerateArray())
{
    using var rowDocument=JsonDocument.Parse(encoded.GetString()!);var row=rowDocument.RootElement;
    var p=JsonSerializer.Deserialize<MarketConditionAssessmentParameterSet>(row.GetProperty("payload_json").GetRawText())!;p.Validate();
    if(p.ParameterSetId!=row.GetProperty("parameter_set_id").GetGuid()||p.Version!=row.GetProperty("version").GetInt32()
        ||p.SchemaVersion!=row.GetProperty("schema_version").GetInt32()||p.MarketProfileId!=row.GetProperty("market_profile_id").GetString()
        ||p.InstrumentRoot!=row.GetProperty("instrument_root").GetString()||(int)p.TargetHorizon!=row.GetProperty("target_horizon").GetInt32())
        throw new InvalidDataException("Normal assessment metadata differs from payload identity");
    var expected=row.GetProperty("payload_sha256").GetString()!;
    if(MarketConditionAssessmentHash.Parameters(p)!=expected)throw new InvalidDataException("Normal typed assessment hash mismatch");checkedHashes++;
    if(p.MarketProfileId!=marketProfile||p.InstrumentRoot!="ES"||row.GetProperty("status").GetInt32() is not (1 or 2)
        ||row.GetProperty("effective_from_utc").ValueKind==JsonValueKind.Null)continue;
    var from=DateTimeOffset.Parse(row.GetProperty("effective_from_utc").GetString()!).UtcDateTime;
    DateTime? end=row.GetProperty("retired_at_utc").ValueKind==JsonValueKind.Null?null:DateTimeOffset.Parse(row.GetProperty("retired_at_utc").GetString()!).UtcDateTime;
    if(from>cut.UtcDateTime||end is {} retired&&retired<=cut.UtcDateTime)continue;
    candidates.Add(new(p,expected,from,end,row.GetProperty("description").GetString()??"",row.GetProperty("created_by").GetString()??""));
}
var selected=new[]{TimeFrameType.Daily,TimeFrameType.Weekly,TimeFrameType.Monthly}.Select(h=>candidates.Single(p=>p.Parameters.TargetHorizon==h)).ToArray();
var bytes=ReplayAssessmentProfileArchive.Write(selected);var hash=Convert.ToHexStringLower(SHA256.HashData(bytes));
new ReplayAssessmentProfileArchive(bytes,hash).RequireAvailable(new(cut,new(Guid.NewGuid(),1)));
var output=Path.Combine(root,"assessment-profiles.messagepack");using(var file=new FileStream(output,FileMode.CreateNew,FileAccess.Write,FileShare.Read))file.Write(bytes);
using(var file=new FileStream(Path.Combine(root,"manifest.json"),FileMode.CreateNew,FileAccess.Write,FileShare.Read))JsonSerializer.Serialize(file,new {
    Version=1,SourceSnapshot=source,SourceSnapshotSha256=sha,CutUtc=cut,MarketProfile=marketProfile,NormalTypedHashesChecked=checkedHashes,
    Selection="Exactly one active historical publication per horizon; retired-after-cut versions retained unchanged",
    Artifact=new ReplayLocalFile(output,bytes.Length,hash),Profiles=selected.Select(p=>new {p.Parameters.ParameterSetId,p.Parameters.Version,p.Parameters.TargetHorizon,p.PayloadSha256,p.EffectiveFromUtc,p.ExclusiveEndUtc,p.Parameters.HorizonProfile.RegimeProfileId,p.Parameters.HorizonProfile.RegimeProfileVersion}),
    DatabaseWritten=false,ApplicationStarted=false,AppliedStartupGenerationQualified=false},new JsonSerializerOptions{WriteIndented=true});
Console.WriteLine($"Verified {checkedHashes} normal assessment hashes; prepared {selected.Length} unchanged profiles active at {cut:O}. No database writes or application startup.");
