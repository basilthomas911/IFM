using System.Text.Json.Nodes;
using TomasAI.IFM.Application.Backtesting.CaseContracts;
namespace TomasAI.IFM.Application.Backtesting.CaseCoverage;
public sealed record CoverageQualificationOptions(string SdkDecoderPath,string SdkDecoderSha256,TimeSpan PhysicalBudget,string ScratchDirectory,string? SourceComponentOwnerProofSha256=null);
public sealed class PortableCoverageReceipt
{
    readonly byte[] document;
    public string PackageSha256{get;}public string ResolvedSha256{get;}public bool CoverageValidated{get;}public string Status=>CoverageValidated?"CoverageValidated":"Incomplete";
    internal PortableCoverageReceipt(AcceptedCasePackage package,ResolvedCasePackage resolved,JsonObject value,bool validated)
    {PackageSha256=package.RootSha256;ResolvedSha256=resolved.Sha256;CoverageValidated=validated;document=CanonicalJson.Serialize(value);}
    public JsonObject ReadDocument()=>JsonNode.Parse(document)!.AsObject();
}
