using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
namespace TomasAI.IFM.Application.Backtesting.CaseControl.LegacyBridge;
/// <summary>Requalifies immutable SQL-captured original payloads. Never connects to a database or starts services.</summary>
public static class LegacyControlSnapshotOfflineQualification
{
    public static JsonObject Qualify(byte[] original)
    {
        if(original.Length is <2 or >67108864)throw new InvalidDataException("LEGACY.QUALIFY.BYTE_BOUND");var report=JsonNode.Parse(original)!.AsObject();
        if(report["schema"]?.GetValue<string>()!="IFM.Backtesting.LegacyControlDatabaseReadSnapshot.v1"||report["allRunRowsRead"]?.GetValue<bool>()!=true||report["allControlSourceAndCommandRowsRead"]?.GetValue<bool>()!=true)throw new InvalidDataException("LEGACY.QUALIFY.FULL_RAW_SNAPSHOT_REQUIRED");
        foreach(var issue in report["sourceProjectionIntegrityIssues"]!.AsArray())if(issue!["kind"]!.GetValue<string>() is not("RunPayloadUnsupportedOrMismatch" or "ProjectionMissingOrDifferentLatestSourceSnapshot"))throw new InvalidDataException("LEGACY.QUALIFY.UNRESOLVED_ORIGINAL_SOURCE_ISSUE");
        if(Digest(Encoding.UTF8.GetBytes(report["sourceSchemaJson"]!.GetValue<string>()))!=report["sourceSchemaSha256"]!.GetValue<string>())throw new InvalidDataException("LEGACY.QUALIFY.SCHEMA_HASH");
        var schema=JsonNode.Parse(report["sourceSchemaJson"]!.GetValue<string>())!;
        var evidenceColumns=schema["columns"]!.AsArray().Where(c=>c!["table_schema"]?.GetValue<string>()=="backtesting_control"&&c["table_name"]?.GetValue<string>()=="run"&&c["column_name"]?.GetValue<string>()=="evidence_hash").ToArray();
        var historicalEvidenceDefault=evidenceColumns.Length==1&&evidenceColumns[0]!["column_default"]?.GetValue<string>()=="''::text"&&evidenceColumns[0]!["is_nullable"]?.GetValue<string>()=="NO"&&evidenceColumns[0]!["data_type"]?.GetValue<string>()=="text";
        const string migrationDdl="ALTER TABLE backtesting_control.run ADD COLUMN IF NOT EXISTS evidence_hash text NOT NULL DEFAULT '';";
        var decoder=new FrozenLegacyControlDecoder();var rows=report["operations"]!.AsArray();var events=report["controlSourceEvents"]!.AsArray();var commands=report["controlCommandJournal"]!.AsArray();if(rows.Count!=report["rowCount"]!.GetValue<long>()||rows.Count>10000||events.Count>100000||commands.Count>100000)throw new InvalidDataException("LEGACY.QUALIFY.ROW_BOUND");
        var operations=new Dictionary<Guid,JsonObject>();var runs=new Dictionary<Guid,JsonObject>();var legacy13=0;
        foreach(var node in rows)
        {
            var row=node!.AsObject();var bytes=Payload(row);var codec=FrozenLegacyControlDecoder.IdentifyRunCodec(bytes);var value=decoder.Decode(codec,bytes);var receipt=JsonNode.Parse(value.CanonicalReceiptJson!)!;
            var migratedEmptyEvidence=historicalEvidenceDefault&&codec=="MessagePack.BacktestingRun.Keys0To12.v0"&&row["evidenceSha256"]!.GetValue<string>()==""&&receipt["evidenceSha256"]!.GetValue<string>()!="";
            if(migratedEmptyEvidence){row["nonIdentityScalarDiscrepancy"]=new JsonObject{["field"]="evidence_hash",["sourceMigrationDdl"]=migrationDdl,["sourceMigrationDdlSha256"]=Digest(Encoding.UTF8.GetBytes(migrationDdl)),["actualCatalogSha256"]=report["sourceSchemaSha256"]!.DeepClone(),["originalScalarValue"]="",["normalAuthoritativePayloadValue"]=receipt["evidenceSha256"]!.DeepClone(),["reason"]="HistoricalAddColumnDefaultEmpty_Original13KeyLayout",["normalReads"]="BacktestingDbSql.Operation_Current_Run_SelectPayload",["requiresExactLatestSourceStateEquality"]=true,["financialClosureGranted"]=false};}

            if(value.RunId!=Guid.Parse(row["runId"]!.GetValue<string>())||value.OperationId!=Guid.Parse(row["operationId"]!.GetValue<string>())||value.Generation!=row["generation"]!.GetValue<long>()||value.RequestSha256!=row["requestSha256"]!.GetValue<string>()||value.Stage!=row["stage"]!.GetValue<string>()||value.InfrastructureInstance!=row["infrastructureInstance"]!.GetValue<string>()||value.InfrastructureInstance!=report["infrastructureInstance"]!.GetValue<string>()||receipt["revision"]!.GetValue<long>()!=row["revision"]!.GetValue<long>()||receipt["targetRegistrySha256"]!.GetValue<string>()!=row["targetRegistrySha256"]!.GetValue<string>()||(!migratedEmptyEvidence&&receipt["evidenceSha256"]!.GetValue<string>()!=row["evidenceSha256"]!.GetValue<string>()))throw new InvalidDataException("LEGACY.QUALIFY.RUN_SCALAR_IDENTITY:"+value.RunId+":"+string.Join(",",new[]{("run",value.RunId.ToString(),row["runId"]!.GetValue<string>()),("operation",value.OperationId.ToString(),row["operationId"]!.GetValue<string>()),("generation",value.Generation.ToString(),row["generation"]!.ToString()),("stage",value.Stage,row["stage"]!.GetValue<string>()),("request",value.RequestSha256,row["requestSha256"]!.GetValue<string>()),("instance",value.InfrastructureInstance,row["infrastructureInstance"]!.GetValue<string>()),("revision",receipt["revision"]!.ToString(),row["revision"]!.ToString()),("target",receipt["targetRegistrySha256"]?.GetValue<string>(),row["targetRegistrySha256"]!.GetValue<string>()),("evidence",receipt["evidenceSha256"]?.GetValue<string>(),row["evidenceSha256"]!.GetValue<string>())}.Where(x=>x.Item2!=x.Item3).Select(x=>x.Item1)));
            if(!operations.TryAdd(value.OperationId,row)||!runs.TryAdd(value.RunId,row))throw new InvalidDataException("LEGACY.QUALIFY.DUPLICATE_RUN_OR_OPERATION");
            row["originalCaptureCodecClaim"]=row["codec"]!.DeepClone();row["codec"]=codec;row["canonicalFrozenNormalReceiptJson"]=value.CanonicalReceiptJson;row["normalStateCanonicalSha256"]=value.StateCanonicalSha256;row["normalCodecValidated"]=true;
            if(codec.EndsWith(".v0",StringComparison.Ordinal)){legacy13++;row["payloadFieldPresence"]=new JsonObject{["numericKeysPresent"]=13,["absentHistoricalMetadataKeys"]=new JsonArray(13,14,15),["comparisonOnlyDefaults"]=new JsonObject{["source"]="UnchangedFrozenBacktestingRunMessagePackReader",["usedForAdmissionOrFinancialClosure"]=false}};}
        }
        var revisions=new Dictionary<long,long>();var latest=new Dictionary<Guid,LegacyDecodedControlEvent>();var accepted=new HashSet<Guid>();var eventVersions=new HashSet<long>();
        foreach(var node in events)
        {
            var row=node!;var version=row["eventVersion"]!.GetValue<long>();var streamId=row["streamId"]!.GetValue<long>();var revision=row["streamRevision"]!.GetValue<long>();var value=decoder.DecodeControlEvent(row["eventName"]!.GetValue<string>(),version,Payload(row),row["eventTypeName"]!.GetValue<string>());
            if(!eventVersions.Add(version)||value.CommandId!=Guid.Parse(row["commandId"]!.GetValue<string>())||value.Revision!=revision||revision!=revisions.GetValueOrDefault(streamId)+1||row["stream"]!.GetValue<string>()!="Command.SystemAdminBacktestingRunCommand."+value.RunId.ToString("N"))throw new InvalidDataException("LEGACY.QUALIFY.SOURCE_STREAM_IDENTITY_OR_GAP");
            revisions[streamId]=revision;latest[value.RunId]=value;if(row["eventName"]!.GetValue<string>()=="SystemAdminBacktestingRunAcceptedEvent"&&!accepted.Add(value.StartOperationId))throw new InvalidDataException("LEGACY.QUALIFY.DUPLICATE_ACCEPTED_SOURCE");
            row["normalCodecValidated"]=true;row["normalStateCanonicalSha256"]=value.StateCanonicalSha256;row["canonicalFrozenNormalReceiptJson"]=value.CanonicalReceiptJson;
        }
        if(!accepted.SetEquals(operations.Keys)||!latest.Keys.ToHashSet().SetEquals(runs.Keys))throw new InvalidDataException("LEGACY.QUALIFY.SOURCE_PROJECTION_ROSTER");
        foreach(var pair in runs)if(pair.Value["normalStateCanonicalSha256"]!.GetValue<string>()!=latest[pair.Key].StateCanonicalSha256||!JsonNode.DeepEquals(JsonNode.Parse(pair.Value["canonicalFrozenNormalReceiptJson"]!.GetValue<string>()),JsonNode.Parse(latest[pair.Key].CanonicalReceiptJson)))throw new InvalidDataException("LEGACY.QUALIFY.FULL_SOURCE_PROJECTION_STATE");
        var commandIds=new HashSet<Guid>();foreach(var row in commands)
        {
            var raw=row!["originalRowJson"]!.GetValue<string>();if(Digest(Encoding.UTF8.GetBytes(raw))!=row["originalRowSha256"]!.GetValue<string>())throw new InvalidDataException("LEGACY.QUALIFY.COMMAND_ROW_HASH");var body=JsonNode.Parse(raw)!;var command=Guid.Parse(body["commandid"]!.GetValue<string>());if(command!=Guid.Parse(row["commandId"]!.GetValue<string>())||!commandIds.Add(command))throw new InvalidDataException("LEGACY.QUALIFY.COMMAND_IDENTITY");
        }
        foreach(var pointer in report["currentPointer"]!.AsArray())if(!runs.ContainsKey(Guid.Parse(pointer!["runId"]!.GetValue<string>())))throw new InvalidDataException("LEGACY.QUALIFY.CURRENT_POINTER");
        report["rawSqlSnapshotSha256"]=Digest(original);report["offlineRequalification"]=new JsonObject{["method"]="ExplicitObservedNumericKey16v1And13v0WithUnchangedFrozenNormalReader",["observed16KeyRows"]=rows.Count-legacy13,["observed13KeyRows"]=legacy13,["sourceEventsVerified"]=events.Count,["allOriginalPayloadHashesPreserved"]=true,["databaseConnected"]=false,["servicesStarted"]=false,["financialClosureGranted"]=false};
        report["originalCaptureCompatibilityIssues"]=report["sourceProjectionIntegrityIssues"]!.DeepClone();report["sourceProjectionIntegrityIssues"]=new JsonArray();report["normalCompatibilityValidated"]=true;report["controlStreamCoverageValidated"]=true;return report;
    }
    static byte[] Payload(JsonNode row){var bytes=Convert.FromBase64String(row["originalPayloadBase64"]!.GetValue<string>());if(Digest(bytes)!=row["originalPayloadSha256"]!.GetValue<string>())throw new InvalidDataException("LEGACY.QUALIFY.ORIGINAL_PAYLOAD_HASH");return bytes;}
    static string Digest(byte[] bytes)=>Convert.ToHexStringLower(SHA256.HashData(bytes));
}
