using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using TomasAI.IFM.Application.Backtesting.CaseContracts;
using TomasAI.IFM.Application.Backtesting.CaseControl;

namespace TomasAI.IFM.Application.Backtesting.CaseControl.Hosting;

public sealed record ControlPinnedFile(string Path,string Sha256);
public sealed record ControlCaseCatalogEntry(string CaseSha256,ControlPinnedFile CaseManifest,ControlPinnedFile SchemaResolved,
    ControlPinnedFile QualifiedResolved,ControlPinnedFile CoverageReceipt,ControlPinnedFile OracleAdmission);

/// <summary>Explicit backend-owned immutable catalog. Construction performs no IO; retries never need preparation again.</summary>
public sealed class QualifiedCaseCatalog : ICaseControlPreflight
{
    readonly Dictionary<string,ControlCaseCatalogEntry> entries;
    public QualifiedCaseCatalog(IEnumerable<ControlCaseCatalogEntry> entries)
    {
        var rows=entries.ToArray();if(rows.Length is <1 or >128)Fail(400,"CATALOG.BOUNDS");
        if(rows.Any(row=>!Hash(row.CaseSha256)||row.CaseManifest.Sha256!=row.CaseSha256)||rows.Select(row=>row.CaseSha256).Distinct().Count()!=rows.Length)Fail(400,"CATALOG.IDENTITY");
        this.entries=rows.ToDictionary(row=>row.CaseSha256,StringComparer.Ordinal);
    }
    public async Task<QualifiedControlCase> VerifyAsync(JsonObject submittedInputs,CancellationToken token)
    {
        if(submittedInputs.Count!=2||submittedInputs["schemaVersion"]?.GetValue<int>()!=2||submittedInputs["caseSha256"] is not JsonValue value||!value.TryGetValue<string>(out var sha)||!Hash(sha))Fail(400,"CONTROL.INPUT.INVALID");
        var digest=submittedInputs["caseSha256"]!.GetValue<string>();
        if(!entries.TryGetValue(digest,out var entry))Fail(422,"CONTROL.CASE.NOT_QUALIFIED");
        var manifest=CaseContractValidator.Validate(await ReadAsync(entry!.CaseManifest,token)).Document;
        var schema=Parse(await ReadAsync(entry.SchemaResolved,token));var qualified=Parse(await ReadAsync(entry.QualifiedResolved,token));
        var coverage=Parse(await ReadAsync(entry.CoverageReceipt,token));var oracle=Parse(await ReadAsync(entry.OracleAdmission,token));
        if(qualified["resolutionStatus"]?.GetValue<string>()!="CoverageValidated"||qualified["coverageValidated"]?.GetValue<bool>()!=true
            ||coverage["coverageValidated"]?.GetValue<bool>()!=true||coverage["coverageScope"]?.GetValue<string>()!="OfflineSourceAndOwner.v1"
            ||coverage["packageSha256"]?.GetValue<string>()!=digest||coverage["resolvedSha256"]?.GetValue<string>()!=entry.SchemaResolved.Sha256
            ||qualified["schemaResolvedSha256"]?.GetValue<string>()!=entry.SchemaResolved.Sha256||qualified["coverageReceiptSha256"]?.GetValue<string>()!=CanonicalJson.Hash(coverage)
            ||schema["caseId"]?.GetValue<string>()!=manifest["caseId"]?.GetValue<string>()||qualified["caseId"]?.GetValue<string>()!=manifest["caseId"]?.GetValue<string>())Fail(422,"CONTROL.CASE.COVERAGE_IDENTITY");
        if(coverage["gates"] is not JsonArray gates||gates.Count==0||gates.Any(row=>row?["status"]?.GetValue<string>()!="Validated"))Fail(422,"CONTROL.CASE.INCOMPLETE_COVERAGE");
        if(oracle["Complete"]?.GetValue<bool>()!=true||oracle["ExactCaseSha256"]?.GetValue<string>()!=digest||oracle["AssertionsSha256"]?.GetValue<string>()!=manifest["assertions"]?["sha256"]?.GetValue<string>())Fail(422,"CONTROL.CASE.ORACLE_IDENTITY");
        if(manifest["featuresUnderTest"]?["workloadProfile"]?.GetValue<string>()!="DailyFutures.v1"||manifest["featuresUnderTest"]?["optionsExcluded"]?.GetValue<bool>()!=true)Fail(422,"CONTROL.CASE.WORKLOAD");
        var time=manifest["time"]!;
        var qualification=CanonicalJson.Hash(new JsonObject{["CaseSha256"]=digest,["QualifiedResolvedSha256"]=entry.QualifiedResolved.Sha256,["CoverageReceiptSha256"]=entry.CoverageReceipt.Sha256,["OracleAdmissionSha256"]=entry.OracleAdmission.Sha256});
        return new(entry.QualifiedResolved.Sha256,qualification,DateTimeOffset.Parse(time["admissionUtc"]!.GetValue<string>(),System.Globalization.CultureInfo.InvariantCulture),DateTimeOffset.Parse(time["businessEndExclusiveUtc"]!.GetValue<string>(),System.Globalization.CultureInfo.InvariantCulture));
    }
    static async Task<byte[]> ReadAsync(ControlPinnedFile file,CancellationToken token)
    {
        if(!System.IO.Path.IsPathFullyQualified(file.Path)||!Hash(file.Sha256))Fail(400,"CATALOG.PIN_INVALID");
        RequireNoLinks(file.Path);
        await using var input=new FileStream(file.Path,FileMode.Open,FileAccess.Read,FileShare.Read,65536,FileOptions.Asynchronous);
        if(input.Length is <1 or >4194304)Fail(422,"CATALOG.FILE_BOUND");
        var bytes=new byte[checked((int)input.Length)];await input.ReadExactlyAsync(bytes,token);RequireNoLinks(file.Path);
        if(Convert.ToHexStringLower(SHA256.HashData(bytes))!=file.Sha256)Fail(422,"CATALOG.PIN_CHANGED");return bytes;
    }
    internal static JsonObject Parse(byte[] bytes)=>StrictControlJson.Parse(bytes);
    internal static bool Hash(string? value)=>value is {Length:64}&&value.All(char.IsAsciiHexDigitLower);
    internal static void RequireNoLinks(string path)
    {for(var node=System.IO.Path.GetFullPath(path);!string.IsNullOrEmpty(node);node=System.IO.Path.GetDirectoryName(node))if((File.Exists(node)||Directory.Exists(node))&&(File.GetAttributes(node)&FileAttributes.ReparsePoint)!=0)Fail(422,"CATALOG.LINK_FORBIDDEN");}
    internal static void Fail(int status,string code)=>throw new CaseControlException(status,code,code);
}

