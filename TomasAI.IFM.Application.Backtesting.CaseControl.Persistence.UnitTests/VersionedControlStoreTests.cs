using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using TomasAI.IFM.Application.Backtesting.CaseControl.Persistence;
namespace TomasAI.IFM.Application.Backtesting.CaseControl.Persistence.UnitTests;
public sealed class VersionedControlStoreTests:IDisposable
{
    readonly string root=Path.Combine(Path.GetTempPath(),"ifm-w03-fixture-"+Guid.NewGuid().ToString("N"));
    static readonly string Hash=new('a',64);
    internal static JsonObject Export(string stage="Failed",bool complete=true,bool joined=true,bool closed=true,bool preserved=true,bool pending=false)
    {
        var op=Guid.NewGuid();var run=Guid.NewGuid();var receipt=JsonSerializer.Serialize(new{runId=run,operationId=op,generation=1,revision=1,stage,requestSha256=Hash,targetRegistrySha256=Hash,evidenceSha256=Hash,detail="fixture-only original",acceptedAtUtc=DateTimeOffset.UnixEpoch,updatedAtUtc=DateTimeOffset.UnixEpoch,isTerminal=stage is "Failed" or "Stopped" or "Completed"});var bytes=Encoding.UTF8.GetBytes(receipt);
        return new JsonObject{["schema"]="IFM.Backtesting.LegacyControlInventory.v1",["version"]=1,["scope"]="isolated-fixture-control",["coverage"]=complete?"Complete":"Incomplete",["exportRevision"]="fixture1",["sourceSchemaSha256"]=Hash,["sourceSnapshotSha256"]=Hash,["writerAdmissionClosed"]=true,["operations"]=new JsonArray(new JsonObject{["operationId"]=op.ToString(),["runId"]=run.ToString(),["generation"]=1,["fingerprintAlgorithm"]="IFM.Backtesting.Input.v1",["requestSha256"]=Hash,["receiptJson"]=receipt,["originalPayloadBase64"]=Convert.ToBase64String(bytes),["originalPayloadSha256"]=Convert.ToHexStringLower(SHA256.HashData(bytes)),["stage"]=stage,["codec"]="Json.BacktestingRunReceipt.v1",["workerJoined"]=joined,["admissionClosed"]=closed,["materialEvidencePreserved"]=preserved,["pendingObligations"]=pending?new JsonArray("accepted-order-response-beyond-final-cut"):new JsonArray()})};
    }
    static LegacyControlInventory Inventory(JsonObject? source=null)=>LegacyControlInventory.Parse(Encoding.UTF8.GetBytes((source??Export()).ToJsonString()));
    static string Code(Action action)=>Assert.Throws<ControlStoreException>(action).Code;
    [Theory][InlineData("Failed")][InlineData("Stopped")][InlineData("Completed")]
    public void Legacy_identical_retry_returns_unchanged_original_without_sources_or_new_attempt(string stage)
    {
        var inventory=Inventory(Export(stage));var original=inventory.ReadBytes();var store=VersionedControlStore.Open(root,inventory);var op=inventory.Operations.Single().Receipt;
        Assert.Equal(op,store.FindOperation(op.OperationId,op.FingerprintAlgorithm,op.RequestSha256));Assert.Empty(store.Read().Operations);Assert.Equal(original,inventory.ReadBytes());
        Assert.Equal("CONTROL.OPERATION.CONFLICT",Code(()=>store.FindOperation(op.OperationId,op.FingerprintAlgorithm,new string('b',64))));
    }
    [Fact]public void Empty_new_namespace_does_not_forget_unexported_legacy_operations()
    {
        var store=VersionedControlStore.Open(root,LegacyControlInventory.Incomplete("actual-export-unavailable"));
        Assert.Equal("CONTROL.LEGACY.COVERAGE_INCOMPLETE",Code(()=>store.FindOperation(Guid.NewGuid(),"IFM.Backtesting.SubmittedRequest.v2",Hash)));
        Assert.Equal("CONTROL.LEGACY.COVERAGE_INCOMPLETE",Code(store.RequireFreshStartAllowed));
    }
    [Theory][InlineData("Replaying",true,true,true,false)][InlineData("Stopped",false,true,true,false)][InlineData("Failed",true,false,true,false)][InlineData("Completed",true,true,false,false)][InlineData("Stopped",true,true,true,true)]
    public void Legacy_pending_unjoined_unclosed_or_unpreserved_records_block_fresh_start(string stage,bool joined,bool closed,bool preserved,bool pending)
    {
        var inventory=Inventory(Export(stage,joined:joined,closed:closed,preserved:preserved,pending:pending));var store=VersionedControlStore.Open(root,inventory);
        Assert.Equal("CONTROL.LEGACY.UNRESOLVED_OWNERSHIP_OR_OBLIGATION",Code(store.RequireFreshStartAllowed));Assert.NotNull(store.FindOperation(inventory.Operations[0].Receipt.OperationId,"IFM.Backtesting.Input.v1",Hash));
    }
    [Fact]public void Exclusive_controller_epoch_fences_replaced_owner_and_preserves_attempt_generation()
    {
        var inventory=Inventory();var store=VersionedControlStore.Open(root,inventory);var first=store.AcquireOwner(Guid.NewGuid(),0);
        Assert.Equal("CONTROL.OWNER.UNAVAILABLE",Code(()=>store.AcquireOwner(Guid.NewGuid(),1)));
        var snapshot=store.Commit(first,store.Read().Revision,new JsonObject{["runId"]="same-attempt",["generation"]=7});first.Dispose();
        using var second=store.AcquireOwner(Guid.NewGuid(),1);Assert.Equal(2,second.Epoch);Assert.Equal(7,store.Read().State["generation"]!.GetValue<int>());
        Assert.Equal("CONTROL.OWNER.FENCED",Code(()=>store.RequireCurrent(first)));Assert.Equal("CONTROL.STORE.STALE_REVISION",Code(()=>store.Commit(second,snapshot.Revision,new JsonObject())));
    }
    [Fact]public void Durable_operation_receipt_is_atomic_immutable_and_survives_reopen()
    {
        var inventory=Inventory();var store=VersionedControlStore.Open(root,inventory);using(var owner=store.AcquireOwner(Guid.NewGuid(),0))
        {
            var receipt=new StoredOperationReceipt(Guid.NewGuid(),"IFM.Backtesting.SubmittedRequest.v2",Hash,"{\"accepted\":true}");var state=store.Commit(owner,store.Read().Revision,new JsonObject{["generation"]=3},receipt);
            Assert.Equal(receipt,store.FindOperation(receipt.OperationId,receipt.FingerprintAlgorithm,Hash));
            Assert.Equal("CONTROL.OPERATION.ALREADY_RECORDED",Code(()=>store.Commit(owner,state.Revision,new JsonObject(),receipt)));
        }
        var reopened=VersionedControlStore.Open(root,inventory);Assert.Single(reopened.Read().Operations);Assert.Equal(3,reopened.Read().State["generation"]!.GetValue<int>());
    }
    [Theory][InlineData(ControlStoreCrashPoint.AfterInventoryWrite)][InlineData(ControlStoreCrashPoint.AfterSnapshotWrite)][InlineData(ControlStoreCrashPoint.BeforeHeadReplace)]
    public void Crash_during_additive_upgrade_keeps_old_head_and_original_receipts(ControlStoreCrashPoint point)
    {
        var original=Export(complete:false);var old=Inventory(original);var store=VersionedControlStore.Open(root,old);long epoch;
        using(var owner=store.AcquireOwner(Guid.NewGuid(),0)){epoch=owner.Epoch;}
        var complete=(JsonObject)original.DeepClone();complete["coverage"]="Complete";var upgraded=Inventory(complete);var armed=false;
        var crashing=VersionedControlStore.Open(root,old,p=>{if(armed&&p==point)throw new IOException("injected-crash");});
        using(var owner=crashing.AcquireOwner(Guid.NewGuid(),epoch)){armed=true;Assert.Throws<IOException>(()=>crashing.UpgradeInventory(owner,crashing.Read().Revision,upgraded));}
        var recovered=VersionedControlStore.Open(root,old);Assert.Equal(old.Sha256,recovered.Read().LegacyInventorySha256);Assert.Equal(old.ReadBytes(),File.ReadAllBytes(Path.Combine(root,"inventories",old.Sha256+".json")));
        using(var owner=recovered.AcquireOwner(Guid.NewGuid(),recovered.Read().Epoch))recovered.UpgradeInventory(owner,recovered.Read().Revision,upgraded);
        Assert.Equal(upgraded.Sha256,VersionedControlStore.Open(root,upgraded).Read().LegacyInventorySha256);
    }
    [Fact]public void Crash_after_atomic_head_commit_recovers_new_inventory_without_replaying_operation()
    {
        var source=Export(complete:false);var old=Inventory(source);var store=VersionedControlStore.Open(root,old);using(var owner=store.AcquireOwner(Guid.NewGuid(),0)){}
        var next=(JsonObject)source.DeepClone();next["coverage"]="Complete";var updated=Inventory(next);var armed=false;
        var failing=VersionedControlStore.Open(root,old,p=>{if(armed&&p==ControlStoreCrashPoint.AfterHeadReplace)throw new IOException("lost-ack");});
        using(var owner=failing.AcquireOwner(Guid.NewGuid(),1)){armed=true;Assert.Throws<IOException>(()=>failing.UpgradeInventory(owner,failing.Read().Revision,updated));}
        Assert.Equal(updated.Sha256,VersionedControlStore.Open(root,updated).Read().LegacyInventorySha256);
    }
    [Fact]public void Unsupported_formats_and_forged_reply_cannot_promote_original_failed_receipt()
    {
        var source=Export();source["version"]=2;Assert.Equal("CONTROL.LEGACY.UNSUPPORTED_FORMAT",Code(()=>Inventory(source)));
        source=Export();var forged=JsonNode.Parse(source["operations"]![0]!["receiptJson"]!.GetValue<string>())!;forged["runId"]="00000000-0000-0000-0000-000000000001";forged["operationId"]="00000000-0000-0000-0000-000000000002";forged["stage"]="Completed";source["operations"]![0]!["receiptJson"]=forged.ToJsonString();
        Assert.Equal("CONTROL.LEGACY.RECEIPT_PAYLOAD_MISMATCH",Code(()=>Inventory(source)));
    }
    [Theory][InlineData("duplicate")][InlineData("unknown")][InlineData("alias")]
    public void Persisted_legacy_JSON_rejects_duplicate_unknown_or_ambiguous_fields(string kind)
    {
        var source=Export();var json=source.ToJsonString();if(kind=="duplicate")json=json.Insert(1,"\"version\":999,");
        else if(kind=="unknown")source["unexpected"]=true;
        else {var row=source["operations"]![0]!;var receipt=JsonNode.Parse(row["receiptJson"]!.GetValue<string>())!.AsObject();receipt["Stage"]="Failed";row["receiptJson"]=receipt.ToJsonString();}
        var bytes=Encoding.UTF8.GetBytes(kind=="duplicate"?json:source.ToJsonString());Assert.Throws<ControlStoreException>(()=>LegacyControlInventory.Parse(bytes));
    }
    [Fact]public void Missing_durable_head_cannot_make_a_previous_operation_appear_new()
    {
        var inventory=Inventory();var store=VersionedControlStore.Open(root,inventory);using(var owner=store.AcquireOwner(Guid.NewGuid(),0))store.Commit(owner,store.Read().Revision,new JsonObject(),new(Guid.NewGuid(),"IFM.Backtesting.SubmittedRequest.v2",Hash,"{}"));
        File.Delete(Path.Combine(root,"head.json"));Assert.Equal("CONTROL.STORE.HEAD_MISSING",Code(()=>VersionedControlStore.Open(root,inventory)));
    }
    [Fact]public void Unknown_fields_and_duplicate_head_properties_fail_closed_without_reset()
    {
        var inventory=Inventory();_=VersionedControlStore.Open(root,inventory);var path=Path.Combine(root,"head.json");var original=File.ReadAllText(path);File.WriteAllText(path,original.Insert(1,"\"Version\":99,"));
        Assert.Equal("CONTROL.STORE.DUPLICATE_JSON_FIELD",Code(()=>VersionedControlStore.Open(root,inventory)));File.WriteAllText(path,original.Insert(1,"\"Unknown\":99,"));
        Assert.Equal("CONTROL.STORE.UNKNOWN_FIELD",Code(()=>VersionedControlStore.Open(root,inventory)));
    }
    [Fact]public void Forged_reply_detail_or_revision_cannot_replace_original_HTTP_receipt()
    {
        var source=Export();var row=source["operations"]![0]!;var reply=JsonNode.Parse(row["receiptJson"]!.GetValue<string>())!;reply["revision"]=999;reply["detail"]="promoted";row["receiptJson"]=reply.ToJsonString();
        Assert.Equal("CONTROL.LEGACY.RECEIPT_PAYLOAD_MISMATCH",Code(()=>Inventory(source)));
    }
    static (JsonObject Export,string Hash) WithClosureAttestation()
    {
        var source=Export();var row=source["operations"]![0]!;
        var attestation=new JsonObject{["schema"]="IFM.Backtesting.LegacyClosureAttestation.v1",["legacyNamespace"]="isolated-fixture-control",["runId"]=row["runId"]!.DeepClone(),["generation"]=1,["originalPayloadSha256"]=row["originalPayloadSha256"]!.DeepClone(),["operatorIdentity"]="FixtureOperatorOnly",["attestationId"]="synthetic-closure-fixture",["admissionClosed"]=true,["workerJoined"]=true,["materialEvidencePreserved"]=true,["pendingObligations"]=new JsonArray()};
        var bytes=Encoding.UTF8.GetBytes(attestation.ToJsonString());var hash=Convert.ToHexStringLower(SHA256.HashData(bytes));row["closureEvidence"]=new JsonObject{["schemaId"]="Json.LegacyClosureAttestation.v1",["bytes"]=bytes.Length,["sha256"]=hash,["payloadBase64"]=Convert.ToBase64String(bytes)};return(source,hash);
    }
    [Fact]public void Terminal_exporter_booleans_alone_do_not_prove_legacy_closure()
    {
        var inventory=Inventory(Export("Completed"));var store=VersionedControlStore.Open(root,inventory);Assert.Equal("CONTROL.LEGACY.UNRESOLVED_OWNERSHIP_OR_OBLIGATION",Code(store.RequireFreshStartAllowed));
    }
    [Fact]public void Inline_attestation_without_external_operator_trust_cannot_unblock_legacy_reset()
    {
        var proof=WithClosureAttestation();var inventory=Inventory(proof.Export);Assert.False(inventory.Operations[0].ClosureEvidenceVerified);
        Assert.Equal("CONTROL.LEGACY.UNRESOLVED_OWNERSHIP_OR_OBLIGATION",Code(VersionedControlStore.Open(root,inventory).RequireFreshStartAllowed));
    }
    [Fact]public void Independently_trusted_exact_closure_pin_is_scoped_and_durably_bound_to_admission_policy()
    {
        var proof=WithClosureAttestation();var bytes=Encoding.UTF8.GetBytes(proof.Export.ToJsonString());var original=LegacyControlInventory.Parse(bytes);var trusted=LegacyControlInventory.Parse(bytes,trustedClosureAttestationSha256s:new HashSet<string>{proof.Hash});
        Assert.True(trusted.Operations[0].ClosureEvidenceVerified);Assert.Equal(original.Sha256,trusted.Sha256);Assert.NotEqual(original.AdmissionPolicySha256,trusted.AdmissionPolicySha256);
        var store=VersionedControlStore.Open(root,original);Assert.Equal("CONTROL.LEGACY.INVENTORY_PIN_MISMATCH",Code(()=>VersionedControlStore.Open(root,trusted)));
        using(var owner=store.AcquireOwner(Guid.NewGuid(),0))store.UpgradeInventory(owner,store.Read().Revision,trusted);
        VersionedControlStore.Open(root,trusted).RequireFreshStartAllowed();
        var row=proof.Export["operations"]![0]!;var descriptor=row["closureEvidence"]!;var witness=JsonNode.Parse(Convert.FromBase64String(descriptor["payloadBase64"]!.GetValue<string>()))!;witness["legacyNamespace"]="foreign";var wrong=Encoding.UTF8.GetBytes(witness.ToJsonString());descriptor["payloadBase64"]=Convert.ToBase64String(wrong);descriptor["bytes"]=wrong.Length;descriptor["sha256"]=Convert.ToHexStringLower(SHA256.HashData(wrong));Assert.Equal("CONTROL.LEGACY.CLOSURE_IDENTITY_OR_DISPOSITION",Code(()=>Inventory(proof.Export)));
    }
    [Fact]public async Task Same_owner_parallel_reads_and_commits_serialize_without_turning_Stop_into_storage_failure()
    {
        var inventory=Inventory();var store=VersionedControlStore.Open(root,inventory);var second=VersionedControlStore.Open(root,inventory);using var owner=store.AcquireOwner(Guid.NewGuid(),0);
        using var start=new ManualResetEventSlim();var readers=Enumerable.Range(0,6).Select(_=>Task.Run(()=>{start.Wait();for(var i=0;i<100;i++){store.RequireCurrent(owner);second.Read();}})).ToArray();
        var writer=Task.Run(()=>{start.Wait();for(var i=0;i<80;i++)store.Commit(owner,store.Read().Revision,new JsonObject{["sequence"]=i});});start.Set();await Task.WhenAll(readers.Append(writer));Assert.Equal(79,store.Read().State["sequence"]!.GetValue<int>());
    }
    [Fact]public async Task Short_foreign_file_lock_contention_waits_within_finite_physical_budget()
    {
        var inventory=Inventory();var store=VersionedControlStore.Open(root,inventory);using var owner=store.AcquireOwner(Guid.NewGuid(),0);
        using var locked=new FileStream(Path.Combine(root,"mutation.lock"),FileMode.Open,FileAccess.ReadWrite,FileShare.None);var read=Task.Run(()=>store.RequireCurrent(owner));await Task.Delay(80);locked.Dispose();await read.WaitAsync(TimeSpan.FromSeconds(3));
    }
    [Theory][InlineData("snapshots")][InlineData("inventories")]
    public void Existing_child_junction_cannot_redirect_initial_inventory_or_snapshot_write(string child)
    {
        var outside=root+"-outside";Directory.CreateDirectory(root);Directory.CreateDirectory(outside);File.WriteAllText(Path.Combine(outside,"marker.txt"),"untouched");
        var link=Path.Combine(root,child);var command=new System.Diagnostics.ProcessStartInfo("cmd.exe"){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};foreach(var argument in new[]{"/c","mklink","/J",link,outside})command.ArgumentList.Add(argument);
        using(var process=System.Diagnostics.Process.Start(command)!){process.WaitForExit();Assert.Equal(0,process.ExitCode);}
        try{Assert.Equal("CONTROL.STORE.REPARSE_POINT",Code(()=>VersionedControlStore.Open(root,Inventory())));Assert.Equal(new[]{"marker.txt"},Directory.EnumerateFiles(outside).Select(Path.GetFileName));Assert.Equal("untouched",File.ReadAllText(Path.Combine(outside,"marker.txt")));}
        finally{Directory.Delete(link);Directory.Delete(outside,true);}
    }
    [Fact]public void Truncated_five_field_legacy_receipt_is_not_a_supported_complete_JSON_codec()
    {
        var source=Export();var row=source["operations"]![0]!;var original=JsonNode.Parse(row["receiptJson"]!.GetValue<string>())!.AsObject();foreach(var field in new[]{"revision","targetRegistrySha256","evidenceSha256","detail","acceptedAtUtc","updatedAtUtc","isTerminal"})original.Remove(field);
        var bytes=Encoding.UTF8.GetBytes(original.ToJsonString());row["receiptJson"]=original.ToJsonString();row["originalPayloadBase64"]=Convert.ToBase64String(bytes);row["originalPayloadSha256"]=Convert.ToHexStringLower(SHA256.HashData(bytes));Assert.Equal("CONTROL.LEGACY.RECEIPT_FIELD_MISSING",Code(()=>Inventory(source)));
    }
    public void Dispose(){if(Directory.Exists(root))Directory.Delete(root,true);}
}

