using System.Security.Cryptography;
using System.Text.Json;
using TomasAI.IFM.Application.Backtesting.CaseData;

namespace TomasAI.IFM.Application.Backtesting.Contracts.UnitTests;

public sealed class HarnessCapabilityProfileTests
{
    static (HarnessCase Case, HarnessCapabilityProfile Profile) Prepare()
    {
        var c = HarnessCaseTests.Case();
        var bytes = JsonSerializer.SerializeToUtf8Bytes(new HarnessCapabilityProfileData(1, new string('d', 64), c.Components, c.Roots));
        var hash = Convert.ToHexStringLower(SHA256.HashData(bytes));
        return (c with { ReferenceManifestSha256 = hash }, new(bytes, hash, new string('d', 64)));
    }

    [Theory]
    [InlineData("root")][InlineData("component")][InlineData("timer")][InlineData("reference")]
    public void Case_cannot_weaken_or_replace_independently_pinned_development_requirements(string fault)
    {
        var (c, profile) = Prepare();
        c = fault switch {
            "root" => c with { Roots = ["producer"] },
            "component" => c with { Components = [c.Components[1] with { Dependencies = [] }] },
            "timer" => c with { Components = [c.Components[0] with { LogicalTimerOwners = [] }, c.Components[1]] },
            "reference" => c with { ReferenceManifestSha256 = new string('e', 64) },
            _ => throw new InvalidOperationException() };
        var registry = new HarnessCapabilities(new(Guid.NewGuid(), 1, Path.GetTempPath()));
        Assert.Throws<InvalidDataException>(() => registry.Resolve(c, profile));
    }

    [Fact]
    public void Profile_and_case_do_not_turn_missing_executable_adapters_into_support()
    {
        var (c, profile) = Prepare();
        profile.Read().Roots[0] = "producer";
        var registry = new HarnessCapabilities(new(Guid.NewGuid(), 1, Path.GetTempPath()));
        Assert.False(registry.Resolve(c, profile).Complete);
        Assert.Contains(registry.Resolve(c).Failures, failure => failure.StartsWith("reference:"));
    }

    [Fact]
    public void Profile_must_match_both_artifact_bytes_and_the_frozen_development_package()
    {
        var (c, profile) = Prepare();
        var bytes = JsonSerializer.SerializeToUtf8Bytes(profile.Read());
        Assert.Throws<InvalidDataException>(() => new HarnessCapabilityProfile(bytes, new string('a', 64), new string('d', 64)));
        Assert.Throws<InvalidDataException>(() => new HarnessCapabilityProfile(bytes, c.ReferenceManifestSha256, new string('a', 64)));
    }
}
