using System.Collections.Immutable;
using System.Globalization;
using System.Text.Json;
namespace TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;

/// <summary>Data only. A candidate recipe supplies no broker, grant or publication authority.</summary>
public sealed record EsDailyCandidateFundingRecipe(EsDailySchema Schema, string RecipeId, int Version,
    string PublicationReference, string Status, string ClockDomain, EsDailyNumber EffectiveFromNs,
    EsDailyNumber? EffectiveUntilNs, EsDailyNumber MinimumMarginPerContract, EsDailyNumber RequiredCapitalPerContract,
    string Currency, string UnitBasis, string Provenance, string SpecificationSha256, bool SuppliesTradingAuthority);
public sealed record EsDailyBoundFundingRecipe(EsDailyCandidateFundingRecipe Recipe, string ContentSha256,
    EsDailySourceReceipt Receipt, string SourceFileSha256);
public static class EsDailyFundingRecipeContract
{
    public const string SchemaName = "EsDailyCandidateFundingRecipe";
    public const string PolicyId = "ES.Daily.Funding.Minimum25000.Capital50000.v1";
    public const string StoneXPolicyId = "ES.Daily.Funding.StoneX.Cap15.Buffered.v1";
    public const decimal StoneXRequiredCapital=16529.38m;
    public const string ExtensionKey = "ES.Daily.ResolvedFundingRecipe.v1";
    public static EsDailyBoundFundingRecipe Bind(ReadOnlyMemory<byte> bytes, string expectedFileSha256,
        string expectedPublicationReference, EsDailyCanonicalLimits limits)
    {
        if (bytes.Length > limits.MaxBytes) throw new InvalidDataException("Funding recipe exceeds the configured transport bound.");
        var actual = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(bytes.Span));
        if (actual != expectedFileSha256) throw new InvalidDataException("Funding recipe file identity conflict.");
        _ = new System.Text.UTF8Encoding(false, true).GetCharCount(bytes.Span);
        using var document = JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = limits.MaxDepth });
        _ = EsDailyCanonical.Encode(EsDailyCanonical.FromJson(document.RootElement), limits); // rejects duplicate keys
        foreach(var field in new[]{"schema","recipeId","version","publicationReference","status","clockDomain","effectiveFromNs","effectiveUntilNs","minimumMarginPerContract","requiredCapitalPerContract","currency","unitBasis","provenance","specificationSha256","suppliesTradingAuthority"})if(!document.RootElement.TryGetProperty(field,out _))throw new InvalidDataException("Explicit funding recipe fields are required.");
        var schema=document.RootElement.GetProperty("schema");
        foreach(var field in new[]{"name","major","minor","encodingVersion"})if(!schema.TryGetProperty(field,out _))throw new InvalidDataException("Explicit recipe schema/version fields are required.");
        var recipe = JsonSerializer.Deserialize<EsDailyCandidateFundingRecipe>(document.RootElement, EsDailySnapshotJson.CreateOptions())
            ?? throw new InvalidDataException("Funding recipe is absent.");
        if (!EsDailyContractStructure.IsSupported(recipe.Schema, SchemaName) || recipe.RecipeId is not (PolicyId or StoneXPolicyId) || recipe.Version != 1 ||
            recipe.Status != "Candidate" || recipe.SuppliesTradingAuthority || recipe.PublicationReference != expectedPublicationReference ||
            string.IsNullOrEmpty(expectedPublicationReference) || string.IsNullOrEmpty(recipe.Provenance) || recipe.SpecificationSha256 is not { Length:64 } || recipe.SpecificationSha256.Any(c=>!(c is >= '0' and <= '9' or >= 'a' and <= 'f')) ||
            recipe.Currency != "USD" || recipe.UnitBasis != "PerContract" || recipe.ClockDomain is not ("ScenarioUtc" or "UTC"))
            throw new InvalidDataException("Funding recipe identity, status, provenance or explicit publication binding is unsupported.");
        decimal Amount(EsDailyNumber number) => number is not null && number.NumericType == EsDailyNumericType.Decimal && number.Unit == "USD/contract" &&
            number.BitsHex is null && !string.IsNullOrEmpty(number.ProducerVersion) &&
            decimal.TryParse(number.ExactText, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var value)
            ? value : throw new InvalidDataException("Funding amount lacks an exact declared decimal representation.");
        if (Amount(recipe.MinimumMarginPerContract) != (recipe.RecipeId==StoneXPolicyId?1450m:25000m) || Amount(recipe.RequiredCapitalPerContract) != (recipe.RecipeId==StoneXPolicyId?StoneXRequiredCapital:50000m))
            throw new InvalidDataException("Funding recipe v1 does not represent the specified $25,000/$50,000 rule.");
        _ = Effectivity(recipe.EffectiveFromNs);
        if (recipe.EffectiveUntilNs is { } until && Effectivity(until) <= Effectivity(recipe.EffectiveFromNs))
            throw new InvalidDataException("Funding recipe effectivity interval is invalid.");
        var hash = EsDailyCanonical.Hash(EsDailyCanonical.FromJson(JsonSerializer.SerializeToElement(recipe,EsDailySnapshotJson.CreateOptions())), limits);
        return new(recipe, hash, new() { SourceId = EsDailyField<string>.Present(recipe.PublicationReference),
            SourceVersion = EsDailyField<string>.Present("Candidate/1"), ManifestId = EsDailyField<string>.Present(recipe.RecipeId),
            PayloadSha256 = EsDailyField<string>.Present(hash), ClockDomain = EsDailyField<string>.Present(recipe.ClockDomain) },actual);
    }
    public static long Effectivity(EsDailyNumber number) => number is not null && !string.IsNullOrEmpty(number.ProducerVersion) && number.NumericType == EsDailyNumericType.Int64 && number.Unit == "nanoseconds" &&
        number.BitsHex is null && long.TryParse(number.ExactText, NumberStyles.None, CultureInfo.InvariantCulture, out var value)
        ? value : throw new InvalidDataException("Funding effectivity lacks an exact nonnegative Int64 representation.");
    public static bool IsEffective(EsDailyBoundFundingRecipe bound, long eventNs) => eventNs >= Effectivity(bound.Recipe.EffectiveFromNs) &&
        (bound.Recipe.EffectiveUntilNs is null || eventNs < Effectivity(bound.Recipe.EffectiveUntilNs));
    public static EsDailyCanonicalValue Metadata(EsDailyBoundFundingRecipe bound) => new EsDailyCanonicalValue.Map([
        KeyValuePair.Create<string, EsDailyCanonicalValue>("schema", new EsDailyCanonicalValue.String(SchemaName)),
        KeyValuePair.Create<string, EsDailyCanonicalValue>("recipeId", new EsDailyCanonicalValue.String(bound.Recipe.RecipeId)),
        KeyValuePair.Create<string, EsDailyCanonicalValue>("version", new EsDailyCanonicalValue.Integer("1")),
        KeyValuePair.Create<string, EsDailyCanonicalValue>("status", new EsDailyCanonicalValue.String(bound.Recipe.Status)),
        KeyValuePair.Create<string, EsDailyCanonicalValue>("publicationReference", new EsDailyCanonicalValue.String(bound.Recipe.PublicationReference)),
        KeyValuePair.Create<string, EsDailyCanonicalValue>("contentSha256", new EsDailyCanonicalValue.String(bound.ContentSha256)),
        KeyValuePair.Create<string, EsDailyCanonicalValue>("sourceFileSha256", new EsDailyCanonicalValue.String(bound.SourceFileSha256)),
        KeyValuePair.Create<string, EsDailyCanonicalValue>("clockDomain", new EsDailyCanonicalValue.String(bound.Recipe.ClockDomain)),
        KeyValuePair.Create<string, EsDailyCanonicalValue>("effectiveFromNs", new EsDailyCanonicalValue.Integer(bound.Recipe.EffectiveFromNs.ExactText!)),
        KeyValuePair.Create<string, EsDailyCanonicalValue>("effectiveUntilNs", bound.Recipe.EffectiveUntilNs is null ? new EsDailyCanonicalValue.Null() : new EsDailyCanonicalValue.Integer(bound.Recipe.EffectiveUntilNs.ExactText!)),
        KeyValuePair.Create<string, EsDailyCanonicalValue>("provenance", new EsDailyCanonicalValue.String(bound.Recipe.Provenance)),
        KeyValuePair.Create<string, EsDailyCanonicalValue>("specificationSha256", new EsDailyCanonicalValue.String(bound.Recipe.SpecificationSha256)),
        KeyValuePair.Create<string, EsDailyCanonicalValue>("suppliesTradingAuthority", new EsDailyCanonicalValue.Boolean(false))]);
}
