using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace TomasAI.IFM.Application.Backtesting.CaseData;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record HarnessCapabilityProfileData(int Version, string DevelopmentPackageManifestSha256,
    HarnessComponent[] Components, string[] Roots,HarnessResourceLimits? ResourceLimits=null);

public sealed record HarnessResourceLimits(int StartupCausalReceiptLimit);

/// <summary>A separately pinned host requirement graph. Case authors cannot remove enabled development requirements.</summary>
public sealed class HarnessCapabilityProfile
{
    readonly byte[] bytes;
    public string Sha256 { get; }
    static readonly JsonSerializerOptions Options = new() { UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        RespectRequiredConstructorParameters = true, MaxDepth = 64 };

    public HarnessCapabilityProfile(ReadOnlySpan<byte> input, string expectedSha256, string expectedDevelopmentPackageManifestSha256)
    {
        if (input.Length is 0 or > HarnessCaseReader.MaximumBytes || !HarnessCaseReader.Hash(expectedSha256)
            || !HarnessCaseReader.Hash(expectedDevelopmentPackageManifestSha256))
            throw new InvalidDataException("HARNESS.PROFILE.IDENTITY");
        bytes = input.ToArray(); Sha256 = Convert.ToHexStringLower(SHA256.HashData(bytes));
        if (Sha256 != expectedSha256) throw new InvalidDataException("HARNESS.PROFILE.HASH_MISMATCH");
        HarnessCaseReader.RejectDuplicateProperties(bytes);
        var data = Read();
        if (data.Version != 1 || data.DevelopmentPackageManifestSha256 != expectedDevelopmentPackageManifestSha256
            || data.Components is not { Length: > 0 and <= 512 } || data.Roots is not { Length: > 0 and <= 512 })
            throw new InvalidDataException("HARNESS.PROFILE.REFERENCE_MISMATCH");
        if(data.ResourceLimits is {} limits&&limits.StartupCausalReceiptLimit is <1 or >100_000)
            throw new InvalidDataException("HARNESS.PROFILE.RESOURCE_LIMIT_INVALID");
    }

    public HarnessCapabilityProfileData Read() => JsonSerializer.Deserialize<HarnessCapabilityProfileData>(bytes, Options)
        ?? throw new InvalidDataException("HARNESS.PROFILE.NULL");

    internal HarnessCase Require(HarnessCase value)
    {
        if (value.ReferenceManifestSha256 != Sha256) throw new InvalidDataException("HARNESS.PROFILE.CASE_REFERENCE_MISMATCH");
        var data = Read(); var components = value.Components.ToDictionary(x => x.Id, StringComparer.Ordinal);
        foreach (var requirement in data.Components)
        {
            if (requirement is null || !components.TryGetValue(requirement.Id, out var declared)
                || !Equivalent(requirement, declared))
                throw new InvalidDataException("HARNESS.PROFILE.REQUIRED_COMPONENT_CHANGED:" + requirement?.Id);
        }
        if (data.Roots.Except(value.Roots, StringComparer.Ordinal).Any())
            throw new InvalidDataException("HARNESS.PROFILE.REQUIRED_ROOT_OMITTED");
        return value;
    }

    static bool Equivalent(HarnessComponent a, HarnessComponent b) => a.Id == b.Id
        && Same(a.Dependencies, b.Dependencies) && Same(a.SourceIds, b.SourceIds)
        && Same(a.RequiredApiSignatures, b.RequiredApiSignatures) && Same(a.LogicalTimerOwners, b.LogicalTimerOwners)
        && Same(a.ExternalEffects, b.ExternalEffects);
    static bool Same(string[]? a, string[]? b) => a is not null && b is not null
        && a.Order(StringComparer.Ordinal).SequenceEqual(b.Order(StringComparer.Ordinal));
}
