using System.Reflection;
using System.Text.Json.Nodes;

namespace TomasAI.IFM.Application.Backtesting.CaseContracts;

public static class CaseSchemaCatalog
{
    static readonly Assembly Owner=typeof(CaseSchemaCatalog).Assembly;
    static readonly IReadOnlyDictionary<string,string> Resources=Owner.GetManifestResourceNames()
        .Where(name=>name.EndsWith(".schema.json",StringComparison.Ordinal))
        .ToDictionary(name=>name[(name.LastIndexOf("Schemas.",StringComparison.Ordinal)+8)..^12],StringComparer.Ordinal);
    public static IReadOnlyList<string> SchemaIds { get; }=Array.AsReadOnly(Resources.Keys.Order(StringComparer.Ordinal).ToArray());
    public static IReadOnlyList<string> OpaqueSchemaIds { get; }=Array.AsReadOnly(new[]{
        "Json.ReplayOrderingProfile.v1","Json.BusinessEquivalenceProfile.v1","Json.CaseSupervisionPlan.v1",
        "DBN.Mbp10.v3","DBN.Mbp1.v3","DBN.Ohlcv1m.v3","DBN.Ohlcv1s.v3","DBN.InstrumentDef.v3",
        "MessagePack.ParameterImport.v1","Jsonl.DbnDefinitions.v1","Jsonl.DbnOhlcv.v1",
        "Json.HistoricalProviderRecords.v1","Json.RegimeProfiles.v1","Json.AssessmentProfiles.v1",
        "Json.ReplayWorkerAdapter.v1","Json.PreparedHistoryBindings.v1","Zip.PreparedHistoryInputs.v1","Json.EsDailyArchiveManifest.v1","Json.W01RuntimeAdmission.v1","Json.W01CapabilityProfile.v1","Json.NormalFinancialRecipe.v1","Json.NormalParameterPublications.v1","Json.W01IdentityInventory.v1","Json.EconomicCalendar.v1","Json.TreasuryCurves.v1","Json.CmeCalendar.v1","Json.PreparationDescriptor.v1",
        "Json.NormalCapabilityProfile.v1","Json.ReferenceIdentityInventory.v1","Json.SourceComponentOwnerQualification.v1","Json.ComponentQualificationEvidence.v1","Bytes.ComponentQualificationOriginal.v1",
        "MessagePack.RegimeProfiles.v1","MessagePack.AssessmentProfiles.v1",
        "Json.IndependentLifecycleOracle.v1","Json.NormalPricingReferenceProof.v1",
        "Legacy.EsDailyPreparedHistory.v1","Legacy.ReplayDataset.v2","Legacy.ReplayPreset.v2","Binary.Dll.v1","Binary.Exe.v1"});
    public static bool IsOpaque(string schemaId)=>OpaqueSchemaIds.Contains(schemaId,StringComparer.Ordinal);
    public static bool IsKnown(string schemaId)=>Resources.ContainsKey(schemaId)||IsOpaque(schemaId);
    public static JsonObject Read(string schemaId)
    {
        if(!Resources.TryGetValue(schemaId,out var resource))throw new CaseContractException("SCHEMA.UNKNOWN","",schemaId);
        using var stream=Owner.GetManifestResourceStream(resource)!;
        return JsonNode.Parse(stream)!.AsObject();
    }
}

public sealed class CaseContractException(string code,string jsonPointer,string message):FormatException($"{code} at {jsonPointer}: {message}")
{
    public string Code { get; }=code;
    public string JsonPointer { get; }=jsonPointer;
}

/// <summary>A detached validated input snapshot. This contract is not coverage or execution admission.</summary>
public sealed record ValidatedCaseDocument(string SchemaId,int SchemaVersion,JsonObject Document);
