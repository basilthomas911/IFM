using System.Text.Json;
using System.Text.Json.Nodes;
namespace TomasAI.IFM.Application.Backtesting.CaseControl.Persistence;
/// <summary>Offline, immutable export. Complete is explicit; absent deployed records are never inferred from an empty directory.</summary>
public sealed partial class LegacyControlInventory
{
    readonly byte[] bytes;readonly LegacyOperation[] operations;readonly LegacyReservedOperation[] reserved;
    readonly LegacyDispositionResolution[] resolutions;
    LegacyControlInventory(byte[] bytes,bool complete,string scope,LegacyOperation[] operations,LegacyReservedOperation[] reserved,LegacyDispositionResolution[] resolutions)=>(this.bytes,Complete,Scope,this.operations,this.reserved,this.resolutions,Sha256)=(bytes,complete,scope,operations,reserved,resolutions,StoreHash.Of(bytes));
    public bool Complete{get;}public string Scope{get;}public string Sha256{get;}
    public string AdmissionPolicySha256=>StoreHash.Of(System.Text.Encoding.UTF8.GetBytes(Sha256+"\n"+string.Join("\n",operations.Where(row=>row.ClosureEvidenceVerified).Select(row=>row.ClosureEvidenceSha256).Concat(resolutions.Where(r=>r.Trusted).Select(r=>r.Sha256)).Order(StringComparer.Ordinal))));
    public IReadOnlyList<LegacyDispositionResolution> DispositionResolutions=>Array.AsReadOnly(resolutions.ToArray());
    public bool HasUnresolvedObligations=>operations.Any(row=>row.BlocksFreshStart&&!resolutions.Any(r=>r.Trusted&&r.OperationId==row.Receipt.OperationId))||reserved.Any(row=>row.Reason=="FrozenPreparedInputNotProvenAccepted"&&!resolutions.Any(r=>r.Trusted&&r.OperationId==row.OperationId));
    public IReadOnlyList<LegacyOperation> Operations=>Array.AsReadOnly(operations.ToArray());
    public IReadOnlyList<LegacyReservedOperation> ReservedOperations=>Array.AsReadOnly(reserved.ToArray());
    public byte[] ReadBytes()=>bytes.ToArray();
    public static LegacyControlInventory Incomplete(string scope)=>Parse(JsonSerializer.SerializeToUtf8Bytes(new{schema="IFM.Backtesting.LegacyControlInventory.v1",version=1,scope,coverage="Incomplete",exportRevision="Unavailable",operations=Array.Empty<object>()}));
    public static LegacyControlInventory Parse(byte[] source,ILegacyControlPayloadDecoder? decoder=null,IReadOnlySet<string>? trustedClosureAttestationSha256s=null)
    {
        if(source.Length is <2 or >16777216)throw new ControlStoreException("CONTROL.LEGACY.EXPORT_BOUND");
        var root=StrictStoreJson.Object(source,["schema","version","scope","coverage","exportRevision","operations","sourceSchemaSha256","sourceSnapshotSha256","writerAdmissionClosed","reservedOperations","dispositionResolutions"]);
        if(root["schema"]?.GetValue<string>()!="IFM.Backtesting.LegacyControlInventory.v1"||root["version"]?.GetValue<int>()!=1||root["coverage"]?.GetValue<string>() is not("Complete" or "Incomplete"))throw new ControlStoreException("CONTROL.LEGACY.UNSUPPORTED_FORMAT");
        var scope=root["scope"]!.GetValue<string>();var revision=root["exportRevision"]!.GetValue<string>();
        if(scope.Length is <1 or >256||revision.Length is <1 or >256)throw new ControlStoreException("CONTROL.LEGACY.SCOPE_INVALID");
        var complete=root["coverage"]!.GetValue<string>()=="Complete";
        if(complete&&(!StoreHash.Valid(root["sourceSchemaSha256"]?.GetValue<string>())||!StoreHash.Valid(root["sourceSnapshotSha256"]?.GetValue<string>())||root["writerAdmissionClosed"]?.GetValue<bool>()!=true))throw new ControlStoreException("CONTROL.LEGACY.COVERAGE_PROOF_REQUIRED");
        var rows=root["operations"]!.AsArray();if(rows.Count>10000)throw new ControlStoreException("CONTROL.LEGACY.EXPORT_BOUND");
        var operations=rows.Select(node=>
        {
            var row=StrictStoreJson.Object(node!.ToJsonString(),["operationId","fingerprintAlgorithm","requestSha256","receiptJson","originalPayloadBase64","originalPayloadSha256","stage","codec","pendingObligations","runId","generation","workerJoined","admissionClosed","materialEvidencePreserved","closureEvidence"]);var receipt=new StoredOperationReceipt(Guid.Parse(row["operationId"]!.GetValue<string>()),row["fingerprintAlgorithm"]!.GetValue<string>(),row["requestSha256"]!.GetValue<string>(),row["receiptJson"]!.GetValue<string>());receipt.Validate();
            if(receipt.FingerprintAlgorithm!="IFM.Backtesting.Input.v1")throw new ControlStoreException("CONTROL.LEGACY.FINGERPRINT_UNSUPPORTED");
            var payload=Convert.FromBase64String(row["originalPayloadBase64"]!.GetValue<string>());if(payload.Length is <1 or >262144||StoreHash.Of(payload)!=row["originalPayloadSha256"]!.GetValue<string>())throw new ControlStoreException("CONTROL.LEGACY.PAYLOAD_HASH");
            var stage=row["stage"]!.GetValue<string>();if(stage is not("Accepted" or "Quiesced" or "Reset" or "Prepared" or "Replaying" or "Stopping" or "Stopped" or "Completed" or "Failed"))throw new ControlStoreException("CONTROL.LEGACY.STAGE_UNSUPPORTED");
            var codec=row["codec"]!.GetValue<string>();if(codec is not("MessagePack.BacktestingRun.Keys0To15.v1" or "MessagePack.BacktestingRun.Keys0To12.v0" or "Json.BacktestingRunReceipt.v1"))throw new ControlStoreException("CONTROL.LEGACY.CODEC_UNSUPPORTED");
            var replyIdentity=DecodeJsonReceipt(System.Text.Encoding.UTF8.GetBytes(receipt.ReplyJson));
            var payloadIdentity=codec=="Json.BacktestingRunReceipt.v1"?DecodeJsonReceipt(payload):decoder?.Decode(codec,payload)??throw new ControlStoreException("CONTROL.LEGACY.CODEC_READER_REQUIRED");
            if(replyIdentity.OperationId!=payloadIdentity.OperationId||replyIdentity.RunId!=payloadIdentity.RunId||replyIdentity.Generation!=payloadIdentity.Generation||replyIdentity.RequestSha256!=payloadIdentity.RequestSha256||replyIdentity.Stage!=payloadIdentity.Stage||payloadIdentity.CanonicalReceiptJson is null||!JsonNode.DeepEquals(JsonNode.Parse(replyIdentity.CanonicalReceiptJson!),JsonNode.Parse(payloadIdentity.CanonicalReceiptJson)))throw new ControlStoreException("CONTROL.LEGACY.RECEIPT_PAYLOAD_MISMATCH");
            if(payloadIdentity.OperationId!=receipt.OperationId||payloadIdentity.RequestSha256!=receipt.RequestSha256||payloadIdentity.Stage!=stage||payloadIdentity.RunId!=Guid.Parse(row["runId"]!.GetValue<string>())||payloadIdentity.Generation!=row["generation"]!.GetValue<long>())throw new ControlStoreException("CONTROL.LEGACY.EXPORT_IDENTITY_MISMATCH");
            var pending=row["pendingObligations"]!.AsArray().Select(n=>n!.GetValue<string>()).ToArray();if(pending.Length>1024||pending.Any(s=>s.Length is <1 or >1024))throw new ControlStoreException("CONTROL.LEGACY.PENDING_BOUND");
            var run=Guid.Parse(row["runId"]!.GetValue<string>());var generation=row["generation"]!.GetValue<long>();if(run==Guid.Empty||generation<1)throw new ControlStoreException("CONTROL.LEGACY.IDENTITY_INVALID");
            var closure=VerifyClosure(row["closureEvidence"] as JsonObject,scope,run,generation,row["originalPayloadSha256"]!.GetValue<string>(),trustedClosureAttestationSha256s);
            return new LegacyOperation(receipt,run,generation,stage,codec,row["originalPayloadSha256"]!.GetValue<string>(),Array.AsReadOnly(pending),row["workerJoined"]!.GetValue<bool>(),row["admissionClosed"]!.GetValue<bool>(),row["materialEvidencePreserved"]!.GetValue<bool>(),closure.Hash,closure.Trusted);
        }).ToArray();
        if(operations.Select(o=>o.Receipt.OperationId).Distinct().Count()!=operations.Length)throw new ControlStoreException("CONTROL.LEGACY.DUPLICATE_OPERATION");
        var reservations=(root["reservedOperations"] as JsonArray??new JsonArray()).Select(node=>
        {
            var row=StrictStoreJson.Object(node!.ToJsonString(),["operationId","sourceCodec","sourcePayloadSha256","sourcePayloadBase64","reason","sourceEventName"]);
            var id=Guid.Parse(row["operationId"]!.GetValue<string>());var codec=row["sourceCodec"]!.GetValue<string>();var reason=row["reason"]!.GetValue<string>();
            if(id==Guid.Empty||codec is not("Json.ControlCommandLogRow.v1" or "MessagePack.ControlEventEnvelope.v1" or "Json.FrozenBacktestingOperation.v1")||reason is not("HistoricalControlCommandId" or "UnsupportedOriginalControlOperation" or "AcceptedControlEventOperation" or "FrozenPreparedInputNotProvenAccepted"))throw new ControlStoreException("CONTROL.LEGACY.RESERVATION_UNSUPPORTED");
            var payload=Convert.FromBase64String(row["sourcePayloadBase64"]!.GetValue<string>());var hash=row["sourcePayloadSha256"]!.GetValue<string>();if(payload.Length is <1 or >262144||StoreHash.Of(payload)!=hash)throw new ControlStoreException("CONTROL.LEGACY.RESERVATION_HASH");
            var eventName=row["sourceEventName"]?.GetValue<string>();
            if(codec=="Json.ControlCommandLogRow.v1")
            {
                var original=StrictStoreJson.Object(payload);
                if(eventName is not null||Guid.Parse(original["commandid"]!.GetValue<string>())!=id||!(original["actorname"]?.GetValue<string>()=="SystemAdminBacktestingRunCommand"||original["commandname"]!.GetValue<string>().Contains("SystemAdminBacktestingRun",StringComparison.Ordinal)))throw new ControlStoreException("CONTROL.LEGACY.RESERVATION_SOURCE_IDENTITY");
            }
            else if(codec=="Json.FrozenBacktestingOperation.v1")
            {if(eventName is not null||reason!="FrozenPreparedInputNotProvenAccepted"||decoder?.DecodeFrozenOperationId(payload)!=id)throw new ControlStoreException("CONTROL.LEGACY.RESERVATION_SOURCE_IDENTITY");}
            else if(eventName is null||decoder?.DecodeControlEventOperationId(eventName,payload)!=id)throw new ControlStoreException("CONTROL.LEGACY.RESERVATION_SOURCE_IDENTITY");
            return new LegacyReservedOperation(id,codec,hash,reason,eventName);
        }).ToArray();
        if(reservations.Length>100000||reservations.Select(row=>row.OperationId).Distinct().Count()!=reservations.Length)throw new ControlStoreException("CONTROL.LEGACY.RESERVATION_DUPLICATE_OR_BOUND");
        var resolutions=ReadResolutions(root,scope,operations,reservations,trustedClosureAttestationSha256s);
        return new(source.ToArray(),complete,scope,operations,reservations,resolutions);
    }
    static (string? Hash,bool Trusted) VerifyClosure(JsonObject? descriptor,string scope,Guid run,long generation,string originalSha,IReadOnlySet<string>? trusted)
    {
        if(descriptor is null)return(null,false);
        var proof=StrictStoreJson.Object(descriptor.ToJsonString(),["schemaId","bytes","sha256","payloadBase64"]);
        if(proof["schemaId"]?.GetValue<string>()!="Json.LegacyClosureAttestation.v1")throw new ControlStoreException("CONTROL.LEGACY.CLOSURE_CODEC_UNSUPPORTED");
        var bytes=Convert.FromBase64String(proof["payloadBase64"]!.GetValue<string>());var hash=proof["sha256"]!.GetValue<string>();
        if(bytes.Length is <2 or >65536||bytes.LongLength!=proof["bytes"]!.GetValue<long>()||StoreHash.Of(bytes)!=hash)throw new ControlStoreException("CONTROL.LEGACY.CLOSURE_HASH");
        var body=StrictStoreJson.Object(bytes,["schema","legacyNamespace","runId","generation","originalPayloadSha256","operatorIdentity","attestationId","admissionClosed","workerJoined","materialEvidencePreserved","pendingObligations"]);
        if(body["schema"]?.GetValue<string>()!="IFM.Backtesting.LegacyClosureAttestation.v1"||body["legacyNamespace"]?.GetValue<string>()!=scope||Guid.Parse(body["runId"]!.GetValue<string>())!=run||body["generation"]!.GetValue<long>()!=generation||body["originalPayloadSha256"]?.GetValue<string>()!=originalSha||body["operatorIdentity"]!.GetValue<string>().Length is <1 or >256||body["attestationId"]!.GetValue<string>().Length is <1 or >256||body["admissionClosed"]?.GetValue<bool>()!=true||body["workerJoined"]?.GetValue<bool>()!=true||body["materialEvidencePreserved"]?.GetValue<bool>()!=true||body["pendingObligations"]!.AsArray().Count!=0)throw new ControlStoreException("CONTROL.LEGACY.CLOSURE_IDENTITY_OR_DISPOSITION");
        return(hash,trusted?.Contains(hash)==true);
    }
    static LegacyDecodedControlReceipt DecodeJsonReceipt(byte[] bytes)
    {
        var fields=new[]{"runId","generation","revision","operationId","stage","requestSha256","targetRegistrySha256","evidenceSha256","detail","acceptedAtUtc","updatedAtUtc","isTerminal"};
        var root=StrictStoreJson.Object(bytes,fields.Concat(fields.Select(name=>char.ToUpperInvariant(name[0])+name[1..])));
        foreach(var name in fields)if(root.ContainsKey(name)&&root.ContainsKey(char.ToUpperInvariant(name[0])+name[1..]))throw new ControlStoreException("CONTROL.LEGACY.AMBIGUOUS_FIELD_ALIAS");
        JsonNode Field(string name)=>root[name]??root[char.ToUpperInvariant(name[0])+name[1..]]??throw new ControlStoreException("CONTROL.LEGACY.RECEIPT_FIELD_MISSING");
        foreach(var name in fields)if(!root.ContainsKey(name)&&!root.ContainsKey(char.ToUpperInvariant(name[0])+name[1..]))throw new ControlStoreException("CONTROL.LEGACY.RECEIPT_FIELD_MISSING");
        if(Field("revision").GetValue<long>()<1)throw new ControlStoreException("CONTROL.LEGACY.RECEIPT_REVISION_INVALID");
        foreach(var name in new[]{"targetRegistrySha256","evidenceSha256","detail"}){var value=root[name]??root[char.ToUpperInvariant(name[0])+name[1..]];if(value is not null)_=value.GetValue<string>();}
        _=Field("isTerminal").GetValue<bool>();_=Field("acceptedAtUtc").GetValue<DateTimeOffset>();_=Field("updatedAtUtc").GetValue<DateTimeOffset>();
        var stage=Field("stage").GetValue<string>();var terminal=root["isTerminal"]??root["IsTerminal"];
        if(terminal is not null&&terminal.GetValue<bool>()!=(stage is "Failed" or "Stopped" or "Completed"))throw new ControlStoreException("CONTROL.LEGACY.TERMINAL_FLAG_MISMATCH");
        return new(Guid.Parse(Field("operationId").GetValue<string>()),Guid.Parse(Field("runId").GetValue<string>()),Field("generation").GetValue<long>(),Field("requestSha256").GetValue<string>(),Field("stage").GetValue<string>(),new JsonObject(root.Select(property=>new KeyValuePair<string,JsonNode?>(char.ToLowerInvariant(property.Key[0])+property.Key[1..],property.Value?.DeepClone()))).ToJsonString());
    }

}
public sealed record LegacyOperation(StoredOperationReceipt Receipt,Guid RunId,long Generation,string Stage,string Codec,string OriginalPayloadSha256,IReadOnlyList<string> PendingObligations,bool WorkerJoined,bool AdmissionClosed,bool MaterialEvidencePreserved,string? ClosureEvidenceSha256=null,bool ClosureEvidenceVerified=false)
{
    public bool BlocksFreshStart=>!ClosureEvidenceVerified||Stage is not("Stopped" or "Completed" or "Failed")||!WorkerJoined||!AdmissionClosed||!MaterialEvidencePreserved||PendingObligations.Count>0;
}

public sealed record LegacyReservedOperation(Guid OperationId,string SourceCodec,string SourcePayloadSha256,string Reason,string? SourceEventName=null);
