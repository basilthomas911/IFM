using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Security.Cryptography;
using TomasAI.IFM.Application.Backtesting.CaseControl.Persistence;
using TomasAI.IFM.Application.Backtesting.CaseControl.LegacyBridge;
namespace TomasAI.IFM.Application.Backtesting.CaseControl.Persistence.UnitTests;
public sealed class LegacyOperationReservationTests:IDisposable
{
    readonly string directory=Path.Combine(Path.GetTempPath(),"ifm-legacy-reservation-fixture-"+Guid.NewGuid().ToString("N"));static readonly string Hash=new('a',64);
    static JsonObject Export(Guid id)
    {
        var export=VersionedControlStoreTests.Export();export["operations"]=new JsonArray();var payload=Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new{commandid=id,actorname="SystemAdminBacktestingRunCommand",commandname="StopSystemAdminBacktestingRunCommand",commandstatus="Completed"}));
        export["reservedOperations"]=new JsonArray(new JsonObject{["operationId"]=id.ToString(),["sourceCodec"]="Json.ControlCommandLogRow.v1",["sourcePayloadSha256"]=Convert.ToHexStringLower(SHA256.HashData(payload)),["sourcePayloadBase64"]=Convert.ToBase64String(payload),["reason"]="HistoricalControlCommandId"});return export;
    }
    static LegacyControlInventory Parse(JsonObject export)=>LegacyControlInventory.Parse(Encoding.UTF8.GetBytes(export.ToJsonString()));
    [Theory][InlineData("IFM.Backtesting.Input.v1")][InlineData("IFM.Backtesting.SubmittedRequest.v2")]
    public void Legacy_Stop_and_internal_command_ids_never_become_new_Start_even_with_unknown_fingerprint(string algorithm)
    {
        var id=Guid.NewGuid();var inventory=Parse(Export(id));var store=VersionedControlStore.Open(directory,inventory);Assert.Equal("CONTROL.LEGACY.RESERVED_OPERATION_UNSUPPORTED",Assert.Throws<ControlStoreException>(()=>store.FindOperation(id,algorithm,Hash)).Code);
        using var owner=store.AcquireOwner(Guid.NewGuid(),0);Assert.Equal("CONTROL.OPERATION.ALREADY_RECORDED",Assert.Throws<ControlStoreException>(()=>store.Commit(owner,store.Read().Revision,new JsonObject(),new(id,algorithm,Hash,"{}"))).Code);Assert.Empty(store.Read().Operations);
    }
    [Fact]public void Existing_exact_legacy_receipt_has_precedence_over_reservation_and_changed_payload_still_conflicts()
    {
        var original=VersionedControlStoreTests.Export();var id=Guid.Parse(original["operations"]![0]!["operationId"]!.GetValue<string>());original["reservedOperations"]=Export(id)["reservedOperations"]!.DeepClone();var inventory=Parse(original);var store=VersionedControlStore.Open(directory,inventory);
        Assert.Equal(inventory.Operations[0].Receipt,store.FindOperation(id,"IFM.Backtesting.Input.v1",Hash));Assert.Equal("CONTROL.OPERATION.CONFLICT",Assert.Throws<ControlStoreException>(()=>store.FindOperation(id,"IFM.Backtesting.Input.v1",new string('b',64))).Code);
    }
    [Fact]public void Reservation_original_hash_and_operation_identity_are_verified()
    {
        var source=Export(Guid.NewGuid());source["reservedOperations"]![0]!["sourcePayloadSha256"]=Hash;Assert.Throws<ControlStoreException>(()=>Parse(source));source=Export(Guid.NewGuid());source["reservedOperations"]![0]!["operationId"]=Guid.NewGuid().ToString();Assert.Equal("CONTROL.LEGACY.RESERVATION_SOURCE_IDENTITY",Assert.Throws<ControlStoreException>(()=>Parse(source)).Code);
    }
    [Fact]public void Upgrade_cannot_forget_or_rewrite_an_old_reserved_operation()
    {
        var source=Export(Guid.NewGuid());var inventory=Parse(source);var store=VersionedControlStore.Open(directory,inventory);using var owner=store.AcquireOwner(Guid.NewGuid(),0);var newer=(JsonObject)source.DeepClone();newer["reservedOperations"]=new JsonArray();Assert.Equal("CONTROL.LEGACY.UPGRADE_WOULD_REWRITE_ORIGINALS",Assert.Throws<ControlStoreException>(()=>store.UpgradeInventory(owner,store.Read().Revision,Parse(newer))).Code);
    }
    [Fact]public void Actual_retained_control_stream_decodes_with_normal_envelope_codec_without_catalog_or_closure_assumptions()
    {
        var file="E:/IFM/Backtesting/qualification/20261206/control-stream35-readonly-v1.json";var original=File.ReadAllBytes(file);var rows=JsonNode.Parse(original)!.AsArray();Assert.Equal(3,rows.Count);var decoder=new FrozenLegacyControlDecoder();
        foreach(var row in rows){var eventName=row!["EventName"]!.GetValue<string>();var payload=Convert.FromBase64String(row["PayloadBase64"]!.GetValue<string>());var result=decoder.DecodeControlEvent(eventName,row["StreamVersion"]!.GetValue<long>(),payload);Assert.Equal(Guid.Parse(row["CommandId"]!.GetValue<string>()),result.CommandId);Assert.Equal(row["StreamVersion"]!.GetValue<long>(),result.Revision);Assert.Equal(result.CommandId,decoder.DecodeControlEventOperationId(eventName,payload));}
        Assert.Equal(original,File.ReadAllBytes(file));
    }
    [Fact]public void Retained_original_event_cannot_be_relabelled_as_a_different_control_transition_or_assembly()
    {
        var rows=JsonNode.Parse(File.ReadAllBytes("E:/IFM/Backtesting/qualification/20261206/control-stream35-readonly-v1.json"))!.AsArray();var row=rows[0]!;var payload=Convert.FromBase64String(row["PayloadBase64"]!.GetValue<string>());var decoder=new FrozenLegacyControlDecoder();
        Assert.Throws<ControlStoreException>(()=>decoder.DecodeControlEvent("SystemAdminBacktestingRunFailedEvent",1,payload));Assert.Throws<ControlStoreException>(()=>decoder.DecodeControlEvent(row["EventName"]!.GetValue<string>(),1,payload,"Foreign.Assembly.Type"));
    }
    public void Dispose(){if(Directory.Exists(directory))Directory.Delete(directory,true);}
}
