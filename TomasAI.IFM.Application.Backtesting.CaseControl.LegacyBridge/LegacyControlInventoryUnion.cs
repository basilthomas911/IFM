using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using TomasAI.IFM.Application.Backtesting.CaseControl.Persistence;
namespace TomasAI.IFM.Application.Backtesting.CaseControl.LegacyBridge;

/// <summary>Offline union of original database facts and retained inputs. Never infers acceptance or financial closure from a file.</summary>
public static class LegacyControlInventoryUnion
{
    public static JsonObject Build(byte[] databaseBytes, byte[] artifactBytes, byte[] writerFenceBytes, string trustedWriterFenceSha256, string scope, string exportRevision)
    {
        var db=Read(databaseBytes);var artifacts=Read(artifactBytes);var fence=Read(writerFenceBytes);var decoder=new FrozenLegacyControlDecoder();
        if(scope.Length is <1 or >256||exportRevision.Length is <1 or >256)throw new InvalidDataException("LEGACY.UNION.SCOPE");
        if(db["schema"]?.GetValue<string>()!="IFM.Backtesting.LegacyControlDatabaseReadSnapshot.v1"||artifacts["schema"]?.GetValue<string>()!="IFM.Backtesting.LegacyFrozenOperationArtifactInventory.v1")throw new InvalidDataException("LEGACY.UNION.INPUT_SCHEMA");
        if(Hash(writerFenceBytes)!=trustedWriterFenceSha256||fence["schema"]?.GetValue<string>()!="IFM.Backtesting.LegacySourceWriterFence.v1"||fence["legacyNamespace"]?.GetValue<string>()!=scope||fence["sourceSnapshotManifestSha256"]?.GetValue<string>()!=db["sourceSnapshotManifestSha256"]?.GetValue<string>()||!ValidHash(fence["sourceIdentitySha256"]?.GetValue<string>())||fence["admissionClosed"]?.GetValue<bool>()!=true||fence["originalSourceEngineStopped"]?.GetValue<bool>()!=true||fence["writerProcessesAbsent"]?.GetValue<bool>()!=true||string.IsNullOrWhiteSpace(fence["operatorIdentity"]?.GetValue<string>())||!ValidHash(fence["observationEvidenceSha256"]?.GetValue<string>()))throw new InvalidDataException("LEGACY.UNION.TRUSTED_WRITER_FENCE_REQUIRED");
        if(fence["fenceKind"]?.GetValue<string>()!="ReadOnlySourceVhdxLeaseAndStoppedOriginalEngine"||fence["evidencePins"] is not JsonArray pins||pins.Count<1||pins.Count>32)throw new InvalidDataException("LEGACY.UNION.WRITER_FENCE_EVIDENCE_REQUIRED");
        var schemaText=db["sourceSchemaJson"]?.GetValue<string>()??throw new InvalidDataException("LEGACY.UNION.SOURCE_SCHEMA_REQUIRED");
        if(Hash(Encoding.UTF8.GetBytes(schemaText))!=db["sourceSchemaSha256"]?.GetValue<string>()||db["sourceSchemaSha256"]?.GetValue<string>()!=fence["sourceSchemaSha256"]?.GetValue<string>())throw new InvalidDataException("LEGACY.UNION.SOURCE_SCHEMA_PIN");
        foreach(var pin in pins){var path=pin!["path"]!.GetValue<string>();RejectLinks(path);var bytes=File.ReadAllBytes(path);if(bytes.Length>16777216||bytes.LongLength!=pin["bytes"]!.GetValue<long>()||Hash(bytes)!=pin["sha256"]!.GetValue<string>())throw new InvalidDataException("LEGACY.UNION.WRITER_FENCE_EVIDENCE_CHANGED");}
        // Compatibility failures remain explicit evidence. They cannot yield a loadable Complete catalog.
        if(db["allRunRowsRead"]?.GetValue<bool>()!=true||db["allControlSourceAndCommandRowsRead"]?.GetValue<bool>()!=true||db["controlStreamCoverageValidated"]?.GetValue<bool>()!=true||db["normalCompatibilityValidated"]?.GetValue<bool>()!=true||db["sourceProjectionIntegrityIssues"] is not JsonArray issues||issues.Count!=0)throw new InvalidDataException("LEGACY.UNION.AUTHORITATIVE_SOURCE_INCOMPLETE");
        var operations=new JsonArray();var reservations=new Dictionary<Guid,JsonObject>();var known=new Dictionary<Guid,JsonObject>();var runs=new HashSet<Guid>();
        var sourceRows=db["operations"]!.AsArray();if(sourceRows.Count>10000||db["rowCount"]!.GetValue<long>()!=sourceRows.Count)throw new InvalidDataException("LEGACY.UNION.ROW_COUNT");
        foreach(var item in sourceRows)
        {
            var row=item!.AsObject();var payload=Payload(row,"originalPayloadBase64","originalPayloadSha256");var identity=decoder.Decode(row["codec"]?.GetValue<string>()??"MessagePack.BacktestingRun.Keys0To15.v1",payload);
            var id=Guid.Parse(row["operationId"]!.GetValue<string>());
            if(identity.OperationId!=id||identity.RunId!=Guid.Parse(row["runId"]!.GetValue<string>())||identity.Generation!=row["generation"]!.GetValue<long>()||identity.RequestSha256!=row["requestSha256"]!.GetValue<string>()||identity.Stage!=row["stage"]!.GetValue<string>()||identity.InfrastructureInstance!=row["infrastructureInstance"]!.GetValue<string>()||identity.StateCanonicalSha256!=row["normalStateCanonicalSha256"]!.GetValue<string>()||!JsonNode.DeepEquals(JsonNode.Parse(identity.CanonicalReceiptJson!),JsonNode.Parse(row["canonicalFrozenNormalReceiptJson"]!.GetValue<string>()))||!runs.Add(identity.RunId))throw new InvalidDataException("LEGACY.UNION.ORIGINAL_RUN_IDENTITY");
            var entry=new JsonObject{["operationId"]=id.ToString(),["fingerprintAlgorithm"]="IFM.Backtesting.Input.v1",["requestSha256"]=identity.RequestSha256,["receiptJson"]=identity.CanonicalReceiptJson,["originalPayloadBase64"]=Convert.ToBase64String(payload),["originalPayloadSha256"]=Hash(payload),["stage"]=identity.Stage,["codec"]=row["codec"]?.GetValue<string>()??"MessagePack.BacktestingRun.Keys0To15.v1",["pendingObligations"]=new JsonArray("LegacyFinancialAndWriterClosureNotIndependentlyQualified"),["runId"]=identity.RunId.ToString(),["generation"]=identity.Generation,["workerJoined"]=false,["admissionClosed"]=false,["materialEvidencePreserved"]=false,["closureEvidence"]=null};
            if(!known.TryAdd(id,entry))throw new InvalidDataException("LEGACY.UNION.DUPLICATE_OPERATION");operations.Add(entry);
        }
        var accepted=new HashSet<Guid>();var latest=new Dictionary<Guid,LegacyDecodedControlEvent>();var revisions=new Dictionary<long,long>();
        foreach(var item in db["controlSourceEvents"]!.AsArray())
        {
            var row=item!.AsObject();var payload=Payload(row,"originalPayloadBase64","originalPayloadSha256");var name=row["eventName"]!.GetValue<string>();var decoded=decoder.DecodeControlEvent(name,row["eventVersion"]!.GetValue<long>(),payload,row["eventTypeName"]!.GetValue<string>());var command=Guid.Parse(row["commandId"]!.GetValue<string>());var stream=row["streamId"]!.GetValue<long>();
            if(command!=decoded.CommandId||row["streamRevision"]!.GetValue<long>()!=decoded.Revision||decoded.Revision!=revisions.GetValueOrDefault(stream)+1)throw new InvalidDataException("LEGACY.UNION.EVENT_REVISION_OR_COMMAND");
            revisions[stream]=decoded.Revision;latest[decoded.RunId]=decoded;
            if(name=="SystemAdminBacktestingRunAcceptedEvent"&&!accepted.Add(decoded.StartOperationId))throw new InvalidDataException("LEGACY.UNION.DUPLICATE_ACCEPTED_OPERATION");
            Reserve(command,"MessagePack.ControlEventEnvelope.v1",payload,"AcceptedControlEventOperation",name);
        }
        if(!accepted.SetEquals(known.Keys)||latest.Count!=known.Count)throw new InvalidDataException("LEGACY.UNION.ACCEPTED_SOURCE_SET");
        foreach(var row in known.Values)
        {
            var run=Guid.Parse(row["runId"]!.GetValue<string>());if(!latest.TryGetValue(run,out var last)||last.StateCanonicalSha256!=decoder.Decode(row["codec"]!.GetValue<string>(),Convert.FromBase64String(row["originalPayloadBase64"]!.GetValue<string>())).StateCanonicalSha256)throw new InvalidDataException("LEGACY.UNION.LATEST_SOURCE_MISMATCH");
        }
        foreach(var item in db["controlCommandJournal"]!.AsArray())
        {
            var row=item!.AsObject();var payload=Encoding.UTF8.GetBytes(row["originalRowJson"]!.GetValue<string>());if(Hash(payload)!=row["originalRowSha256"]!.GetValue<string>())throw new InvalidDataException("LEGACY.UNION.COMMAND_HASH");var raw=Read(payload);var id=Guid.Parse(row["commandId"]!.GetValue<string>());if(Guid.Parse(raw["commandid"]!.GetValue<string>())!=id||!(raw["actorname"]?.GetValue<string>()=="SystemAdminBacktestingRunCommand"||raw["commandname"]?.GetValue<string>().Contains("SystemAdminBacktestingRun",StringComparison.Ordinal)==true))throw new InvalidDataException("LEGACY.UNION.COMMAND_ID");Reserve(id,"Json.ControlCommandLogRow.v1",payload,"HistoricalControlCommandId",null);
        }
        var frozenOnly=0;var frozenRows=artifacts["operations"]!.AsArray();if(artifacts["frozenOperationCount"]!.GetValue<int>()!=frozenRows.Count)throw new InvalidDataException("LEGACY.UNION.FROZEN_COUNT");
        var seenFrozen=new HashSet<Guid>();
        foreach(var item in frozenRows)
        {
            var row=item!.AsObject();var descriptor=row["frozenOperation"]!;var path=descriptor["path"]!.GetValue<string>();RejectLinks(path);var payload=File.ReadAllBytes(path);if(payload.LongLength!=descriptor["bytes"]!.GetValue<long>()||Hash(payload)!=descriptor["sha256"]!.GetValue<string>())throw new InvalidDataException("LEGACY.UNION.FROZEN_CHANGED");var original=Read(payload);var identity=FrozenLegacyControlDecoder.ReadLegacyStartFingerprint(Encoding.UTF8.GetBytes(original["Input"]!.ToJsonString()));var id=Guid.Parse(row["operationId"]!.GetValue<string>());
            if(id!=identity.OperationId||decoder.DecodeFrozenOperationId(payload)!=id||row["requestSha256"]!.GetValue<string>()!=identity.RequestSha256||!seenFrozen.Add(id)||original["Prepared"]!["RunId"]!["Value"]!.GetValue<Guid>()!=Guid.Parse(row["runId"]!.GetValue<string>())||original["Prepared"]!["Generation"]!.GetValue<long>()!=row["generation"]!.GetValue<long>())throw new InvalidDataException("LEGACY.UNION.FROZEN_IDENTITY");
            if(known.TryGetValue(id,out var acceptedRow)){if(acceptedRow["requestSha256"]!.GetValue<string>()!=identity.RequestSha256||acceptedRow["runId"]!.GetValue<string>()!=row["runId"]!.GetValue<string>()||acceptedRow["generation"]!.GetValue<long>()!=row["generation"]!.GetValue<long>())throw new InvalidDataException("LEGACY.UNION.FROZEN_ACCEPTED_CONFLICT");}
            else{frozenOnly++;Reserve(id,"Json.FrozenBacktestingOperation.v1",payload,"FrozenPreparedInputNotProvenAccepted",null);}
        }
        var inventory=new JsonObject{["schema"]="IFM.Backtesting.LegacyControlInventory.v1",["version"]=1,["scope"]=scope,["coverage"]="Complete",["exportRevision"]=exportRevision,["sourceSchemaSha256"]=fence["sourceSchemaSha256"]?.DeepClone()??throw new InvalidDataException("LEGACY.UNION.SCHEMA_PIN"),["sourceSnapshotSha256"]=db["sourceSnapshotManifestSha256"]!.DeepClone(),["writerAdmissionClosed"]=true,["operations"]=operations,["reservedOperations"]=new JsonArray(reservations.OrderBy(p=>p.Key).Select(p=>(JsonNode)p.Value).ToArray())};
        // Run the production admission decoder before emitting anything. No closure trust is supplied.
        var verified=LegacyControlInventory.Parse(Encoding.UTF8.GetBytes(inventory.ToJsonString()),decoder);
        return new JsonObject{["schema"]="IFM.Backtesting.LegacyControlInventoryUnion.v1",["databaseExportSha256"]=Hash(databaseBytes),["frozenArtifactInventorySha256"]=Hash(artifactBytes),["trustedWriterFenceSha256"]=Hash(writerFenceBytes),["acceptedOperationCount"]=known.Count,["reservedOperationCount"]=reservations.Count,["frozenOnlyReservedCount"]=frozenOnly,["closureUnknownCount"]=verified.Operations.Count(o=>o.BlocksFreshStart),["unresolvedFrozenInputCount"]=frozenOnly,["freshStartBlocked"]=frozenOnly>0||verified.Operations.Any(o=>o.BlocksFreshStart),["financialClosureClaimed"]=false,["inventory"]=inventory,["inventorySha256"]=Hash(verified.ReadBytes())};
        void Reserve(Guid id,string codec,byte[] bytes,string reason,string? eventName)
        {
            if(id==Guid.Empty)throw new InvalidDataException("LEGACY.UNION.EMPTY_RESERVED_ID");
            // A known original reply wins on retry. Other witnesses still remain in pinned source reports.
            if(known.ContainsKey(id))return;
            if(reservations.ContainsKey(id))return;
            if(reservations.Count>=100000)throw new InvalidDataException("LEGACY.UNION.RESERVATION_BOUND");
            reservations.Add(id,new JsonObject{["operationId"]=id.ToString(),["sourceCodec"]=codec,["sourcePayloadSha256"]=Hash(bytes),["sourcePayloadBase64"]=Convert.ToBase64String(bytes),["reason"]=reason,["sourceEventName"]=eventName});
        }
    }
    static byte[] Payload(JsonObject row,string data,string hash){var bytes=Convert.FromBase64String(row[data]!.GetValue<string>());if(bytes.Length is <1 or >262144||Hash(bytes)!=row[hash]!.GetValue<string>())throw new InvalidDataException("LEGACY.UNION.ORIGINAL_PAYLOAD_HASH");return bytes;}
    static string Hash(byte[] bytes)=>Convert.ToHexStringLower(SHA256.HashData(bytes));
    static bool ValidHash(string? text)=>text is{Length:64}&&text.All(c=>c is >= '0' and <= '9' or >= 'a' and <= 'f');
    static JsonObject Read(byte[] bytes){if(bytes.Length is <2 or >134217728)throw new InvalidDataException("LEGACY.UNION.INPUT_BOUND");using var document=JsonDocument.Parse(bytes);Check(document.RootElement);return JsonNode.Parse(bytes)!.AsObject();}
    static void Check(JsonElement node){if(node.ValueKind==JsonValueKind.Object){var names=new HashSet<string>(StringComparer.Ordinal);foreach(var p in node.EnumerateObject()){if(!names.Add(p.Name))throw new InvalidDataException("LEGACY.UNION.DUPLICATE_JSON_FIELD");Check(p.Value);}}else if(node.ValueKind==JsonValueKind.Array)foreach(var n in node.EnumerateArray())Check(n);}
    static void RejectLinks(string path){for(var p=new FileInfo(Path.GetFullPath(path)) as FileSystemInfo;p is not null;p=p is FileInfo file?file.Directory:((DirectoryInfo)p).Parent)if((p.Attributes&FileAttributes.ReparsePoint)!=0)throw new InvalidDataException("LEGACY.UNION.REPARSE_POINT");}
}
