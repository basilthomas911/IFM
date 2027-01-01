using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace TomasAI.IFM.Application.Backtesting.CaseData;

/// <summary>Immutable case inputs. The label has no execution or validation semantics.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record HarnessCase(int Version, string Id, string ReferenceManifestSha256,
    DateTimeOffset StartUtc, DateTimeOffset ExclusiveEndUtc, HarnessFunding Funding,
    HarnessLifecycle Lifecycle, HarnessPublication[] Publications, HarnessSource[] Sources,
    HarnessComponent[] Components, string[] Roots, HarnessWorkflowRoute[]? WorkflowAssignments = null);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record HarnessWorkflowRoute(int PortfolioId, int FundId, string FundName, string Family,
    string InstrumentRoot, string Horizon, Guid DeploymentId, int DeploymentVersion, long MandateVersion,
    DateTimeOffset EffectiveFromUtc, DateTimeOffset? EffectiveUntilUtc);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record HarnessFunding(decimal InitialCapitalUsd, decimal ExchangeMarginPerContractUsd,
    decimal BackingPerContractUsd, int MaximumContracts, decimal PerTradeRiskFraction, decimal MaximumRiskPerTradeUsd)
{
    public void Validate()
    {
        if (InitialCapitalUsd <= 0 || ExchangeMarginPerContractUsd <= 0 || BackingPerContractUsd < ExchangeMarginPerContractUsd
            || MaximumContracts is < 1 or > 1000 || InitialCapitalUsd < checked(BackingPerContractUsd * MaximumContracts)
            || PerTradeRiskFraction is <= 0 or > 1 || MaximumRiskPerTradeUsd <= 0
            || MaximumRiskPerTradeUsd > InitialCapitalUsd * PerTradeRiskFraction)
            throw new InvalidDataException("HARNESS.FUNDING.INVALID");
    }
}

public enum HarnessPnlSign { Profit, Loss }
public enum HarnessEntryEvidence { MorningBull, MorningBear, Afternoon }

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record HarnessLifecycle(string StrategyPolicy, HarnessEntryEvidence EntryEvidence,
    HarnessPnlSign PnlSign, string ExitReason, int SignedQuantity, bool RequireQualifiedPressure)
{
    public void Validate()
    {
        if (string.IsNullOrWhiteSpace(StrategyPolicy) || StrategyPolicy.Length > 256
            || string.IsNullOrWhiteSpace(ExitReason) || ExitReason.Length > 256 || SignedQuantity == 0
            || !Enum.IsDefined(EntryEvidence) || !Enum.IsDefined(PnlSign)
            || RequireQualifiedPressure && EntryEvidence != HarnessEntryEvidence.Afternoon)
            throw new InvalidDataException("HARNESS.LIFECYCLE.INVALID");
    }

    public bool Matches(decimal netPnlUsd, string? exitReason) => exitReason == ExitReason
        && (PnlSign == HarnessPnlSign.Profit ? netPnlUsd > 0 : netPnlUsd < 0);
}

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record HarnessPublication(string Component, Guid SetId, int Version, string PayloadSha256,
    DateTimeOffset AvailableAtUtc, DateTimeOffset EffectiveFromUtc, string Scope, long AssignmentRevision);

public enum HarnessSourceKind { Definitions, SessionCalendar, MarketEvents, SeedBars, EconomicCalendar, HistoricalProviderRecords, TreasuryCurves }

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record HarnessSource(string Id, HarnessSourceKind Kind, string RelativePath, long Bytes,
    string Sha256, string Schema, string ProducerVersion, string[] Contracts,
    DateTimeOffset CoverageStartUtc, DateTimeOffset CoverageExclusiveEndUtc, DateTimeOffset AvailableAtUtc);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record HarnessComponent(string Id, string[] Dependencies, string[] SourceIds,
    string[] RequiredApiSignatures, string[] LogicalTimerOwners, string[] ExternalEffects);

