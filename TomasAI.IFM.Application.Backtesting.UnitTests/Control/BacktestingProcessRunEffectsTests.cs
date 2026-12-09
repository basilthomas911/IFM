using System.Diagnostics;
using System.Text.Json;
using NSubstitute;
using TomasAI.IFM.Application.Backtesting.Control;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.Backtesting.Reset;
using TomasAI.IFM.Application.HostLifecycle.StackOwnership;
using TomasAI.IFM.Domain.SystemAdmin.Shared.Backtesting.Run.Contracts;
using TomasAI.IFM.Domain.SystemAdmin.Shared.Backtesting.Run.Queries;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.EventSourcing;

namespace TomasAI.IFM.Application.Backtesting.UnitTests.Control;

/// <summary>Concrete effect/receipt mechanics with a synthetic worker boundary;
/// no resources, runtime, orders or historical results are created.</summary>
public sealed partial class BacktestingProcessRunEffectsTests
{
    sealed class Ready : IBacktestingControlReadiness, IBacktestingRunAdmissionReadiness
    { public bool IsReady => true; public bool TradingBusinessActivated => false; public bool IsQualified => true; public string? UnavailableReason => null; }
    sealed class Fixture : IDisposable
    {
        internal readonly string Root = Path.Combine(Path.GetTempPath(), "ifm-effects-unit-" + Guid.NewGuid().ToString("N"));
        internal readonly IActorService Actors = Substitute.For<IActorService>();
        internal readonly IBacktestingWorkerProcess Workers = Substitute.For<IBacktestingWorkerProcess>();
        internal readonly IBacktestingResourceProcess Resources = Substitute.For<IBacktestingResourceProcess>();
        internal readonly StackSessionLease Lease;
        internal readonly BacktestingFrozenInputPreparation Inputs;
        internal readonly BacktestingHostOptions Options;
        internal readonly BacktestingProcessRunEffects Effects;
        internal BacktestingRunEffect Effect = null!;
        internal Fixture(string? workerScript = null)
        {
            Directory.CreateDirectory(Root); Lease = StackSessionLease.Acquire(Root, StackMode.Backtesting, Path.Combine(Root, "ownership"));
            var source = Path.Combine(Root, "source.json"); var preset = Path.Combine(Root, "preset.json");
            File.WriteAllText(source, JsonSerializer.Serialize(BacktestingSyntheticSourceFixture.Create(Root, new(2026, 11, 4))));
            File.WriteAllText(preset, "{\"SyntheticPreset\":true}");
            var ready = new Ready(); var gateway = new BacktestingControlGateway(Actors, ready, ready);
            Actors.RequestAsync<BacktestingControlStatus, GetSystemAdminBacktestingStatusQuery>(Arg.Any<GetSystemAdminBacktestingStatusQuery>(), Arg.Any<CancellationToken>())
                .Returns(_ => ValueTask.FromResult<ServiceResult<BacktestingControlStatus>>(new ServiceOk<BacktestingControlStatus>(new(null, null))));
            Inputs = new(gateway, new('a', 32), Root, new Dictionary<string, string>
                { ["ifm-backtest-postgres"] = new('b', 64), ["ifm-backtest-scylla"] = new('c', 64), ["ifm-backtest-nats"] = new('d', 64) },
                [new(new("Synthetic effect mechanics only", BacktestingControlEvidence.Hash(File.ReadAllBytes(source)), BacktestingControlEvidence.Hash(File.ReadAllBytes(preset)), new(2026, 11, 4), new(2026, 11, 4)), source, preset)]);
            Options = new(1, Root, Root, Path.Combine(Root, "ownership"), Path.Combine(Root, "protected-secrets", "credentials.json"),
                source, source, source, null, source, source, source, 22545, [], TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1));
            if (workerScript is not null)
            {
                var script = Path.Combine(Root, "synthetic_stopped_archive_worker.py"); File.WriteAllText(script, workerScript);
                Options = Options with { WorkerExecutablePath = "C:/Python312/python.exe", WorkerAssemblyPath = script,
                    WorkerReadinessTimeout = TimeSpan.FromSeconds(10), WorkerStopTimeout = TimeSpan.FromSeconds(3) };
                Workers = new BacktestingOwnedWorkerProcess(Options, Lease);
            }
            Effects = new(Inputs, new(Resources), Workers, Options, Lease);
        }
        internal async Task InitializeAsync()
        {
            var choice = Assert.Single(await Inputs.ListAsync(default));
            var start = new BacktestingStartInput(Guid.NewGuid(), choice.FirstDate, choice.LastDate, 50_000, choice.SourceManifestSha256, choice.StrategyPresetSha256);
            var prepared = await Inputs.PrepareAsync(start, default);
            var run = new BacktestingRun { Id = prepared.RunId, Generation = prepared.Generation, Revision = 3, OperationId = prepared.OperationId,
                Stage = BacktestingRunStage.Reset, RequestSha256 = prepared.RequestSha256, TargetRegistrySha256 = prepared.TargetRegistrySha256,
                InfrastructureInstance = prepared.InfrastructureInstance, PredecessorFenceRequired = true, PreviousTargetSha256 = "" };
            Effect = BacktestingRunEffect.Create(run, "Reset");
            var targets = new BacktestingRunTargets(new ReplayGeneration(run.Id.Value, run.Generation), run.InfrastructureInstance, Root);
            var path = Path.Combine(Path.GetDirectoryName(Options.CredentialsPath)!, "generations", Path.GetFileName(targets.MutableDirectory) + ".json");
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var marker = JsonSerializer.Serialize(new { Instance = run.InfrastructureInstance, RunId = run.Id.Value, run.Generation, TargetSha256 = run.TargetRegistrySha256 });
            await File.WriteAllBytesAsync(path, JsonSerializer.SerializeToUtf8Bytes(new { Owner = marker, State = "Prepared",
                Secrets = new Dictionary<string, string> { ["pg"] = new('a', 64), ["scylla"] = new('b', 64), ["nats"] = new('c', 64), ["nats-reset"] = new('d', 64) } }));
        }
        public void Dispose() { if(Workers is IAsyncDisposable actual)actual.DisposeAsync().AsTask().GetAwaiter().GetResult(); Inputs.Dispose(); Lease.Dispose(); Directory.Delete(Root, true); }
    }

    [Fact]
    public async Task PreparationPassesOnlyRuntimeCredentialsAndRequiresActualRetainedReadinessEvidence()
    {
        using var f = new Fixture(); await f.InitializeAsync(); BacktestingWorkerInvocation? invocation = null;
        f.Workers.PrepareAsync(Arg.Any<BacktestingWorkerInvocation>(), Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(async call =>
        {
            invocation = call.Arg<BacktestingWorkerInvocation>();
            using var metadata = JsonDocument.Parse(await File.ReadAllBytesAsync(invocation.GenerationMetadataPath));
            Assert.Equal(new[] { "nats", "pg", "scylla" }, metadata.RootElement.GetProperty("Secrets").EnumerateObject().Select(value => value.Name).Order(StringComparer.Ordinal));
            Directory.CreateDirectory(invocation.MutableDirectory); var path = Path.Combine(invocation.MutableDirectory, "synthetic-readiness.json");
            var proof = JsonSerializer.SerializeToUtf8Bytes(new { Scope = "SyntheticControlPreparationOnly", NoHistoricalClaim = true }); await File.WriteAllBytesAsync(path, proof);
            using var process = Process.GetCurrentProcess();
            return new BacktestingWorkerReadiness(1, invocation.Run.Id.Value, invocation.Run.Generation, invocation.Run.RequestSha256,
                invocation.Run.TargetRegistrySha256, StackProcessIdentity.Capture(process), "Running", true, true, true, path, BacktestingControlEvidence.Hash(proof));
        });
        var receipt = await f.Effects.PrepareAsync(f.Effect, default); receipt.Require(f.Effect);
        Assert.NotNull(invocation); Assert.Contains("runtime", invocation!.GenerationMetadataPath);
        Assert.Empty(f.Resources.ReceivedCalls());
        Assert.Equal(BacktestingRunStage.Reset, f.Effect.Run.Stage); // Only the actor may advance it.
    }

    [Fact]
    public async Task PreparationRejectsChangedReadinessEvidenceBeforeRetainingSuccess()
    {
        using var f = new Fixture(); await f.InitializeAsync();
        f.Workers.PrepareAsync(Arg.Any<BacktestingWorkerInvocation>(), Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(async call =>
        {
            var invocation = call.Arg<BacktestingWorkerInvocation>();
            Directory.CreateDirectory(invocation.MutableDirectory);
            var path = Path.Combine(invocation.MutableDirectory, "synthetic-readiness.json");
            await File.WriteAllTextAsync(path, "{\"Changed\":true}");
            using var process = Process.GetCurrentProcess();
            return new BacktestingWorkerReadiness(1, invocation.Run.Id.Value, invocation.Run.Generation, invocation.Run.RequestSha256,
                invocation.Run.TargetRegistrySha256, StackProcessIdentity.Capture(process), "Running", true, true, true, path, new('e', 64));
        });
        var error = await Assert.ThrowsAsync<InvalidDataException>(() => f.Effects.PrepareAsync(f.Effect, default));
        Assert.Equal("BACKTEST.EFFECT.READINESS_EVIDENCE_CHANGED", error.Message);
        Assert.False(Directory.Exists(Path.Combine(f.Root, "control", "effects")));
        Assert.Empty(f.Resources.ReceivedCalls());
    }
}
