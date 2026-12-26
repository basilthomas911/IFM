using System.Text.Json;
using MessagePack;
using TomasAI.IFM.Application.Backtesting.Control;
using TomasAI.IFM.Application.Backtesting.CaseControl.Persistence;
using TomasAI.IFM.Domain.SystemAdmin.Shared.Backtesting.Run.Contracts;
namespace TomasAI.IFM.Application.Backtesting.CaseControl.LegacyBridge;
/// <summary>Offline codec/fingerprint bridge to the frozen installed control contract. No store connections or worker activation.</summary>
public sealed class FrozenLegacyControlDecoder:ILegacyControlPayloadDecoder
{
    public LegacyDecodedControlReceipt Decode(string codec,ReadOnlyMemory<byte> payload)
    {
        if(codec is not("MessagePack.BacktestingRun.Keys0To15.v1" or "MessagePack.BacktestingRun.Keys0To12.v0")||payload.Length is <1 or >262144)throw new ControlStoreException("CONTROL.LEGACY.CODEC_UNSUPPORTED");
        var expectedKeys=codec=="MessagePack.BacktestingRun.Keys0To12.v0"?13:16;var reader=new MessagePackReader(payload);if(reader.ReadArrayHeader()!=expectedKeys)throw new ControlStoreException("CONTROL.LEGACY.MESSAGEPACK_KEY_VERSION_UNSUPPORTED");
        for(var index=0;index<expectedKeys;index++)reader.Skip();if(!reader.End)throw new ControlStoreException("CONTROL.LEGACY.MESSAGEPACK_TRAILING_BYTES");
        var value=MessagePackSerializer.Deserialize<BacktestingRun>(payload);
        if(expectedKeys==13&&(value.PredecessorFenceRequired||value.PreviousRunId is not null||!string.IsNullOrEmpty(value.PreviousTargetSha256)))throw new ControlStoreException("CONTROL.LEGACY.HISTORICAL_DEFAULTS_UNSUPPORTED");
        if(value.OperationId==Guid.Empty||value.Id.Value==Guid.Empty||value.Generation<1||value.Revision<1||!Enum.IsDefined(value.Stage))throw new ControlStoreException("CONTROL.LEGACY.PAYLOAD_IDENTITY_INVALID");
        var receipt=new BacktestingRunReceipt(value.Id.Value,value.Generation,value.Revision,value.OperationId,value.Stage.ToString(),value.RequestSha256,value.TargetRegistrySha256,value.EvidenceSha256,value.Detail,value.AcceptedAtUtc,value.UpdatedAtUtc,value.IsTerminal);
        return new(value.OperationId,value.Id.Value,value.Generation,value.RequestSha256,value.Stage.ToString(),JsonSerializer.Serialize(receipt,new JsonSerializerOptions(JsonSerializerDefaults.Web)),Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(MessagePackSerializer.Serialize(value))),value.InfrastructureInstance);
    }
    public static string IdentifyRunCodec(ReadOnlyMemory<byte> payload)
    {
        var reader=new MessagePackReader(payload);return reader.ReadArrayHeader()switch{13=>"MessagePack.BacktestingRun.Keys0To12.v0",16=>"MessagePack.BacktestingRun.Keys0To15.v1",_=>throw new ControlStoreException("CONTROL.LEGACY.MESSAGEPACK_KEY_VERSION_UNSUPPORTED")};
    }
    public Guid DecodeControlEventOperationId(string eventName,ReadOnlyMemory<byte> payload)=>DecodeControlEvent(eventName,1,payload).CommandId;
    public Guid DecodeFrozenOperationId(ReadOnlyMemory<byte> payload)
    {
        if(payload.Length is <2 or >65536)throw new ControlStoreException("CONTROL.LEGACY.FROZEN_BOUND");
        using var document=JsonDocument.Parse(payload);Check(document.RootElement);
        var root=document.RootElement;
        if(root.ValueKind!=JsonValueKind.Object||root.EnumerateObject().Count()!=3||root.GetProperty("Version").GetInt32()!=1)throw new ControlStoreException("CONTROL.LEGACY.FROZEN_VERSION");
        var identity=ReadLegacyStartFingerprint(System.Text.Encoding.UTF8.GetBytes(root.GetProperty("Input").GetRawText()));var prepared=root.GetProperty("Prepared");
        if(prepared.GetProperty("OperationId").GetGuid()!=identity.OperationId||prepared.GetProperty("RequestSha256").GetString()!=identity.RequestSha256||prepared.GetProperty("RunId").GetProperty("Value").GetGuid()==Guid.Empty||prepared.GetProperty("Generation").GetInt64()<1)throw new ControlStoreException("CONTROL.LEGACY.FROZEN_IDENTITY");
        return identity.OperationId;
        static void Check(JsonElement value){if(value.ValueKind==JsonValueKind.Object){var seen=new HashSet<string>(StringComparer.Ordinal);foreach(var property in value.EnumerateObject()){if(!seen.Add(property.Name))throw new ControlStoreException("CONTROL.LEGACY.FROZEN_DUPLICATE_FIELD");Check(property.Value);}}else if(value.ValueKind==JsonValueKind.Array)foreach(var item in value.EnumerateArray())Check(item);}
    }
    public LegacyDecodedControlEvent DecodeControlEvent(string eventName,long eventVersion,ReadOnlyMemory<byte> payload,string? expectedTypeName=null)
    {
        if(payload.Length is <1 or >262144)throw new ControlStoreException("CONTROL.LEGACY.EVENT_BOUND");
        var codec=TomasAI.IFM.Application.EventSourcing.EventLogMessagePackCodec.Shared;var bytes=payload.ToArray();
        TomasAI.IFM.Shared.EventSourcing.IEvent value=eventName switch
        {
            "SystemAdminBacktestingRunAcceptedEvent"=>codec.Deserialize<TomasAI.IFM.Domain.SystemAdmin.Shared.Backtesting.Run.Events.Domain.SystemAdminBacktestingRunAcceptedEvent>(eventVersion,bytes),
            "SystemAdminBacktestingRunQuiescenceRecordedEvent"=>codec.Deserialize<TomasAI.IFM.Domain.SystemAdmin.Shared.Backtesting.Run.Events.Domain.SystemAdminBacktestingRunQuiescenceRecordedEvent>(eventVersion,bytes),
            "SystemAdminBacktestingRunResetRecordedEvent"=>codec.Deserialize<TomasAI.IFM.Domain.SystemAdmin.Shared.Backtesting.Run.Events.Domain.SystemAdminBacktestingRunResetRecordedEvent>(eventVersion,bytes),
            "SystemAdminBacktestingRunPreparationRecordedEvent"=>codec.Deserialize<TomasAI.IFM.Domain.SystemAdmin.Shared.Backtesting.Run.Events.Domain.SystemAdminBacktestingRunPreparationRecordedEvent>(eventVersion,bytes),
            "SystemAdminBacktestingRunReplayStartedEvent"=>codec.Deserialize<TomasAI.IFM.Domain.SystemAdmin.Shared.Backtesting.Run.Events.Domain.SystemAdminBacktestingRunReplayStartedEvent>(eventVersion,bytes),
            "SystemAdminBacktestingRunStopRequestedEvent"=>codec.Deserialize<TomasAI.IFM.Domain.SystemAdmin.Shared.Backtesting.Run.Events.Domain.SystemAdminBacktestingRunStopRequestedEvent>(eventVersion,bytes),
            "SystemAdminBacktestingRunStoppedEvent"=>codec.Deserialize<TomasAI.IFM.Domain.SystemAdmin.Shared.Backtesting.Run.Events.Domain.SystemAdminBacktestingRunStoppedEvent>(eventVersion,bytes),
            "SystemAdminBacktestingRunCompletedEvent"=>codec.Deserialize<TomasAI.IFM.Domain.SystemAdmin.Shared.Backtesting.Run.Events.Domain.SystemAdminBacktestingRunCompletedEvent>(eventVersion,bytes),
            "SystemAdminBacktestingRunFailedEvent"=>codec.Deserialize<TomasAI.IFM.Domain.SystemAdmin.Shared.Backtesting.Run.Events.Domain.SystemAdminBacktestingRunFailedEvent>(eventVersion,bytes),
            _=>throw new ControlStoreException("CONTROL.LEGACY.EVENT_CODEC_UNSUPPORTED")
        };
        if(value.EventName!=eventName||value.CommandId==Guid.Empty||value.Subject.Name!="SystemAdminBacktestingRunEvent"||value.Subject.Verb!=eventName[..^5]||(expectedTypeName is not null&&value.GetType().AssemblyQualifiedName!=expectedTypeName))throw new ControlStoreException("CONTROL.LEGACY.EVENT_IDENTITY");
        var run=(BacktestingRun?)value.GetType().GetProperty("Run")!.GetValue(value)??throw new ControlStoreException("CONTROL.LEGACY.EVENT_SNAPSHOT_MISSING");
        var stage=eventName switch{"SystemAdminBacktestingRunAcceptedEvent"=>BacktestingRunStage.Accepted,"SystemAdminBacktestingRunQuiescenceRecordedEvent"=>BacktestingRunStage.Quiesced,"SystemAdminBacktestingRunResetRecordedEvent"=>BacktestingRunStage.Reset,"SystemAdminBacktestingRunPreparationRecordedEvent"=>BacktestingRunStage.Prepared,"SystemAdminBacktestingRunReplayStartedEvent"=>BacktestingRunStage.Replaying,"SystemAdminBacktestingRunStopRequestedEvent"=>BacktestingRunStage.Stopping,"SystemAdminBacktestingRunStoppedEvent"=>BacktestingRunStage.Stopped,"SystemAdminBacktestingRunCompletedEvent"=>BacktestingRunStage.Completed,"SystemAdminBacktestingRunFailedEvent"=>BacktestingRunStage.Failed,_=>throw new ControlStoreException("CONTROL.LEGACY.EVENT_CODEC_UNSUPPORTED")};
        if(eventVersion<1||run.Id.Value==Guid.Empty||run.OperationId==Guid.Empty||run.Generation<1||run.Revision<1||run.Stage!=stage||run.LastCommandId!=value.CommandId)throw new ControlStoreException("CONTROL.LEGACY.EVENT_SNAPSHOT_IDENTITY");
        var receipt=new BacktestingRunReceipt(run.Id.Value,run.Generation,run.Revision,run.OperationId,run.Stage.ToString(),run.RequestSha256,run.TargetRegistrySha256,run.EvidenceSha256,run.Detail,run.AcceptedAtUtc,run.UpdatedAtUtc,run.IsTerminal);
        return new(value.CommandId,run.Id.Value,run.OperationId,run.Revision,JsonSerializer.Serialize(receipt,new JsonSerializerOptions(JsonSerializerDefaults.Web)),Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(MessagePackSerializer.Serialize(run))),run.InfrastructureInstance);
    }
    public static string ComputeLegacyStartFingerprint(byte[] exactWebJson)=>ReadLegacyStartFingerprint(exactWebJson).RequestSha256;
    public static LegacyStartFingerprint ReadLegacyStartFingerprint(byte[] exactWebJson)
    {
        if(exactWebJson.Length is <2 or >16384)throw new ControlStoreException("CONTROL.LEGACY.START_INPUT_BOUND");
        using var document=JsonDocument.Parse(exactWebJson,new JsonDocumentOptions{MaxDepth=8});
        var allowed=new HashSet<string>(["operationId","startDate","endDateInclusive","initialCapitalUsd","sourceManifestSha256","strategyPresetSha256"],StringComparer.OrdinalIgnoreCase);var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if(document.RootElement.ValueKind!=JsonValueKind.Object)throw new ControlStoreException("CONTROL.LEGACY.START_INPUT_INVALID");
        foreach(var property in document.RootElement.EnumerateObject())if(!allowed.Contains(property.Name)||!seen.Add(property.Name))throw new ControlStoreException("CONTROL.LEGACY.START_INPUT_UNKNOWN_OR_DUPLICATE_FIELD");
        if(seen.Count!=6)throw new ControlStoreException("CONTROL.LEGACY.START_INPUT_INVALID");
        var value=JsonSerializer.Deserialize<BacktestingStartInput>(exactWebJson,new JsonSerializerOptions(JsonSerializerDefaults.Web){UnmappedMemberHandling=System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow})??throw new ControlStoreException("CONTROL.LEGACY.START_INPUT_INVALID");
        return new(value.OperationId,BacktestingInputFingerprint.Compute(value));
    }
}
public sealed record LegacyStartFingerprint(Guid OperationId,string RequestSha256);

public sealed record LegacyDecodedControlEvent(Guid CommandId,Guid RunId,Guid StartOperationId,long Revision,string CanonicalReceiptJson,string StateCanonicalSha256,string InfrastructureInstance);

