using System.Text.Json;
using System.Text.Json.Serialization;
namespace TomasAI.IFM.Application.Backtesting.CaseAccess;
public static class CaseAccessPolicyCodec
{
    public static CaseAccessPolicy Read(byte[] bytes)
    {
        if(bytes.Length is <2 or >4194304)throw new CaseAccessException("ACCESS.POLICY.BYTE_BOUND");
        using var document=JsonDocument.Parse(bytes,new JsonDocumentOptions{MaxDepth=32});Check(document.RootElement);
        return JsonSerializer.Deserialize<CaseAccessPolicy>(bytes,new JsonSerializerOptions{UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow,RespectRequiredConstructorParameters=true})??throw new CaseAccessException("ACCESS.POLICY.INVALID");
    }
    static void Check(JsonElement node){if(node.ValueKind==JsonValueKind.Object){var seen=new HashSet<string>(StringComparer.Ordinal);foreach(var p in node.EnumerateObject()){if(!seen.Add(p.Name))throw new CaseAccessException("ACCESS.POLICY.DUPLICATE_JSON");Check(p.Value);}}else if(node.ValueKind==JsonValueKind.Array)foreach(var n in node.EnumerateArray())Check(n);}
}
/// <summary>No metadata boolean can claim interception that the current normal concrete IO implementation does not provide.</summary>
public static class CaseAccessNormalCoverage
{
    public static string[] MissingPlanes=>["normal-postgres-command","normal-nats-wire","normal-direct-file","normal-provider-network","normal-job-effects"];
    public static void RequireComplete()=>throw new CaseAccessException("ACCESS.NORMAL_EFFECT_COVERAGE.INCOMPLETE");
}
