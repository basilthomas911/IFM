using System.Text;
using System.Text.Json.Nodes;
using System.Security.Cryptography;
using MessagePack;
using TomasAI.IFM.Application.Backtesting.CaseControl.LegacyBridge;
using TomasAI.IFM.Application.Backtesting.CaseControl.Persistence;
namespace TomasAI.IFM.Application.Backtesting.CaseControl.Persistence.UnitTests;
public sealed class LegacyObservedHistoricalCodecTests
{
    static string Source => Path.GetFullPath(".artifacts/w03/private/legacy-sql-export-20261217-01/sql-read-snapshot-v1.json", FindRoot());
    static string FindRoot(){var d=new DirectoryInfo(AppContext.BaseDirectory);while(d is not null&&!Directory.Exists(Path.Combine(d.FullName,".artifacts/w03/private/legacy-sql-export-20261217-01")))d=d.Parent;return d?.FullName??throw new InvalidOperationException("Actual read-only capture required");}
    [Fact]public void Actual_all_144_rows_and_729_events_requalify_without_rewriting_original_bytes()
    {
        var original=File.ReadAllBytes(Source);var before=JsonNode.Parse(original)!;var result=LegacyControlSnapshotOfflineQualification.Qualify(original);
        Assert.Equal(144,result["rowCount"]!.GetValue<long>());Assert.Equal(729,result["controlSourceEvents"]!.AsArray().Count);Assert.Equal(11,result["offlineRequalification"]!["observed13KeyRows"]!.GetValue<int>());Assert.Empty(result["sourceProjectionIntegrityIssues"]!.AsArray());Assert.True(result["normalCompatibilityValidated"]!.GetValue<bool>());
        for(var i=0;i<144;i++){Assert.Equal(before["operations"]![i]!["originalPayloadBase64"]!.GetValue<string>(),result["operations"]![i]!["originalPayloadBase64"]!.GetValue<string>());Assert.Equal(before["operations"]![i]!["originalPayloadSha256"]!.GetValue<string>(),result["operations"]![i]!["originalPayloadSha256"]!.GetValue<string>());}
        Assert.Equal(original,File.ReadAllBytes(Source));
    }
    [Fact]public void Observed_13_key_layout_is_explicit_and_other_short_layouts_are_rejected()
    {
        var report=JsonNode.Parse(File.ReadAllBytes(Source))!;var decoder=new FrozenLegacyControlDecoder();var found=0;
        foreach(var row in report["operations"]!.AsArray()){var raw=Convert.FromBase64String(row!["originalPayloadBase64"]!.GetValue<string>());if(FrozenLegacyControlDecoder.IdentifyRunCodec(raw)!="MessagePack.BacktestingRun.Keys0To12.v0")continue;found++;Assert.NotEqual(Guid.Empty,decoder.Decode("MessagePack.BacktestingRun.Keys0To12.v0",raw).OperationId);Assert.Throws<ControlStoreException>(()=>decoder.Decode("MessagePack.BacktestingRun.Keys0To15.v1",raw));}
        Assert.Equal(11,found);foreach(var count in new[]{14,15}){var bytes=new byte[1+count];bytes[0]=(byte)(0x90+count);for(var i=1;i<bytes.Length;i++)bytes[i]=0xc0;Assert.Throws<ControlStoreException>(()=>FrozenLegacyControlDecoder.IdentifyRunCodec(bytes));}
    }
    [Fact]public void Source_integrity_issue_cannot_be_erased_by_historical_layout_qualification()
    {
        var report=JsonNode.Parse(File.ReadAllBytes(Source))!;report["sourceProjectionIntegrityIssues"]!.AsArray().Add(new JsonObject{["kind"]="SourceRevisionGap"});Assert.Throws<InvalidDataException>(()=>LegacyControlSnapshotOfflineQualification.Qualify(Encoding.UTF8.GetBytes(report.ToJsonString())));
    }
    [Fact]public void Changed_internal_state_with_valid_updated_payload_hash_cannot_match_original_event_state()
    {
        var report=JsonNode.Parse(File.ReadAllBytes(Source))!;var row=report["operations"]![0]!;var raw=Convert.FromBase64String(row["originalPayloadBase64"]!.GetValue<string>());var run=MessagePackSerializer.Deserialize<TomasAI.IFM.Domain.SystemAdmin.Shared.Backtesting.Run.Contracts.BacktestingRun>(raw);raw=MessagePackSerializer.Serialize(run with{LastCommandId=Guid.NewGuid()});row["originalPayloadBase64"]=Convert.ToBase64String(raw);row["originalPayloadSha256"]=Convert.ToHexStringLower(SHA256.HashData(raw));Assert.Throws<InvalidDataException>(()=>LegacyControlSnapshotOfflineQualification.Qualify(Encoding.UTF8.GetBytes(report.ToJsonString())));
    }
    [Fact]public void Historical_empty_evidence_scalar_requires_actual_catalog_default_and_never_accepts_nonempty_difference()
    {
        var original=File.ReadAllBytes(Source);var qualified=LegacyControlSnapshotOfflineQualification.Qualify(original);var annotated=qualified["operations"]!.AsArray().Where(r=>r!["nonIdentityScalarDiscrepancy"] is not null).ToArray();Assert.Equal(5,annotated.Length);Assert.Contains(annotated,r=>r!["runId"]!.GetValue<string>()=="e0ff7334-69d4-4a58-9ed4-a7c302e7223d");Assert.All(annotated,r=>Assert.Equal("MessagePack.BacktestingRun.Keys0To12.v0",r!["codec"]!.GetValue<string>()));
        var source=JsonNode.Parse(original)!;source["operations"]!.AsArray().Single(r=>r!["runId"]!.GetValue<string>()=="e0ff7334-69d4-4a58-9ed4-a7c302e7223d")!["evidenceSha256"]=new string('e',64);Assert.Throws<InvalidDataException>(()=>LegacyControlSnapshotOfflineQualification.Qualify(Encoding.UTF8.GetBytes(source.ToJsonString())));
        source=JsonNode.Parse(original)!;var schema=JsonNode.Parse(source["sourceSchemaJson"]!.GetValue<string>())!;schema["columns"]!.AsArray().Single(c=>c!["table_schema"]!.GetValue<string>()=="backtesting_control"&&c["table_name"]!.GetValue<string>()=="run"&&c["column_name"]!.GetValue<string>()=="evidence_hash")!["column_default"]=null;var json=schema.ToJsonString();source["sourceSchemaJson"]=json;source["sourceSchemaSha256"]=Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(json)));Assert.Throws<InvalidDataException>(()=>LegacyControlSnapshotOfflineQualification.Qualify(Encoding.UTF8.GetBytes(source.ToJsonString())));
    }

}

