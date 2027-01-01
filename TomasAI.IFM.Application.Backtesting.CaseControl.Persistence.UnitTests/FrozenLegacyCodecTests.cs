using System.Text;
using System.Text.Json;
using MessagePack;
using TomasAI.IFM.Application.Backtesting.Control;
using TomasAI.IFM.Application.Backtesting.CaseControl.LegacyBridge;
using TomasAI.IFM.Application.Backtesting.CaseControl.Persistence;
using TomasAI.IFM.Domain.SystemAdmin.Shared.Backtesting.Run.Contracts;
namespace TomasAI.IFM.Application.Backtesting.CaseControl.Persistence.UnitTests;
public sealed class FrozenLegacyCodecTests
{
    [Theory][InlineData(BacktestingRunStage.Failed)][InlineData(BacktestingRunStage.Stopped)][InlineData(BacktestingRunStage.Completed)][InlineData(BacktestingRunStage.Replaying)]
    public void Actual_frozen_MessagePack_keyed_contract_preserves_stage_and_operation(BacktestingRunStage stage)
    {
        var original=new BacktestingRun{Id=new(Guid.NewGuid()),OperationId=Guid.NewGuid(),Generation=3,Revision=7,RequestSha256=new('a',64),Stage=stage};var bytes=MessagePackSerializer.Serialize(original);
        var receipt=new FrozenLegacyControlDecoder().Decode("MessagePack.BacktestingRun.Keys0To15.v1",bytes);
        Assert.Equal(original.OperationId,receipt.OperationId);Assert.Equal(original.Id.Value,receipt.RunId);Assert.Equal(stage.ToString(),receipt.Stage);Assert.Equal(3,receipt.Generation);
        Assert.Throws<ControlStoreException>(()=>new FrozenLegacyControlDecoder().Decode("MessagePack.BacktestingRun.Keys0To15.v1",bytes.Concat(new byte[]{0}).ToArray()));
    }
    [Fact]public void Unsupported_numeric_key_array_version_is_not_silently_accepted()
    {
        Assert.Throws<ControlStoreException>(()=>new FrozenLegacyControlDecoder().Decode("MessagePack.BacktestingRun.Keys0To15.v1",new byte[]{0x90}));
    }
    [Fact]public void Legacy_start_fingerprint_uses_actual_frozen_algorithm_without_sources()
    {
        var input=new BacktestingStartInput(Guid.NewGuid(),new(2026,11,4),new(2026,11,4),1000000,new('a',64),new('b',64));var bytes=JsonSerializer.SerializeToUtf8Bytes(input,new JsonSerializerOptions(JsonSerializerDefaults.Web));
        var actual=FrozenLegacyControlDecoder.ReadLegacyStartFingerprint(bytes);Assert.Equal(input.OperationId,actual.OperationId);Assert.Equal(BacktestingInputFingerprint.Compute(input),actual.RequestSha256);
        var changed=JsonSerializer.SerializeToUtf8Bytes(input with{InitialCapitalUsd=1000001},new JsonSerializerOptions(JsonSerializerDefaults.Web));Assert.NotEqual(actual.RequestSha256,FrozenLegacyControlDecoder.ComputeLegacyStartFingerprint(changed));
    }
    [Theory][InlineData("operationId")][InlineData("OperationId")][InlineData("unknown")]
    public void Legacy_start_duplicate_alias_and_unknown_fields_are_rejected(string key)
    {
        var input=new BacktestingStartInput(Guid.NewGuid(),new(2026,11,4),new(2026,11,4),1000000,new('a',64),new('b',64));var json=JsonSerializer.Serialize(input,new JsonSerializerOptions(JsonSerializerDefaults.Web));json=json.Insert(1,"\""+key+"\":\""+Guid.NewGuid()+"\",");
        Assert.Throws<ControlStoreException>(()=>FrozenLegacyControlDecoder.ComputeLegacyStartFingerprint(Encoding.UTF8.GetBytes(json)));
    }
    [Fact]public void Full_export_decodes_actual_MessagePack_and_rejects_forged_HTTP_revision()
    {
        var original=new BacktestingRun{Id=new(Guid.NewGuid()),OperationId=Guid.NewGuid(),Generation=1,Revision=8,RequestSha256=new('a',64),TargetRegistrySha256=new('b',64),EvidenceSha256=new('c',64),Detail="original failed remains failed",Stage=BacktestingRunStage.Failed};
        var bytes=MessagePackSerializer.Serialize(original);var decoder=new FrozenLegacyControlDecoder();var decoded=decoder.Decode("MessagePack.BacktestingRun.Keys0To15.v1",bytes);
        var row=new System.Text.Json.Nodes.JsonObject{["operationId"]=original.OperationId.ToString(),["runId"]=original.Id.Value.ToString(),["generation"]=1,["fingerprintAlgorithm"]="IFM.Backtesting.Input.v1",["requestSha256"]=original.RequestSha256,["receiptJson"]=decoded.CanonicalReceiptJson,["originalPayloadBase64"]=Convert.ToBase64String(bytes),["originalPayloadSha256"]=Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(bytes)),["stage"]="Failed",["codec"]="MessagePack.BacktestingRun.Keys0To15.v1",["workerJoined"]=false,["admissionClosed"]=false,["materialEvidencePreserved"]=false,["pendingObligations"]=new System.Text.Json.Nodes.JsonArray()};
        var export=new System.Text.Json.Nodes.JsonObject{["schema"]="IFM.Backtesting.LegacyControlInventory.v1",["version"]=1,["scope"]="fixture",["coverage"]="Incomplete",["exportRevision"]="1",["operations"]=new System.Text.Json.Nodes.JsonArray(row)};
        var accepted=LegacyControlInventory.Parse(Encoding.UTF8.GetBytes(export.ToJsonString()),decoder);Assert.Equal(decoded.CanonicalReceiptJson,accepted.Operations[0].Receipt.ReplyJson);Assert.True(accepted.Operations[0].BlocksFreshStart);
        var changed=System.Text.Json.Nodes.JsonNode.Parse(row["receiptJson"]!.GetValue<string>())!;changed["revision"]=999;row["receiptJson"]=changed.ToJsonString();Assert.Equal("CONTROL.LEGACY.RECEIPT_PAYLOAD_MISMATCH",Assert.Throws<ControlStoreException>(()=>LegacyControlInventory.Parse(Encoding.UTF8.GetBytes(export.ToJsonString()),decoder)).Code);
    }

    [Fact]public void Full_normal_state_hash_detects_changed_internal_command_fence_hidden_from_HTTP_receipt()
    {
        var original=new BacktestingRun{Id=new(Guid.NewGuid()),OperationId=Guid.NewGuid(),Generation=1,Revision=8,RequestSha256=new('a',64),TargetRegistrySha256=new('b',64),EvidenceSha256=new('c',64),InfrastructureInstance="fixture",Stage=BacktestingRunStage.Failed,LastCommandId=Guid.NewGuid()};var decoder=new FrozenLegacyControlDecoder();
        var first=decoder.Decode("MessagePack.BacktestingRun.Keys0To15.v1",MessagePackSerializer.Serialize(original));var changed=decoder.Decode("MessagePack.BacktestingRun.Keys0To15.v1",MessagePackSerializer.Serialize(original with{LastCommandId=Guid.NewGuid()}));
        Assert.Equal(first.CanonicalReceiptJson,changed.CanonicalReceiptJson);Assert.NotEqual(first.StateCanonicalSha256,changed.StateCanonicalSha256);Assert.Equal("fixture",first.InfrastructureInstance);
    }

}
