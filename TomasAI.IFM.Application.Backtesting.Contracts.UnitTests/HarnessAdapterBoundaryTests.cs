using System.Security.Cryptography;
using System.Text.Json;
using TomasAI.IFM.Application.Backtesting.CaseData;

namespace TomasAI.IFM.Application.Backtesting.Contracts.UnitTests;

public sealed class HarnessAdapterBoundaryTests
{
    [Fact]
    public void Capabilities_do_not_pass_for_missing_apis_timers_or_effect_owners()
    {
        var scope = new HarnessRunScope(Guid.NewGuid(), 1, Path.GetTempPath());
        var registry = new HarnessCapabilities(scope); var c = HarnessCaseTests.Case();
        var adapter = new object();
        registry.Bind(new("producer", adapter, HarnessAdapterBinding.ImplementationHash(adapter), new HashSet<string>(), new HashSet<string>(),
            new Dictionary<string, IHarnessEffectOwner>()));
        var result = registry.Resolve(c);
        Assert.False(result.Complete);
        Assert.Contains(result.Failures, x => x.Contains("unbound API"));
        Assert.Contains(result.Failures, x => x.Contains("unbound timer"));
        Assert.Contains(result.Failures, x => x.StartsWith("workflow:unbound adapter"));
        Assert.Throws<InvalidDataException>(result.RequireComplete);
    }

    [Fact]
    public void Effect_ownership_cannot_be_reused_for_another_generation()
    {
        var scope = new HarnessRunScope(Guid.NewGuid(), 1, Path.GetTempPath());
        var registry = new HarnessCapabilities(scope with { Generation = 2 });
        var lease = new HarnessEffectLease("journal", scope);
        var adapter = new object();
        Assert.Throws<InvalidOperationException>(() => registry.Bind(new("producer", adapter, HarnessAdapterBinding.ImplementationHash(adapter),
            new HashSet<string>(), new HashSet<string>(), new Dictionary<string, IHarnessEffectOwner> { ["journal"] = lease })));
        Assert.Throws<InvalidDataException>(() => scope.ResolveMutableFile("../another-account/journal"));
    }

    [Fact]
    public void Authenticated_history_never_exposes_a_future_record_or_another_series()
    {
        var root = Path.Combine(Path.GetTempPath(), "ifm-case-archive-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var c = HarnessCaseTests.Case(); var cut = c.StartUtc;
            var records = new[] {
                new HarnessObservation<decimal>("ES20261218", "Daily", 1, cut.AddDays(-1), cut.AddHours(-1), 1, "normal.v1", 6000),
                new HarnessObservation<decimal>("ES20261218", "Daily", 2, cut, cut.AddSeconds(1), 1, "normal.v1", 9000)
            };
            var bytes = JsonSerializer.SerializeToUtf8Bytes(records); File.WriteAllBytes(Path.Combine(root, "history.json"), bytes);
            var descriptor = c.Sources[0] with { RelativePath = "history.json", Bytes = bytes.Length,
                Sha256 = Convert.ToHexStringLower(SHA256.HashData(bytes)), CoverageExclusiveEndUtc = cut.AddDays(1) };
            var archive = HarnessArchive<decimal>.Open(root, descriptor);
            Assert.Equal(6000m, Assert.Single(archive.Read("ES20261218", "Daily", cut, 200)).Value);
            Assert.Equal(2, archive.Read("ES20261218", "Daily", cut.AddSeconds(1), 200).Length);
            Assert.Throws<InvalidDataException>(() => archive.Read("VX20261216", "Daily", cut, 200));
            bytes[^2] ^= 1; File.WriteAllBytes(Path.Combine(root, "history.json"), bytes);
            Assert.Throws<InvalidDataException>(() => HarnessArchive<decimal>.Open(root, descriptor));
        }
        finally { Directory.Delete(root, true); }
    }
}
