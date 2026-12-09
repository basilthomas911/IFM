using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using NSubstitute;
using Microsoft.Extensions.DependencyInjection;
using TomasAI.IFM.Application.Backtesting.Control;
using TomasAI.IFM.Application.Backtesting.MarketData;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.Backtesting.Worker.Sessions;
using TomasAI.IFM.Application.Backtesting.RunHost;
using TomasAI.IFM.Application.HostLifecycle.StackOwnership;
using TomasAI.IFM.Application.MarketData.Databento.Historical;
using TomasAI.IFM.Application.MarketData.Rust.Replay;

namespace TomasAI.IFM.Application.Backtesting.RunHost.UnitTests;

/// <summary>Captured genuine ES definition through the exact offline native
/// Definition/Future boundary. No archive coverage or historical trade claim.</summary>
public sealed class ReplayGenuineDefinitionEconomicsTests
{
    sealed class NativeFactAttribute : FactAttribute
    { public NativeFactAttribute() { if (Environment.GetEnvironmentVariable("IFM_TEST_REPLAY_SESSION_PROCESS") is not { Length: > 0 }) Skip = "Requires the explicitly selected frozen offline replay engine."; } }
    sealed class NativeTheoryAttribute : TheoryAttribute
    { public NativeTheoryAttribute() { if (Environment.GetEnvironmentVariable("IFM_TEST_REPLAY_SESSION_PROCESS") is not { Length: > 0 }) Skip = "Requires the explicitly selected frozen offline replay engine."; } }
    sealed class Fixture : IAsyncDisposable
    {
        internal readonly string Root = Path.Combine(Path.GetTempPath(), "ifm-genuine-definition-" + Guid.NewGuid().ToString("N"));
        internal readonly BacktestingFileReplayProcess Native;
        internal Fixture()
        {
            Directory.CreateDirectory(Root); var path = Environment.GetEnvironmentVariable("IFM_TEST_REPLAY_SESSION_PROCESS")!;
            var executable = new ReplayLocalFile(path, new FileInfo(path).Length, Sha(File.ReadAllBytes(path)));
            Native = new(executable, Root, Guid.NewGuid(), 1, Guid.NewGuid(), new(2026, 11, 4),
                DateTimeOffset.Parse("2026-11-03T23:00:00Z"), TimeSpan.FromSeconds(10));
        }
        internal async Task ValidateAsync(string raw)
        {
            var path = Path.Combine(Root, Guid.NewGuid().ToString("N") + ".jsonl"); var sourceHash = Sha(System.Text.Encoding.UTF8.GetBytes(raw));
            var prepared = JsonSerializer.SerializeToUtf8Bytes(new { Version = 1, Dataset = "GLBX.MDP3", SourceSha256 = sourceHash, Ordinal = 1, Json = raw });
            var bytes = prepared.Concat(new byte[] { 10 }).ToArray(); await File.WriteAllBytesAsync(path, bytes);
            var start = DateTimeOffset.Parse("2026-11-03T23:00:00Z");
            var source = new ReplayEsDataset(1, null!, null!, new("GLBX.MDP3", sourceHash, path, bytes.Length, Sha(bytes)), null!, null!, [],
                "ES20261218", "ESZ6", 10252, 1, new(2026, 11, 4), start, start.AddMinutes(5), start.AddHours(23));
            await new ReplaySessionPlanPreflight(new CmeFuturesMarketSessionCalendar(), Substitute.For<IReplayMarketArchiveDecoder>(),
                Native.ProjectDefinition, Native.ProjectFuture).ValidateDefinitionAsync(source, default);
        }
        public async ValueTask DisposeAsync() { await Native.DisposeAsync(); Directory.Delete(Root, true); }
    }
    static string Genuine()
    {
        var bytes = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "genuine-esz6-definition-20261103.json"));
        Assert.Equal("8987fb80d288db98fa3bfa6d055f374e0c03ec1cac71f8ed612b97174ff8daad", Sha(bytes));
        return System.Text.Encoding.UTF8.GetString(bytes);
    }
    static string Sha(byte[] value) => Convert.ToHexStringLower(SHA256.HashData(value));

    [NativeFact]
    public async Task ActualNativePreflightFailureBlocksHostBodyAndJoinsTheOwnedChildWithoutResolvingActors()
    {
        await using var fixture = new Fixture(); var identity = fixture.Native.ProcessIdentity;
        await using var services = new ServiceCollection().BuildServiceProvider();
        var run = Substitute.For<IReplayApplicationRun>();
        var clock = new ReplayTimeProvider(DateTimeOffset.Parse("2026-11-03T23:00:00Z"), new(Guid.NewGuid(), 1));
        var value = JsonNode.Parse(Genuine())!.AsObject(); value.Remove("unit_of_measure_qty"); value.Remove("display_factor"); value.Remove("min_price_increment_amount");
        run.PrepareSourcesAsync(services, clock, Arg.Any<CancellationToken>()).Returns(_ => fixture.ValidateAsync(value.ToJsonString()));
        var body = false; var actorResolved = false;
        var error = await Assert.ThrowsAsync<InvalidDataException>(() => ReplayApplicationStartupGate.RunAsync(run, services, clock,
            () => { body = true; return Task.CompletedTask; }, default));
        await ReplayApplicationStartupGate.StopStartedHostAsync(false,
            () => { actorResolved = true; return Task.CompletedTask; },
            () => { actorResolved = true; return Task.CompletedTask; },
            () => { actorResolved = true; return Task.CompletedTask; });
        await fixture.Native.DisposeAsync();
        Assert.Equal("BACKTEST.SESSION_PLAN.ES_DEFINITION_ECONOMICS_MISMATCH", error.Message);
        Assert.False(body); Assert.False(actorResolved);
        Assert.Equal(ProcessIdentityStatus.Missing, new StackProcessInspector().Inspect(identity));
        Assert.Equal(DateTimeOffset.Parse("2026-11-03T23:00:00Z"), clock.GetUtcNow());
    }

    [NativeFact]
    public async Task GenuineUndefinedDeliverableCountNormalizesToFiftyDollarsPerPointAndPasses()
    {
        await using var fixture = new Fixture(); var raw = Genuine();
        using var original = JsonDocument.Parse(raw); Assert.Equal(int.MaxValue, original.RootElement.GetProperty("contract_multiplier").GetInt32());
        var definition = fixture.Native.ProjectDefinition("GLBX.MDP3", raw); Assert.Null(definition.Summary.ContractMultiplier);
        var normalized = fixture.Native.ProjectFuture(definition, "ES20261218", null, true, false);
        Assert.Equal(50m, normalized.MultiplierValue); Assert.Equal(.25m, normalized.TickSize);
        Assert.Equal(new DateOnly(2026, 12, 18), normalized.LastTradeDate); Assert.Equal(1, normalized.SchemaVersion);
        Assert.Equal(Sha(System.Text.Encoding.UTF8.GetBytes(raw)), normalized.DefinitionDigest);
        await fixture.ValidateAsync(raw);
    }

    [NativeFact]
    public async Task DeliverableCountOneStillUsesTheSameQualifiedFiftyDollarPricePointEconomics()
    {
        await using var fixture = new Fixture(); var value = JsonNode.Parse(Genuine())!; value["contract_multiplier"] = 1;
        var raw = value.ToJsonString(); var definition = fixture.Native.ProjectDefinition("GLBX.MDP3", raw);
        Assert.Equal(1, definition.Summary.ContractMultiplier);
        Assert.Equal(50m, fixture.Native.ProjectFuture(definition, "ES20261218", null, true, false).MultiplierValue);
        await fixture.ValidateAsync(raw);
    }

    [NativeTheory]
    [InlineData("unknown-economics")]
    [InlineData("contradictory-economics")]
    [InlineData("normalized-one")]
    [InlineData("foreign-identity")]
    [InlineData("foreign-expiry")]
    [InlineData("wrong-tick")]
    [InlineData("wrong-currency")]
    [InlineData("wrong-point-unit")]
    public async Task UnknownContradictoryWrongNormalizedOrForeignDefinitionsRemainRejected(string defect)
    {
        await using var fixture = new Fixture(); var value = JsonNode.Parse(Genuine())!.AsObject();
        switch (defect)
        {
            case "unknown-economics": value.Remove("unit_of_measure_qty"); value.Remove("min_price_increment_amount"); value.Remove("display_factor"); break;
            case "contradictory-economics": value["unit_of_measure_qty"] = "10000000000"; break;
            case "normalized-one": value["unit_of_measure_qty"] = "1000000000"; value["min_price_increment_amount"] = "2500000"; break;
            case "foreign-identity": value["hd"]!["instrument_id"] = 999; break;
            case "foreign-expiry": value["expiration"] = "1797690600000000000"; break;
            case "wrong-tick": value["min_price_increment"] = "500000000"; break;
            case "wrong-currency": value["currency"] = "CAD"; break;
            case "wrong-point-unit": value["unit_of_measure"] = "BBL"; break;
            default: throw new ArgumentOutOfRangeException(nameof(defect));
        }
        var raw = value.ToJsonString();
        if (defect == "normalized-one")
            Assert.Equal(1m, fixture.Native.ProjectFuture(fixture.Native.ProjectDefinition("GLBX.MDP3", raw), "ES20261218", null, true, false).MultiplierValue);
        var error = await Assert.ThrowsAsync<InvalidDataException>(() => fixture.ValidateAsync(raw));
        Assert.Equal("BACKTEST.SESSION_PLAN.ES_DEFINITION_ECONOMICS_MISMATCH", error.Message);
    }
}
