using System.Text.Json;
using System.Text.Json.Serialization;

namespace TomasAI.IFM.Research.FuturesItiHmm;

public sealed record ParameterData(double[] Initial, double[][] Transitions, double[][] Events, double[][] Contexts,
    double[][] Means, double[][] Variances)
{
    public HmmParameters Model() => new(Initial, Transitions, Events, Contexts, Means, Variances);
    public static ParameterData From(HmmParameters p) => new(
        Enumerable.Range(0,p.StateCount).Select(p.Initial).ToArray(),
        Enumerable.Range(0,p.StateCount).Select(i => Enumerable.Range(0,p.StateCount).Select(j => p.Transition(i,j)).ToArray()).ToArray(),
        Enumerable.Range(0,p.StateCount).Select(i => Enumerable.Range(0,6).Select(j => p.Event(i,j)).ToArray()).ToArray(),
        Enumerable.Range(0,p.StateCount).Select(i => Enumerable.Range(0,5).Select(j => p.Context(i,j)).ToArray()).ToArray(),
        Enumerable.Range(0,p.StateCount).Select(i => Enumerable.Range(0,p.ContinuousDimension).Select(j => p.Mean(i,j)).ToArray()).ToArray(),
        Enumerable.Range(0,p.StateCount).Select(i => Enumerable.Range(0,p.ContinuousDimension).Select(j => p.Variance(i,j)).ToArray()).ToArray());
}

public sealed record ResearchArtifact(string Schema, string ManifestSha256, string DesignSha256, string SpecificationSha256,
    string Runtime, ulong SelectedSeed, ParameterData Parameters, double[] HmmMeans, double[] HmmScales,
    string[] HeadColumns, string[] DirectColumns, FeatureTransform HeadTransform, FeatureTransform DirectTransform,
    HeadFit Head, HeadFit Direct, double RateLogit, double HighProbabilityThreshold, string[] SourceHashes,
    string SplitManifestJson, string TrainingProtocol, string[] ObservationColumns, string[] EventVocabulary, string[] ContextVocabulary)
{
    public static readonly JsonSerializerOptions Json = new() { WriteIndented = true,
        RespectRequiredConstructorParameters = true, UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow };
    public void Validate()
    {
        var model = Parameters.Model();
        if (Schema != "FuturesItiHmmResearch/v1" || model.StateCount != 3 || model.ContinuousDimension != 7 || !model.HasContext
            || HmmMeans.Length != 7 || HmmScales.Length != 7 || HmmMeans.Any(x => !double.IsFinite(x))
            || HmmScales.Any(x => !double.IsFinite(x) || x < 1e-6) || !HeadColumns.SequenceEqual(HeadSchema.Names)
            || DirectColumns.Length != 22 || Head.Coefficients.Length != 22 || Direct.Coefficients.Length != 22
            || !Head.Converged || !Direct.Converged || !double.IsFinite(RateLogit)
            || HighProbabilityThreshold is < 0 or > 1 || !double.IsFinite(HighProbabilityThreshold)
            || ManifestSha256.Length != 64 || DesignSha256.Length != 64 || SpecificationSha256.Length != 64)
            throw new InvalidDataException("Incomplete/incompatible research artifact.");
        HeadTransform.Apply(new double[22]); DirectTransform.Apply(new double[22]);
        if (!HeadTransform.Columns.SequenceEqual(HeadSchema.Continuous) || !DirectTransform.Columns.SequenceEqual(HeadSchema.DirectContinuous))
            throw new InvalidDataException("Incompatible head transform schema.");
        if (!DirectColumns.SequenceEqual(HeadSchema.Names.Skip(2).Concat(["rawDi","elapsed"]))
            || !ObservationColumns.SequenceEqual(new[]{"direction","adx_1m","adx_change_1m","di_balance_1m","ema_20_50_gap","ema_50_200_gap","elapsed"})
            || !EventVocabulary.SequenceEqual(new[]{"DC","Extreme","Reversal","OvershootExtended","OvershootReversal","Trending"})
            || !ContextVocabulary.SequenceEqual(new[]{"StronglyBullish","StronglyBearish","RangeboundCandidate","Transitional","Unknown"})
            || string.IsNullOrWhiteSpace(SplitManifestJson) || string.IsNullOrWhiteSpace(TrainingProtocol) || SourceHashes.Length == 0)
            throw new InvalidDataException("Missing schema/provenance.");
        using var split=JsonDocument.Parse(SplitManifestJson);
        if(split.RootElement.GetProperty("Schema").GetString()!="HMM-C2-Pilot/v1" || split.RootElement.GetProperty("Sessions").GetArrayLength()==0)
            throw new InvalidDataException("Invalid split provenance.");
        var splitHash=Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(SplitManifestJson)));
        if(splitHash!=ManifestSha256)throw new InvalidDataException("Split manifest hash mismatch.");
        OutcomeHead.Logit(Head,new double[22]); OutcomeHead.Logit(Direct,new double[22]);
    }
    public HmmObservation Transform(HmmObservation raw)
    {
        if (raw.Continuous.Count != 7) throw new ArgumentException("Seven-dimensional market observation required.");
        return new(raw.EventSymbol,raw.ContextSymbol,Enumerable.Range(0,7).Select(d => raw.Observed[d] ? (raw.Continuous[d] - HmmMeans[d]) / HmmScales[d] : double.NaN).ToArray(),raw.Observed.ToArray());
    }
    public void Save(string path) { Validate(); File.WriteAllText(path,JsonSerializer.Serialize(this,Json)); }
    public static ResearchArtifact Load(string path)
    {
        var a = JsonSerializer.Deserialize<ResearchArtifact>(File.ReadAllBytes(path),Json) ?? throw new InvalidDataException("Missing research artifact.");
        a.Validate(); return a;
    }
}
