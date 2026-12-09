using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using NSubstitute;
using TomasAI.IFM.Application.Backtesting.Control;
using TomasAI.IFM.Application.Backtesting.ResultViews;
using TomasAI.IFM.Domain.SystemAdmin.Shared.Backtesting.Run.Contracts;
using TomasAI.IFM.Domain.SystemAdmin.Shared.Backtesting.Run.Queries;
using TomasAI.IFM.Shared.EventSourcing;

namespace TomasAI.IFM.Application.Backtesting.UnitTests.Control;

public sealed partial class BacktestingProcessRunEffectsTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task Results_final_observation_prefix_requires_verified_failure_and_known_qualifier(bool verified, bool unknown)
    {
        using var f = new Fixture(); await f.InitializeAsync();
        var run = f.Effect.Run with { Stage = BacktestingRunStage.Completed };
        var invocation = await FrozenInvocationForResults(f);
        var input = (await f.Inputs.ReadForRunAsync(run, default)).Input;
        var data = ResultsData(run, input);
        data = Rehash(data with { Scope = data.Scope with { IsTerminal = false } });
        var store = new BacktestingResultsFileStore(Path.Combine(invocation.MutableDirectory, "readonly-results"), run.Id.Value, run.Generation);
        var artifact = await store.PublishAsync(data, default);
        artifact = artifact with { Qualifier = unknown ? "UnknownObservationFailure" : BacktestingResultsArtifact.FinalObservationUnavailable };
        var workerDirectory = Path.GetDirectoryName(invocation.CompletionReceiptPath)!;
        Task Retain() => BacktestingRetainedResults.RetainAsync(run, input, invocation.MutableDirectory,
            workerDirectory, artifact, default, verifiedFinalObservationFailure: verified);
        if (!verified || unknown)
        {
            await Assert.ThrowsAsync<InvalidDataException>(Retain);
            Assert.False(File.Exists(Path.Combine(workerDirectory, "results", "current.json")));
            return;
        }
        await Retain();
        Directory.Delete(invocation.MutableDirectory, true); // Exact fixture-owned target.
        await BacktestingRetainedResults.RequireRetainedAsync(run, input, workerDirectory, artifact, default);
        var saved = await BacktestingRetainedResults.ReadAsync(run, input, workerDirectory, null, default);
        Assert.NotNull(saved); Assert.False(saved.Scope.IsTerminal);
        Assert.Equal(JsonSerializer.SerializeToUtf8Bytes(data, BacktestingResultsDataReader.Json),
            JsonSerializer.SerializeToUtf8Bytes(saved, BacktestingResultsDataReader.Json));
        Assert.Equal(BacktestingResultsArtifact.FinalObservationUnavailable,
            await BacktestingRetainedResults.ReadQualifierAsync(workerDirectory, default));
    }

    [Fact]
    public async Task Results_retention_survives_owned_mutable_retirement_and_only_reads_immutable_files()
    {
        using var f = new Fixture(); await f.InitializeAsync();
        var run = f.Effect.Run with { Stage = BacktestingRunStage.Completed };
        var invocation = await FrozenInvocationForResults(f);
        var input = await f.Inputs.ReadForRunAsync(run, default);
        var data = ResultsData(run, input.Input);
        var store = new BacktestingResultsFileStore(Path.Combine(invocation.MutableDirectory, "readonly-results"), run.Id.Value, run.Generation);
        var artifact = await store.PublishAsync(data, default); var bytes = await File.ReadAllBytesAsync(artifact.Path);
        var workerDirectory = Path.GetDirectoryName(invocation.CompletionReceiptPath)!;
        await BacktestingRetainedResults.RetainAsync(run, input.Input, invocation.MutableDirectory, workerDirectory, artifact, default);
        Directory.Delete(invocation.MutableDirectory, true); // Exact test-owned mutable target only.
        var saved = await BacktestingRetainedResults.ReadAsync(run, input.Input, workerDirectory, null, default);
        Assert.NotNull(saved);
        Assert.Equal(bytes, JsonSerializer.SerializeToUtf8Bytes(saved, BacktestingResultsDataReader.Json));
        var page = BacktestingResultsDataReader.Positions(saved, "2026-11-04", "all", limit: 1);
        Assert.Single(page.Positions); Assert.NotNull(page.NextCursor);
        var next = BacktestingResultsDataReader.Positions(saved, "2026-11-04", "all", page.NextCursor, 1);
        Assert.Single(next.Positions); Assert.NotEqual(page.Positions[0].PositionId, next.Positions[0].PositionId);
        Assert.Throws<ArgumentException>(() => BacktestingResultsDataReader.Positions(saved, "2026-11-04", "open", page.NextCursor));
        Assert.Single(BacktestingResultsDataReader.Positions(saved, "run", "closed").Positions);
        Assert.Single(BacktestingResultsDataReader.Positions(saved, "run", "open").Positions);
        Assert.Equal(2, BacktestingResultsDataReader.Detail(saved, "closed-position", "run").Fills.Length);
        Assert.Empty(f.Workers.ReceivedCalls()); Assert.Empty(f.Resources.ReceivedCalls());
    }

    [Theory]
    [InlineData("bytes")]
    [InlineData("hash")]
    [InlineData("foreign-path")]
    [InlineData("foreign-source")]
    [InlineData("foreign-run")]
    [InlineData("nonterminal")]
    public async Task Results_retention_rejects_foreign_or_unqualified_artifacts(string fault)
    {
        using var f = new Fixture(); await f.InitializeAsync(); var run = f.Effect.Run with { Stage = BacktestingRunStage.Completed };
        var invocation = await FrozenInvocationForResults(f); var input = (await f.Inputs.ReadForRunAsync(run, default)).Input;
        var data = ResultsData(run, input);
        if (fault == "foreign-source") data = Rehash(data with { Scope = data.Scope with { SourceManifestSha256 = new('f', 64) } });
        if (fault == "foreign-run") data = Rehash(data with { Scope = data.Scope with { RunId = Guid.NewGuid() } });
        if (fault == "nonterminal") data = Rehash(data with { Scope = data.Scope with { IsTerminal = false } });
        var store = new BacktestingResultsFileStore(Path.Combine(invocation.MutableDirectory, "readonly-results"), data.Scope.RunId, run.Generation);
        var artifact = await store.PublishAsync(data, default);
        if (fault == "bytes") artifact = artifact with { Bytes = artifact.Bytes + 1 };
        if (fault == "hash") artifact = artifact with { Sha256 = new('0', 64) };
        if (fault == "foreign-path")
        {
            var foreign = Path.Combine(f.Root, "foreign-result.json"); File.Copy(artifact.Path, foreign); artifact = artifact with { Path = foreign };
        }
        var directory = Path.GetDirectoryName(invocation.CompletionReceiptPath)!;
        await Assert.ThrowsAsync<InvalidDataException>(() => BacktestingRetainedResults.RetainAsync(run, input,
            invocation.MutableDirectory, directory, artifact, default));
        Assert.False(File.Exists(Path.Combine(directory, "results", "current.json")));
    }

    [Fact]
    public async Task Results_cache_rejects_changed_bytes_and_stale_cross_revision_cursors()
    {
        using var f = new Fixture(); await f.InitializeAsync(); var run = f.Effect.Run;
        var input = (await f.Inputs.ReadForRunAsync(run, default)).Input;
        var data = ResultsData(run, input); var store = new BacktestingResultsFileStore(Path.Combine(f.Root, "result-cache"), run.Id.Value, run.Generation);
        var artifact = await store.PublishAsync(data, default);
        var cursor = BacktestingResultsDataReader.Positions(data, "run", limit: 1).NextCursor;
        var next = Rehash(data with { Scope = data.Scope with { ObservedAtUtc = data.Scope.ObservedAtUtc.AddSeconds(1) } });
        await store.PublishAsync(next, default);
        Assert.Throws<ArgumentException>(() => BacktestingResultsDataReader.Positions(next, "run", after: cursor));
        Assert.Equal(data.Scope.Revision, (await store.ReadAsync(data.Scope.Revision, default))!.Scope.Revision);
        await File.WriteAllTextAsync(artifact.Path, "{}");
        await Assert.ThrowsAsync<InvalidDataException>(() => store.ReadAsync(data.Scope.Revision, default));
        var large = Path.Combine(f.Root, "oversized-results.json");
        using (var file = File.Create(large)) file.SetLength(BacktestingResultsDataReader.MaximumBytes + 1L);
        await Assert.ThrowsAsync<InvalidDataException>(() => BacktestingResultsFileStore.ReadBounded(large, BacktestingResultsDataReader.MaximumBytes, default));
    }

    [Fact]
    public async Task Actual_control_Results_routes_return_transient_then_retained_pages_and_fence_generation()
    {
        using var f = new Fixture(); await f.InitializeAsync(); var run = f.Effect.Run with { Stage = BacktestingRunStage.Completed };
        var input = (await f.Inputs.ReadForRunAsync(run, default)).Input;
        f.Actors.RequestAsync<BacktestingRun, GetSystemAdminBacktestingRunQuery>(Arg.Any<GetSystemAdminBacktestingRunQuery>(), Arg.Any<CancellationToken>())
            .Returns(_ => ValueTask.FromResult<ServiceResult<BacktestingRun>>(new ServiceOk<BacktestingRun>(run)));
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Backtesting", Args = [] });
        builder.Logging.ClearProviders(); builder.WebHost.UseKestrel(server => server.Listen(IPAddress.Loopback, 0));
        var ready = new Ready(); builder.Services.AddSingleton(f.Actors);
        builder.Services.AddSingleton<IBacktestingControlReadiness>(ready); builder.Services.AddSingleton<IBacktestingRunAdmissionReadiness>(ready);
        builder.Services.AddSingleton<BacktestingControlGateway>(); builder.Services.AddSingleton(f.Inputs);
        builder.Services.AddSingleton<IBacktestingControlInputPreparation>(f.Inputs); builder.Services.AddSingleton(f.Options);
        builder.Services.AddSingleton(f.Effects); builder.Services.AddSingleton<BacktestingControlOutput>();
        await using var app = builder.Build(); const string token = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
        app.MapBacktestingControl(new(token)); await app.StartAsync();
        using var client = new HttpClient { BaseAddress = new(app.Urls.Single()) };
        var path = $"/api/backtesting/runs/{run.Id.Value}/results";
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync(path)).StatusCode);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        client.DefaultRequestHeaders.Add("X-IFM-Backtesting-Run", run.Id.Value.ToString());
        client.DefaultRequestHeaders.Add("X-IFM-Backtesting-Generation", run.Generation.ToString());
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await client.GetAsync(path)).StatusCode);
        var mutable = Path.Combine(f.Root, "results-mutable"); var data = ResultsData(run, input);
        var artifact = await new BacktestingResultsFileStore(Path.Combine(mutable, "readonly-results"), run.Id.Value, run.Generation).PublishAsync(data, default);
        await BacktestingRetainedResults.RetainAsync(run, input, mutable, Path.Combine(f.Root, "control", "workers", run.Id.Value.ToString("N")), artifact, default);
        foreach (var suffix in new[] { "", "?parent=2026", "?parent=2026-11", "/positions?period=2026-11-04&state=closed", "/positions/closed-position?period=2026-11-04" })
            Assert.Equal(HttpStatusCode.OK, (await client.GetAsync(path + suffix)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await client.GetAsync(path + "?limit=0")).StatusCode);
        client.DefaultRequestHeaders.Remove("X-IFM-Backtesting-Generation"); client.DefaultRequestHeaders.Add("X-IFM-Backtesting-Generation", "2");
        Assert.Equal(HttpStatusCode.Conflict, (await client.GetAsync(path)).StatusCode);
        Assert.Empty(f.Workers.ReceivedCalls()); Assert.Empty(f.Resources.ReceivedCalls());
        Assert.DoesNotContain(f.Actors.ReceivedCalls(), call => call.GetMethodInfo().Name == "SendAsync");
        await app.StopAsync();
    }

    static async Task<BacktestingWorkerInvocation> FrozenInvocationForResults(Fixture f)
    {
        // Produce the ordinary immutable invocation without a real worker launch.
        f.Workers.PrepareAsync(Arg.Any<BacktestingWorkerInvocation>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(async call =>
            {
                var invocation = call.Arg<BacktestingWorkerInvocation>(); Directory.CreateDirectory(invocation.MutableDirectory);
                var invocationPath = call.ArgAt<string>(1); Directory.CreateDirectory(Path.GetDirectoryName(invocationPath)!);
                await File.WriteAllBytesAsync(invocationPath, JsonSerializer.SerializeToUtf8Bytes(invocation));
                var path = Path.Combine(invocation.MutableDirectory, "result-fixture-ready.json");
                var bytes = JsonSerializer.SerializeToUtf8Bytes(new { Scope = "Synthetic Results boundary only" }); await File.WriteAllBytesAsync(path, bytes);
                return new BacktestingWorkerReadiness(1, invocation.Run.Id.Value, invocation.Run.Generation, invocation.Run.RequestSha256,
                    invocation.Run.TargetRegistrySha256, invocation.Controller, "Running", true, true, true, path, BacktestingControlEvidence.Hash(bytes));
            });
        await f.Effects.PrepareAsync(f.Effect, default);
        var result = await f.Effects.ReadInvocationAsync(f.Effect.Run, default);
        f.Workers.ClearReceivedCalls(); return result;
    }
    static BacktestingResultsData Rehash(BacktestingResultsData data) => data with { Scope = data.Scope with { Revision = BacktestingResultsDataReader.Revision(data) } };
    static BacktestingResultsData ResultsData(BacktestingRun run, BacktestingStartInput input)
    {
        var at = DateTimeOffset.Parse("2026-11-04T14:38:00Z"); var date = new DateOnly(2026, 11, 4);
        ResultTradeFact Trade(string id, bool closed)
        {
            var attempt = Guid.NewGuid();
            var open = new ResultFillFact(Guid.NewGuid(), attempt, Guid.NewGuid(), Guid.NewGuid(), "open-" + id, "ES20261218", 1, 6002.25m, 1, at.AddMinutes(-5));
            var close = new ResultFillFact(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), open.TradeLegId, "close-" + id, "ES20261218", -1, 6009.75m, 1, at.AddMinutes(-4));
            return new(id + "-position", id + "-trade", attempt, "Synthetic Results boundary only", "ES20261218", 50, Guid.NewGuid(), Guid.NewGuid(),
                "Synthetic detector", date, [open], closed ? [close] : []);
        }
        return Rehash(new(1, new(run.Id.Value, run.Generation, run.RequestSha256, run.TargetRegistrySha256, input.SourceManifestSha256,
            input.StrategyPresetSha256, 701, 101, "", at, at, 1, "Synthetic committed DTO boundary only", at.AddSeconds(-1), at, true,
            new Dictionary<string, string>()), [new(date, at.AddHours(-1), at)], [Trade("closed", true), Trade("open", false)], [], [], false));
    }
}
