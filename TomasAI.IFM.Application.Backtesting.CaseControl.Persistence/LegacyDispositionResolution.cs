using System.Text.Json.Nodes;
namespace TomasAI.IFM.Application.Backtesting.CaseControl.Persistence;
/// <summary>Separately trusted disposition; it does not change an original receipt, outcome, payload or obligation.</summary>
public sealed record LegacyDispositionResolution(Guid OperationId,string Sha256,string DescriptorJson,bool Trusted);
public sealed partial class LegacyControlInventory
{
    static LegacyDispositionResolution[] ReadResolutions(JsonObject root,string scope,LegacyOperation[] operations,LegacyReservedOperation[] reserved,IReadOnlySet<string>? trusted)
    {
        if(root["dispositionResolutions"] is null)return [];
        var rows=root["dispositionResolutions"]!.AsArray();if(rows.Count>10000)throw new ControlStoreException("CONTROL.LEGACY.DISPOSITION_BOUND");
        var result=new List<LegacyDispositionResolution>();var ids=new HashSet<Guid>();
        foreach(var node in rows)
        {
            var descriptor=StrictStoreJson.Object(node!.ToJsonString(),["schemaId","bytes","sha256","payloadBase64"]);
            if(descriptor["schemaId"]?.GetValue<string>()!="Json.LegacyDispositionResolution.v1")throw new ControlStoreException("CONTROL.LEGACY.DISPOSITION_SCHEMA");
            var bytes=Convert.FromBase64String(descriptor["payloadBase64"]!.GetValue<string>());var sha=descriptor["sha256"]!.GetValue<string>();
            if(bytes.Length is <2 or >1048576||bytes.LongLength!=descriptor["bytes"]!.GetValue<long>()||StoreHash.Of(bytes)!=sha)throw new ControlStoreException("CONTROL.LEGACY.DISPOSITION_HASH");
            var proof=StrictStoreJson.Object(bytes,["schema","legacyNamespace","operationId","runId","generation","originalPayloadSha256","requestSha256","operatorIdentity","attestationId","originalPendingObligations","remainingObligations","admissionClosed","workerJoined","materialEvidencePreserved","financialReconciled","evidencePins"]);
            var id=Guid.Parse(proof["operationId"]!.GetValue<string>());var known=operations.SingleOrDefault(o=>o.Receipt.OperationId==id);var frozen=reserved.SingleOrDefault(o=>o.OperationId==id&&o.SourceCodec=="Json.FrozenBacktestingOperation.v1");
            Guid run;long generation;string payloadSha,request;string[] pending;
            if(known is not null){run=known.RunId;generation=known.Generation;payloadSha=known.OriginalPayloadSha256;request=known.Receipt.RequestSha256;pending=known.PendingObligations.ToArray();}
            else if(frozen is not null)
            {
                var source=root["reservedOperations"]!.AsArray().Single(n=>n!["operationId"]!.GetValue<string>()==id.ToString());
                var original=StrictStoreJson.Object(Convert.FromBase64String(source!["sourcePayloadBase64"]!.GetValue<string>()));var prepared=original["Prepared"]!;
                run=prepared["RunId"]!["Value"]!.GetValue<Guid>();generation=prepared["Generation"]!.GetValue<long>();payloadSha=frozen.SourcePayloadSha256;request=prepared["RequestSha256"]!.GetValue<string>();pending=["FrozenPreparedInputNotProvenAccepted"];
            }
            else throw new ControlStoreException("CONTROL.LEGACY.DISPOSITION_ORIGINAL_NOT_FOUND");
            var covered=proof["originalPendingObligations"]!.AsArray().Select(n=>n!.GetValue<string>()).ToArray();
            if(!ids.Add(id)||proof["schema"]?.GetValue<string>()!="IFM.Backtesting.LegacyDispositionResolution.v1"||proof["legacyNamespace"]?.GetValue<string>()!=scope||Guid.Parse(proof["runId"]!.GetValue<string>())!=run||proof["generation"]!.GetValue<long>()!=generation||proof["originalPayloadSha256"]?.GetValue<string>()!=payloadSha||proof["requestSha256"]?.GetValue<string>()!=request||!covered.Order(StringComparer.Ordinal).SequenceEqual(pending.Order(StringComparer.Ordinal))||proof["remainingObligations"]!.AsArray().Count!=0||proof["operatorIdentity"]!.GetValue<string>().Length is <1 or >256||proof["attestationId"]!.GetValue<string>().Length is <1 or >256||proof["admissionClosed"]?.GetValue<bool>()!=true||proof["workerJoined"]?.GetValue<bool>()!=true||proof["materialEvidencePreserved"]?.GetValue<bool>()!=true||proof["financialReconciled"]?.GetValue<bool>()!=true)throw new ControlStoreException("CONTROL.LEGACY.DISPOSITION_IDENTITY_OR_OBLIGATIONS");
            var pins=proof["evidencePins"]!.AsArray();var roles=new HashSet<string>(StringComparer.Ordinal);
            if(pins.Count is <4 or >32)throw new ControlStoreException("CONTROL.LEGACY.DISPOSITION_EVIDENCE_REQUIRED");
            foreach(var value in pins)
            {
                var pin=StrictStoreJson.Object(value!.ToJsonString(),["role","bytes","sha256","payloadBase64"]);var role=pin["role"]!.GetValue<string>();var evidence=Convert.FromBase64String(pin["payloadBase64"]!.GetValue<string>());
                if(!roles.Add(role)||evidence.Length is <2 or >131072||evidence.LongLength!=pin["bytes"]!.GetValue<long>()||StoreHash.Of(evidence)!=pin["sha256"]!.GetValue<string>())throw new ControlStoreException("CONTROL.LEGACY.DISPOSITION_EVIDENCE_HASH");
            }
            if(!new[]{"FinancialReconciliation","WriterJoin","MaterialPreservation","PendingObligationDisposition"}.All(roles.Contains))throw new ControlStoreException("CONTROL.LEGACY.DISPOSITION_EVIDENCE_REQUIRED");
            result.Add(new(id,sha,descriptor.ToJsonString(),trusted?.Contains(sha)==true));
        }
        return result.ToArray();
    }
}
