using System.Text.Json.Nodes;
namespace TomasAI.IFM.Application.Backtesting.CaseControl.Persistence;
public sealed class ControlStoreException(string code):InvalidOperationException(code){public string Code{get;}=code;}
public sealed record StoredOperationReceipt(Guid OperationId,string FingerprintAlgorithm,string RequestSha256,string ReplyJson)
{
    public JsonObject ReadReply()=>JsonNode.Parse(ReplyJson)!.AsObject();
    internal void Validate()
    {
        if(OperationId==Guid.Empty||FingerprintAlgorithm is not("IFM.Backtesting.Input.v1" or "IFM.Backtesting.SubmittedRequest.v2")||!StoreHash.Valid(RequestSha256)||ReplyJson.Length>262144||StrictStoreJson.Object(ReplyJson) is not JsonObject)throw new ControlStoreException("CONTROL.STORE.RECEIPT_INVALID");
    }
}
public sealed class StoredControlSnapshot
{
    readonly string state;readonly StoredOperationReceipt[] operations;
    internal StoredControlSnapshot(long revision,long epoch,Guid controller,string state,StoredOperationReceipt[] operations,string inventorySha256)
        =>(Revision,Epoch,ControllerId,this.state,this.operations,LegacyInventorySha256)=(revision,epoch,controller,state,operations,inventorySha256);
    public long Revision{get;}public long Epoch{get;}public Guid ControllerId{get;}public string LegacyInventorySha256{get;}
    public JsonObject State=>ReadState();
    public JsonObject ReadState()=>JsonNode.Parse(state)!.AsObject();
    public IReadOnlyList<StoredOperationReceipt> Operations=>Array.AsReadOnly(operations.ToArray());
}
public enum ControlStoreCrashPoint{AfterInventoryWrite,AfterSnapshotWrite,BeforeHeadReplace,AfterHeadReplace}
internal static class StoreHash
{
    internal static bool Valid(string? s)=>s is{Length:64}&&s.All(c=>c is >= '0' and <= '9' or >= 'a' and <= 'f');
    internal static string Of(byte[] bytes)=>Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(bytes));
}

public interface ILegacyControlPayloadDecoder
{
    LegacyDecodedControlReceipt Decode(string codec,ReadOnlyMemory<byte> payload);
    Guid DecodeControlEventOperationId(string eventName,ReadOnlyMemory<byte> payload)=>throw new ControlStoreException("CONTROL.LEGACY.CODEC_READER_REQUIRED");
    Guid DecodeFrozenOperationId(ReadOnlyMemory<byte> payload)=>throw new ControlStoreException("CONTROL.LEGACY.CODEC_READER_REQUIRED");
}
public sealed record LegacyDecodedControlReceipt(Guid OperationId,Guid RunId,long Generation,string RequestSha256,string Stage,string? CanonicalReceiptJson=null,string? StateCanonicalSha256=null,string? InfrastructureInstance=null);
