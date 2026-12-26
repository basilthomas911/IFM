using System.Text.Json.Nodes;
namespace TomasAI.IFM.Application.Backtesting.CaseBindings;

/// <summary>Identities obtained by the controller from its accepted attempt and verified portable catalog, not HTTP paths.</summary>
public sealed record AcceptedReplayBindingIdentity(Guid StartOperationId,string CaseSha256,string SchemaResolvedSha256,string QualifiedResolvedSha256,string SubmittedRequestSha256);
/// <summary>Scalar projection of the actual normal v1 invocation. The normal owner still computes/validates its original fingerprint.</summary>
public sealed record NormalReplayInvocationScalars(int Version,Guid RunId,long Generation,Guid OperationId,string InfrastructureInstance,string Stage,
    string NormalRequestSha256,string SourceManifestSha256,string StrategyPresetSha256,DateOnly StartDate,DateOnly EndDateInclusive,
    decimal InitialCapitalUsd,string TargetRegistrySha256,string MutableDirectory,string SourceManifestPath,string StrategyPresetPath,string GenerationMetadataPath);

/// <summary>Exact portable-to-normal scalar boundary. It neither grants ownership nor creates a normal invocation.</summary>
public sealed class DailyFileReplayInputContract
{
    readonly RuntimeBindingRequest request;
    public AcceptedReplayBindingIdentity Identity{get;}
    public RuntimeBindingTargets Targets{get;}
    public string DatasetSha256{get;}public string PresetSha256{get;}
    public DateOnly ValueDate{get;}public decimal InitialCapitalUsd{get;}
    DailyFileReplayInputContract(CompiledReplayEnvelope envelope,AcceptedReplayBindingIdentity identity)
    {
        request=envelope.BindingRequest;Targets=DailyFileReplayEnvironmentProfile.Require(request);Identity=identity;
        var receipt=envelope.ReadReceipt();var source=envelope.ReadDataset();var preset=envelope.ReadPreset();
        if(!envelope.CoverageValidated||identity.StartOperationId==Guid.Empty||new[]{identity.CaseSha256,identity.SchemaResolvedSha256,identity.QualifiedResolvedSha256,identity.SubmittedRequestSha256}.Any(h=>!RuntimeBindingRequest.Hash(h))
            ||receipt["PackageSha256"]?.GetValue<string>()!=identity.CaseSha256||receipt["ResolvedCaseSha256"]?.GetValue<string>()!=identity.SchemaResolvedSha256||request.RequestSha256!=identity.SubmittedRequestSha256)
            RuntimeBindingRequest.Fail("BIND.ACCEPTED_IDENTITY","The exact accepted attempt, qualified catalog and compiled portable identities are required.");
        DatasetSha256=envelope.DatasetSha256;PresetSha256=envelope.PresetSha256;ValueDate=DateOnly.ParseExact(source["ValueDate"]!.GetValue<string>(),"yyyy-MM-dd",System.Globalization.CultureInfo.InvariantCulture);
        InitialCapitalUsd=preset["CaseData"]!["Funding"]!["InitialCapitalUsd"]!.GetValue<decimal>();
        if(InitialCapitalUsd is <=0 or >100000000||decimal.Round(InitialCapitalUsd,2)!=InitialCapitalUsd)RuntimeBindingRequest.Fail("BIND.CAPITAL","Normal initial capital must be exact authored cents.");
    }
    public static DailyFileReplayInputContract Create(CompiledReplayEnvelope envelope,AcceptedReplayBindingIdentity acceptedIdentity)=>new(envelope,acceptedIdentity);
    /// <param name="computedNormalInputFingerprint">Computed by unchanged normal BacktestingInputFingerprint, distinct from the v2 submitted-request hash.</param>
    public void RequireNormalInvocation(NormalReplayInvocationScalars value,string computedNormalInputFingerprint,string expectedTargetRegistrySha256)
    {
        if(!RuntimeBindingRequest.Hash(computedNormalInputFingerprint)||!RuntimeBindingRequest.Hash(expectedTargetRegistrySha256)
            ||value.Version!=1||value.RunId!=request.RunId||value.Generation!=request.Generation||value.OperationId!=Identity.StartOperationId||value.InfrastructureInstance!=request.InfrastructureInstance||value.Stage!="Reset"
            ||value.NormalRequestSha256!=computedNormalInputFingerprint||value.SourceManifestSha256!=DatasetSha256||value.StrategyPresetSha256!=PresetSha256||value.StartDate!=ValueDate||value.EndDateInclusive!=ValueDate||value.InitialCapitalUsd!=InitialCapitalUsd||value.TargetRegistrySha256!=expectedTargetRegistrySha256)
            RuntimeBindingRequest.Fail("BIND.NORMAL_INVOCATION_IDENTITY","Normal invocation scalars do not match the exact accepted portable inputs and normal owning fingerprint.");
        PathEquals(value.MutableDirectory,Targets.MutableDirectory);PathEquals(value.SourceManifestPath,Path.Combine(Targets.InputDirectory,"source.json"));PathEquals(value.StrategyPresetPath,Path.Combine(Targets.InputDirectory,"preset.json"));
        if(!Path.IsPathFullyQualified(value.GenerationMetadataPath)||Path.GetFileName(value.GenerationMetadataPath)!=Targets.NamespaceKey+".json"||!Path.GetFullPath(value.GenerationMetadataPath).StartsWith(Path.TrimEndingDirectorySeparator(Path.GetFullPath(request.StateRoot))+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))
            RuntimeBindingRequest.Fail("BIND.NORMAL_METADATA_LAYOUT","The normal owner requires an exact run-key metadata filename inside the selected state root.");
    }
    static void PathEquals(string actual,string expected)
    {
        if(!Path.IsPathFullyQualified(actual)||!string.Equals(Path.GetFullPath(actual),Path.GetFullPath(expected),OperatingSystem.IsWindows()?StringComparison.OrdinalIgnoreCase:StringComparison.Ordinal))RuntimeBindingRequest.Fail("BIND.NORMAL_INPUT_PATH","Normal inputs must use exact owned materialized paths.");
    }
}
