using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Security.Cryptography;
using MessagePack;
using TomasAI.IFM.Application.Backtesting.Control;
using TomasAI.IFM.Application.Backtesting.CaseControl.LegacyBridge;
using TomasAI.IFM.Application.Backtesting.CaseControl.Persistence;
using TomasAI.IFM.Domain.SystemAdmin.Shared.Backtesting.Run.Contracts;
using TomasAI.IFM.Domain.SystemAdmin.Shared.Backtesting.Run.Events.Domain;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
namespace TomasAI.IFM.Application.Backtesting.CaseControl.Persistence.UnitTests;
public sealed class LegacyInventoryUnionTests:IDisposable
{
    readonly string root=Path.Combine(Path.GetTempPath(),"ifm-legacy-union-"+Guid.NewGuid().ToString("N"));
    static string Hash(byte[] bytes)=>Convert.ToHexStringLower(SHA256.HashData(bytes));static byte[] Bytes(JsonNode node)=>Encoding.UTF8.GetBytes(node.ToJsonString());
    (JsonObject Db,JsonObject Files,JsonObject Fence,Guid Known,Guid Frozen,Guid Stop) Create()
    {
        var input=new BacktestingStartInput(Guid.NewGuid(),new(2026,11,4),new(2026,11,4),1000000,new('a',64),new('b',64));var request=BacktestingInputFingerprint.Compute(input);
        var run=new BacktestingRun{Id=new(Guid.NewGuid()),OperationId=input.OperationId,LastCommandId=input.OperationId,Generation=1,Revision=1,Stage=BacktestingRunStage.Accepted,RequestSha256=request,TargetRegistrySha256=new('c',64),EvidenceSha256=new('d',64),InfrastructureInstance="fixture"};
        var decoder=new FrozenLegacyControlDecoder();var raw=MessagePackSerializer.Serialize(run);var decoded=decoder.Decode("MessagePack.BacktestingRun.Keys0To15.v1",raw);
        var row=new JsonObject{["operationId"]=input.OperationId.ToString(),["runId"]=run.Id.Value.ToString(),["generation"]=1,["requestSha256"]=request,["stage"]="Accepted",["infrastructureInstance"]="fixture",["normalStateCanonicalSha256"]=decoded.StateCanonicalSha256,["originalPayloadBase64"]=Convert.ToBase64String(raw),["originalPayloadSha256"]=Hash(raw),["canonicalFrozenNormalReceiptJson"]=decoded.CanonicalReceiptJson};
        var e=new SystemAdminBacktestingRunAcceptedEvent{Subject=new(ActorType.Event,SystemAdminBacktestingRunAcceptedEvent.Actor,SystemAdminBacktestingRunAcceptedEvent.Verb,run.Id.Format()),CommandId=input.OperationId,EntityId=run.Id,Run=run};var eventBytes=TomasAI.IFM.Application.EventSourcing.EventLogMessagePackCodec.Shared.Serialize(e);
        var eventRow=new JsonObject{["eventName"]=e.EventName,["eventTypeName"]=e.GetType().AssemblyQualifiedName,["eventVersion"]=1,["commandId"]=input.OperationId.ToString(),["streamId"]=1,["streamRevision"]=1,["originalPayloadBase64"]=Convert.ToBase64String(eventBytes),["originalPayloadSha256"]=Hash(eventBytes)};
        var stop=Guid.NewGuid();var command=JsonSerializer.Serialize(new{commandid=stop,actorname="SystemAdminBacktestingRunCommand",commandname="StopSystemAdminBacktestingRunCommand"});
        var db=new JsonObject{["schema"]="IFM.Backtesting.LegacyControlDatabaseReadSnapshot.v1",["rowCount"]=1,["operations"]=new JsonArray(row),["controlSourceEvents"]=new JsonArray(eventRow),["controlCommandJournal"]=new JsonArray(new JsonObject{["commandId"]=stop.ToString(),["originalRowJson"]=command,["originalRowSha256"]=Hash(Encoding.UTF8.GetBytes(command))}),["allRunRowsRead"]=true,["allControlSourceAndCommandRowsRead"]=true,["controlStreamCoverageValidated"]=true,["normalCompatibilityValidated"]=true,["sourceProjectionIntegrityIssues"]=new JsonArray(),["sourceSnapshotManifestSha256"]=new string('e',64)};
        var frozen=input with{OperationId=Guid.NewGuid()};var directory=Path.Combine(root,"control","operations");Directory.CreateDirectory(directory);File.WriteAllText(Path.Combine(directory,frozen.OperationId.ToString("N")+".json"),JsonSerializer.Serialize(new{Version=1,Input=frozen,Prepared=new{OperationId=frozen.OperationId,RunId=new{Value=Guid.NewGuid()},Generation=1,RequestSha256=BacktestingInputFingerprint.Compute(frozen),TargetRegistrySha256=new string('c',64),InfrastructureInstance="fixture"}}));var files=LegacyOperationArtifactInventory.Inspect(root);
        var evidencePath=Path.Combine(root,"read-only-source-lease.json");var evidence=Encoding.UTF8.GetBytes("{\"fixtureOnly\":true}");File.WriteAllBytes(evidencePath,evidence);
        var fence=new JsonObject{["schema"]="IFM.Backtesting.LegacySourceWriterFence.v1",["legacyNamespace"]="fixture",["sourceSnapshotManifestSha256"]=new string('e',64),["sourceIdentitySha256"]=new string('f',64),["sourceSchemaSha256"]=new string('a',64),["admissionClosed"]=true,["originalSourceEngineStopped"]=true,["writerProcessesAbsent"]=true,["operatorIdentity"]="Fixture_NotActualInventory",["observationEvidenceSha256"]=Hash(evidence),["fenceKind"]="ReadOnlySourceVhdxLeaseAndStoppedOriginalEngine",["evidencePins"]=new JsonArray(new JsonObject{["path"]=evidencePath,["bytes"]=evidence.Length,["sha256"]=Hash(evidence)})};
        db["sourceSchemaJson"]="{\"fixtureSchemaOnly\":true}";db["sourceSchemaSha256"]=Hash(Encoding.UTF8.GetBytes(db["sourceSchemaJson"]!.GetValue<string>()));fence["sourceSchemaSha256"]=db["sourceSchemaSha256"]!.DeepClone();
        return(db,files,fence,input.OperationId,frozen.OperationId,stop);
    }
    JsonObject Merge(JsonObject db,JsonObject files,JsonObject fence)=>LegacyControlInventoryUnion.Build(Bytes(db),Bytes(files),Bytes(fence),Hash(Bytes(fence)),"fixture","component-fixture");
    [Fact]public void Full_union_preserves_original_receipt_reserves_unaccepted_and_Stop_ids_and_keeps_financial_closure_unknown()
    {
        var f=Create();var report=Merge(f.Db,f.Files,f.Fence);var inventory=LegacyControlInventory.Parse(Bytes(report["inventory"]!),new FrozenLegacyControlDecoder());Assert.True(inventory.Complete);Assert.Single(inventory.Operations);Assert.True(inventory.Operations[0].BlocksFreshStart);Assert.False(inventory.Operations[0].ClosureEvidenceVerified);Assert.Equal(2,inventory.ReservedOperations.Count);Assert.Contains(inventory.ReservedOperations,r=>r.OperationId==f.Frozen);Assert.Contains(inventory.ReservedOperations,r=>r.OperationId==f.Stop);
        var store=VersionedControlStore.Open(Path.Combine(root,"new-control"),inventory);Assert.Equal(inventory.Operations[0].Receipt,store.FindOperation(f.Known,"IFM.Backtesting.Input.v1",inventory.Operations[0].Receipt.RequestSha256));foreach(var id in new[]{f.Frozen,f.Stop})Assert.Equal("CONTROL.LEGACY.RESERVED_OPERATION_UNSUPPORTED",Assert.Throws<ControlStoreException>(()=>store.FindOperation(id,"IFM.Backtesting.SubmittedRequest.v2",new('a',64))).Code);
    }
    [Fact]public void Unknown_tail_or_unqualified_stream_coverage_cannot_become_Complete(){var f=Create();f.Db["controlStreamCoverageValidated"]=false;Assert.Throws<InvalidDataException>(()=>Merge(f.Db,f.Files,f.Fence));}
    [Fact]public void Missing_accepted_source_does_not_turn_projection_into_original_acceptance(){var f=Create();f.Db["controlSourceEvents"]=new JsonArray();Assert.Throws<InvalidDataException>(()=>Merge(f.Db,f.Files,f.Fence));}
    [Fact]public void Original_receipt_bytes_cannot_be_changed_even_if_export_claims_compatibility(){var f=Create();f.Db["operations"]![0]!["originalPayloadSha256"]=new string('a',64);Assert.Throws<InvalidDataException>(()=>Merge(f.Db,f.Files,f.Fence));}
    [Fact]public void Retained_files_are_rehashed_at_union_time(){var f=Create();File.AppendAllText(f.Files["operations"]![0]!["frozenOperation"]!["path"]!.GetValue<string>()," ");Assert.Throws<InvalidDataException>(()=>Merge(f.Db,f.Files,f.Fence));}
    [Fact]public void Writer_fence_is_separately_trusted_and_observation_bytes_are_pinned(){var f=Create();Assert.Throws<InvalidDataException>(()=>LegacyControlInventoryUnion.Build(Bytes(f.Db),Bytes(f.Files),Bytes(f.Fence),new string('0',64),"fixture","1"));File.AppendAllText(f.Fence["evidencePins"]![0]!["path"]!.GetValue<string>()," ");Assert.Throws<InvalidDataException>(()=>Merge(f.Db,f.Files,f.Fence));}
    [Fact]public void Unsupported_journal_tail_fails_even_when_report_claims_compatibility(){var f=Create();f.Db["controlSourceEvents"]![0]!["eventName"]="UnknownFutureControlEvent";Assert.Throws<ControlStoreException>(()=>Merge(f.Db,f.Files,f.Fence));}
    [Fact]public void Frozen_reservation_requires_actual_normal_fingerprint_not_just_operation_id(){var f=Create();var row=f.Files["operations"]![0]!;var path=row["frozenOperation"]!["path"]!.GetValue<string>();var raw=JsonNode.Parse(File.ReadAllBytes(path))!;raw["Prepared"]!["RequestSha256"]=new string('9',64);Assert.Throws<ControlStoreException>(()=>new FrozenLegacyControlDecoder().DecodeFrozenOperationId(Bytes(raw)));}
    [Fact]public void Frozen_only_unknown_effects_block_new_Start_without_inventing_original_accepted_receipt(){var f=Create();f.Db["operations"]=new JsonArray();f.Db["rowCount"]=0;f.Db["controlSourceEvents"]=new JsonArray();var report=Merge(f.Db,f.Files,f.Fence);var inventory=LegacyControlInventory.Parse(Bytes(report["inventory"]!),new FrozenLegacyControlDecoder());Assert.Empty(inventory.Operations);Assert.True(inventory.Complete);var store=VersionedControlStore.Open(Path.Combine(root,"guard"),inventory);Assert.Equal("CONTROL.LEGACY.UNRESOLVED_OWNERSHIP_OR_OBLIGATION",Assert.Throws<ControlStoreException>(store.RequireFreshStartAllowed).Code);}
    public void Dispose(){if(Directory.Exists(root))Directory.Delete(root,true);}
}