/// <summary>Strict input parsing and dependency closure; never certifies an adapter implementation.</summary>
public static class HarnessCaseReader
{
    public const int MaximumBytes = 4 * 1024 * 1024;
    static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        RespectRequiredConstructorParameters = true,
        MaxDepth = 64,
        Converters = { new JsonStringEnumConverter(allowIntegerValues: false) }
    };

    public static HarnessCase Read(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length is 0 or > MaximumBytes) throw new InvalidDataException("HARNESS.CASE.SIZE");
        RejectDuplicateProperties(bytes);
        var value = JsonSerializer.Deserialize<HarnessCase>(bytes, Options)
            ?? throw new InvalidDataException("HARNESS.CASE.NULL");
        Validate(value);
        return value;
    }

    public static byte[] Write(HarnessCase value)
    {
        Validate(value);
        return JsonSerializer.SerializeToUtf8Bytes(value, Options);
    }

    public static string Fingerprint(HarnessCase value) => Convert.ToHexStringLower(SHA256.HashData(Write(value)));

    public static string[] Closure(HarnessCase value)
    {
        var components = value.Components.ToDictionary(x => x.Id, StringComparer.Ordinal);
        var visited = new HashSet<string>(StringComparer.Ordinal);
        var active = new HashSet<string>(StringComparer.Ordinal);
        var result = new List<string>();
        void Visit(string id)
        {
            if (visited.Contains(id)) return;
            if (!components.TryGetValue(id, out var component)) throw new InvalidDataException("HARNESS.COMPONENT.UNKNOWN:" + id);
            if (!active.Add(id)) throw new InvalidDataException("HARNESS.COMPONENT.CYCLE:" + id);
            foreach (var next in component.Dependencies.Order(StringComparer.Ordinal)) Visit(next);
            active.Remove(id); visited.Add(id); result.Add(id);
        }
        // Validate even dormant authored components; no dangling/cyclic definition can hide behind the root list.
        foreach (var id in components.Keys.Order(StringComparer.Ordinal)) Visit(id);
        visited.Clear(); result.Clear();
        foreach (var root in value.Roots.Order(StringComparer.Ordinal)) Visit(root);
        return result.ToArray();
    }

    public static void Validate(HarnessCase value)
    {
        ArgumentNullException.ThrowIfNull(value);
        if (value.Version != 1 || string.IsNullOrWhiteSpace(value.Id) || value.Id.Length > 128
            || !Hash(value.ReferenceManifestSha256) || value.StartUtc.Offset != TimeSpan.Zero
            || value.ExclusiveEndUtc.Offset != TimeSpan.Zero || value.StartUtc >= value.ExclusiveEndUtc
            || value.Funding is null || value.Lifecycle is null || value.Publications is null
            || value.Sources is null || value.Components is null || value.Roots is not { Length: > 0 and <= 512 }
            || value.Components.Length is 0 or > 512 || value.Sources.Length > 512 || value.Publications.Length > 512)
            throw new InvalidDataException("HARNESS.CASE.INVALID");
        value.Funding.Validate(); value.Lifecycle.Validate();
        if (Math.Abs((long)value.Lifecycle.SignedQuantity) > value.Funding.MaximumContracts)
            throw new InvalidDataException("HARNESS.LIFECYCLE.CONTRACT_LIMIT");
        var sourceIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var source in value.Sources)
        {
            if (source is null || string.IsNullOrWhiteSpace(source.Id) || !sourceIds.Add(source.Id)
                || !Enum.IsDefined(source.Kind) || !Hash(source.Sha256) || source.Bytes <= 0
                || !LocalPath(source.RelativePath) || string.IsNullOrWhiteSpace(source.Schema)
                || string.IsNullOrWhiteSpace(source.ProducerVersion) || source.Contracts is null
                || source.CoverageStartUtc.Offset != TimeSpan.Zero || source.CoverageExclusiveEndUtc.Offset != TimeSpan.Zero
                || source.AvailableAtUtc.Offset != TimeSpan.Zero || source.CoverageStartUtc >= source.CoverageExclusiveEndUtc)
                throw new InvalidDataException("HARNESS.SOURCE.INVALID");
        }
        foreach (var publication in value.Publications)
            if (publication is null || string.IsNullOrWhiteSpace(publication.Component) || publication.SetId == Guid.Empty
                || publication.Version <= 0 || !Hash(publication.PayloadSha256) || string.IsNullOrWhiteSpace(publication.Scope)
                || publication.AssignmentRevision <= 0 || publication.AvailableAtUtc.Offset != TimeSpan.Zero
                || publication.EffectiveFromUtc.Offset != TimeSpan.Zero || publication.AvailableAtUtc > value.StartUtc
                || publication.EffectiveFromUtc > value.StartUtc)
                throw new InvalidDataException("HARNESS.PUBLICATION.NOT_CAUSALLY_EFFECTIVE");
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var component in value.Components)
        {
            if (component is null || string.IsNullOrWhiteSpace(component.Id) || !ids.Add(component.Id)
                || component.Dependencies is null || component.SourceIds is null || component.RequiredApiSignatures is null
                || component.LogicalTimerOwners is null || component.ExternalEffects is null
                || component.SourceIds.Any(id => !sourceIds.Contains(id)))
                throw new InvalidDataException("HARNESS.COMPONENT.INVALID");
            foreach (var entries in new[] { component.Dependencies, component.SourceIds, component.RequiredApiSignatures,
                component.LogicalTimerOwners, component.ExternalEffects })
                if (entries.Any(string.IsNullOrWhiteSpace) || entries.Distinct(StringComparer.Ordinal).Count() != entries.Length)
                    throw new InvalidDataException("HARNESS.COMPONENT.DUPLICATE_OR_EMPTY_ENTRY");
        }
        if (value.Roots.Any(string.IsNullOrWhiteSpace) || value.Roots.Distinct(StringComparer.Ordinal).Count() != value.Roots.Length)
            throw new InvalidDataException("HARNESS.COMPONENT.INVALID_ROOTS");
        _ = Closure(value);
    }

    public static bool Hash(string? value) => value is { Length: 64 } && value.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f');

    internal static bool LocalPath(string? path) => !string.IsNullOrWhiteSpace(path) && !Path.IsPathRooted(path)
        && !path.Contains(':') && !path.Contains('\\') && !path.Any(char.IsControl)
        && path.Split('/').All(segment => segment.Length > 0 && segment is not "." and not ".."
            && !segment.EndsWith('.') && !segment.EndsWith(' ')
            && !segment.Any(c => "<>\"|?*".Contains(c)) && !ReservedDevice(segment));

    static bool ReservedDevice(string segment)
    {
        var name = segment.Split('.')[0].ToUpperInvariant();
        return name is "CON" or "PRN" or "AUX" or "NUL" or "CONIN$" or "CONOUT$"
            || name.Length == 4 && (name.StartsWith("COM") || name.StartsWith("LPT"))
                && (name[3] is >= '1' and <= '9' or '¹' or '²' or '³');
    }

    public static void RejectDuplicateProperties(ReadOnlySpan<byte> bytes)
    {
        var reader = new Utf8JsonReader(bytes, new JsonReaderOptions { MaxDepth = 64 });
        var objects = new Stack<HashSet<string>>();
        while (reader.Read())
        {
            if (reader.TokenType == JsonTokenType.StartObject) objects.Push(new(StringComparer.Ordinal));
            else if (reader.TokenType == JsonTokenType.EndObject) objects.Pop();
            else if (reader.TokenType == JsonTokenType.PropertyName && !objects.Peek().Add(reader.GetString()!))
                throw new InvalidDataException("HARNESS.JSON.DUPLICATE_PROPERTY:" + reader.GetString());
        }
    }
}
