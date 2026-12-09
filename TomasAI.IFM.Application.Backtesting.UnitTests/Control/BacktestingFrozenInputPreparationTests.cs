using System.Security.Cryptography;
using System.Text.Json;
using NSubstitute;
using TomasAI.IFM.Application.Backtesting.Control;
using TomasAI.IFM.Application.Backtesting.MarketData;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Domain.SystemAdmin.Shared.Backtesting.Run.Contracts;
using TomasAI.IFM.Domain.SystemAdmin.Shared.Backtesting.Run.Queries;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.EventSourcing;

namespace TomasAI.IFM.Application.Backtesting.UnitTests.Control;

public sealed class BacktestingFrozenInputPreparationTests
{
    sealed class Ready : IBacktestingControlReadiness, IBacktestingRunAdmissionReadiness
    { public bool IsReady => true; public bool TradingBusinessActivated => false; public bool IsQualified => false; public string? UnavailableReason => "No qualified trading worker in this unit test."; }
    sealed class Fixture : IDisposable
    {
        internal readonly string Root = Path.Combine(Path.GetTempPath(), "ifm-input-unit-" + Guid.NewGuid().ToString("N"));
        internal readonly IActorService Actors = Substitute.For<IActorService>();
        internal BacktestingRun? Current;
        internal readonly BacktestingControlGateway Gateway;
        internal readonly BacktestingLocalInput Local;
        internal readonly ReplayEsDataset Source;
        internal BacktestingStartInput Input { get; }
        internal Fixture()
        {
            Directory.CreateDirectory(Root);
            var source = Path.Combine(Root, "source.json"); var preset = Path.Combine(Root, "preset.json");
            Source = Dataset(new(2026, 11, 4));
            File.WriteAllText(source, JsonSerializer.Serialize(Source)); File.WriteAllText(preset, "{\"SyntheticUnitPreset\":true}");
            string Hash(string path) => Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(path)));
            Local = new(new("Unit mechanics only", Hash(source), Hash(preset), new(2026, 11, 4), new(2026, 11, 4)), source, preset);
            Input = new(Guid.NewGuid(), new(2026, 11, 4), new(2026, 11, 4), 50_000, Local.Choice.SourceManifestSha256, Local.Choice.StrategyPresetSha256);
            var ready = new Ready(); Gateway = new(Actors, ready, ready);
            Actors.RequestAsync<BacktestingControlStatus, GetSystemAdminBacktestingStatusQuery>(Arg.Any<GetSystemAdminBacktestingStatusQuery>(), Arg.Any<CancellationToken>())
                .Returns(_ => ValueTask.FromResult<ServiceResult<BacktestingControlStatus>>(new ServiceOk<BacktestingControlStatus>(new(Current is { IsTerminal: false } ? Current : null, Current))));
        }
        internal ReplayEsDataset Dataset(DateOnly date) => BacktestingSyntheticSourceFixture.Create(Root, date);
        internal BacktestingLocalInput WithSource(ReplayEsDataset source)
        {
            var path = Path.Combine(Root, Guid.NewGuid().ToString("N") + ".json"); File.WriteAllText(path, JsonSerializer.Serialize(source));
            return Local with { SourceManifestPath = path, Choice = Local.Choice with
                { SourceManifestSha256 = Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(path))) } };
        }
        internal BacktestingFrozenInputPreparation Preparation(params BacktestingLocalInput[] inputs) => new(Gateway, new('a', 32), Root,
            new Dictionary<string, string> { ["ifm-backtest-postgres"] = new('b', 64), ["ifm-backtest-scylla"] = new('c', 64), ["ifm-backtest-nats"] = new('d', 64) }, inputs.Length == 0 ? [Local] : inputs);
        public void Dispose() => Directory.Delete(Root, true); // Exact test-owned GUID directory.
    }

    [Fact]
    public async Task ConcurrentRetryAndControllerRestartReuseFrozenTargetsWithoutResetOrWorkerActivation()
    {
        using var f = new Fixture(); using var prepare = f.Preparation();
        var pair = await Task.WhenAll(prepare.PrepareAsync(f.Input, default), prepare.PrepareAsync(f.Input, default));
        Assert.Equal(pair[0], pair[1]); Assert.NotNull(pair[0].Predecessor); Assert.Null(pair[0].Predecessor!.RunId);
        using var restart = f.Preparation(); Assert.Equal(pair[0], await restart.PrepareAsync(f.Input, default));
        Assert.False(Directory.Exists(Path.Combine(f.Root, "runs")));
        Assert.All(f.Actors.ReceivedCalls(), call => Assert.StartsWith("RequestAsync", call.GetMethodInfo().Name));
    }

    [Fact]
    public async Task SameOperationCannotChangeInputsAndNewOperationGetsFreshTargets()
    {
        using var f = new Fixture(); using var prepare = f.Preparation(); var first = await prepare.PrepareAsync(f.Input, default);
        var conflict = await Assert.ThrowsAsync<BacktestingControlFailure>(() => prepare.PrepareAsync(f.Input with { InitialCapitalUsd = 60_000 }, default));
        Assert.Equal(409, conflict.Status);
        var next = await prepare.PrepareAsync(f.Input with { OperationId = Guid.NewGuid() }, default);
        Assert.NotEqual(first.RunId, next.RunId); Assert.NotEqual(first.TargetRegistrySha256, next.TargetRegistrySha256);
    }

    [Theory]
    [InlineData("[]")]
    [InlineData("null")]
    [InlineData("{\"QuoteProjection\":[]}")]
    [InlineData("{\"QuoteProjection\":{\"PolicyVersion\":\"other\",\"Capacity\":512}}")]
    [InlineData("{\"QuoteProjection\":{\"PolicyVersion\":\"Replay.FlatRawQuoteProjection.v1\",\"Capacity\":1}}")]
    [InlineData("{\"QuoteProjection\":{\"PolicyVersion\":\"Replay.FlatRawQuoteProjection.v1\",\"Capacity\":513}}")]
    [InlineData("{\"QuoteProjection\":{\"PolicyVersion\":\"Replay.FlatRawQuoteProjection.v1\",\"Capacity\":512,\"Unknown\":true}}")]
    public async Task Unsupported_quote_projection_is_rejected_before_actor_access_or_reset_artifacts(string json)
    {
        using var f = new Fixture();
        var path = Path.Combine(f.Root, "invalid-projection-preset.json"); File.WriteAllText(path, json);
        var selected = f.Local with { StrategyPresetPath = path, Choice = f.Local.Choice with
        { StrategyPresetSha256 = Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(path))) } };
        using var prepare = f.Preparation(selected);
        Assert.Empty(await prepare.ListAsync(default));
        var error = await Assert.ThrowsAsync<BacktestingControlFailure>(() => prepare.PrepareAsync(
            f.Input with { StrategyPresetSha256 = selected.Choice.StrategyPresetSha256 }, default));
        Assert.Equal(422, error.Status);
        Assert.Empty(f.Actors.ReceivedCalls());
        Assert.False(Directory.Exists(Path.Combine(f.Root, "control")));
        Assert.False(Directory.Exists(Path.Combine(f.Root, "runs")));
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("{\"QuoteProjection\":null}")]
    [InlineData("{\"QuoteProjection\":{\"PolicyVersion\":\"Replay.FlatRawQuoteProjection.v1\",\"Capacity\":2}}")]
    [InlineData("{\"QuoteProjection\":{\"PolicyVersion\":\"Replay.FlatRawQuoteProjection.v1\",\"Capacity\":512}}")]
    public async Task Supported_optional_quote_projection_is_listed_with_its_exact_frozen_content(string json)
    {
        using var f = new Fixture();
        var path = Path.Combine(f.Root, "valid-projection-preset.json"); File.WriteAllText(path, json);
        var selected = f.Local with { StrategyPresetPath = path, Choice = f.Local.Choice with
        { StrategyPresetSha256 = Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(path))) } };
        using var prepare = f.Preparation(selected);
        var choice = Assert.Single(await prepare.ListAsync(default));
        Assert.Equal(selected.Choice.StrategyPresetSha256, choice.StrategyPresetSha256);
        Assert.Equal(json, choice.EffectiveSettings!.Value.GetRawText());
        Assert.Empty(f.Actors.ReceivedCalls());
        Assert.False(Directory.Exists(Path.Combine(f.Root, "control")));
    }

    [Fact]
    public async Task TerminalPredecessorIsFrozenIntoBothAcceptedPreparationAndResetManifest()
    {
        using var f = new Fixture(); f.Current = new() { Id = new(Guid.NewGuid()), Generation = 3, Revision = 8,
            Stage = BacktestingRunStage.Completed, TargetRegistrySha256 = new('e', 64) };
        using var prepare = f.Preparation(); var result = await prepare.PrepareAsync(f.Input, default);
        Assert.Equal(f.Current.Id.Value, result.Predecessor!.RunId); Assert.Equal(f.Current.TargetRegistrySha256, result.Predecessor.TargetRegistrySha256);
        using var manifest = JsonDocument.Parse(await File.ReadAllBytesAsync(prepare.ManifestPath(result.RunId.Value)));
        var previous = manifest.RootElement.GetProperty("PreviousRun");
        Assert.Equal(f.Current.Id.Value, previous.GetProperty("RunId").GetGuid()); Assert.Equal(3, previous.GetProperty("Generation").GetInt64());
        var run = new BacktestingRun { Id = result.RunId, OperationId = result.OperationId, Generation = result.Generation,
            RequestSha256 = result.RequestSha256, TargetRegistrySha256 = result.TargetRegistrySha256, InfrastructureInstance = result.InfrastructureInstance,
            PredecessorFenceRequired = true, PreviousRunId = result.Predecessor.RunId, PreviousTargetSha256 = result.Predecessor.TargetRegistrySha256 };
        Assert.Equal(f.Input, (await prepare.ReadForRunAsync(run, default)).Input);
        await Assert.ThrowsAsync<InvalidDataException>(() => prepare.ReadForRunAsync(run with { Generation = 2 }, default));
    }

    [Fact]
    public async Task ActiveRunOrUnknownCoverageCannotPrepareAnotherRun()
    {
        using var f = new Fixture(); using var prepare = f.Preparation();
        f.Current = new() { Id = new(Guid.NewGuid()), Stage = BacktestingRunStage.Replaying };
        var conflict = await Assert.ThrowsAsync<BacktestingControlFailure>(() => prepare.PrepareAsync(f.Input, default)); Assert.Equal(409, conflict.Status);
        f.Current = null;
        var missing = await Assert.ThrowsAsync<BacktestingControlFailure>(() => prepare.PrepareAsync(f.Input with { StartDate = new(2026, 11, 2) }, default)); Assert.Equal(422, missing.Status);
        Assert.False(Directory.Exists(Path.Combine(f.Root, "control")));
    }

    [Fact]
    public async Task ChangedBackendFilesAndRetainedTargetEvidenceFailVisibly()
    {
        using var f = new Fixture(); using var prepare = f.Preparation();
        Assert.Single(await prepare.ListAsync(default)); var frozen = await prepare.PrepareAsync(f.Input, default);
        await File.AppendAllTextAsync(prepare.ManifestPath(frozen.RunId.Value), " ");
        await Assert.ThrowsAsync<InvalidDataException>(() => prepare.PrepareAsync(f.Input, default));
        await File.AppendAllTextAsync(f.Local.SourceManifestPath, " ");
        Assert.Empty(await prepare.ListAsync(default));
    }

    [Theory]
    [InlineData("history-offset")]
    [InlineData("business-offset")]
    [InlineData("end-offset")]
    [InlineData("initialization-offset")]
    [InlineData("warmup-offset")]
    [InlineData("archive-offset")]
    [InlineData("native-none")]
    [InlineData("definition-source")]
    [InlineData("warmup-contract")]
    [InlineData("date-window")]
    [InlineData("reversed-window")]
    [InlineData("archive-gap")]
    public async Task InvalidSelectedMetadataIsRejectedBeforeAnyActorReadAcceptanceOrFrozenResetWrites(string defect)
    {
        using var f = new Fixture(); var source = f.Source; var offset = TimeSpan.FromHours(-5);
        source = defect switch
        {
            "history-offset" => source with { InitialHistoryStartUtc = source.InitialHistoryStartUtc.ToOffset(offset) },
            "business-offset" => source with { BusinessStartUtc = source.BusinessStartUtc.ToOffset(offset) },
            "end-offset" => source with { BusinessExclusiveEndUtc = source.BusinessExclusiveEndUtc.ToOffset(offset) },
            "initialization-offset" => source with { InitializationPublicationStartUtc = source.InitializationPublicationStartUtc!.Value.ToOffset(offset) },
            "warmup-offset" => source with { Warmup = source.Warmup with { CoverageStartUtc = source.Warmup.CoverageStartUtc.ToOffset(offset) } },
            "archive-offset" => source with { MarketArchives = [source.MarketArchives[0] with { CoverageStartUtc = source.MarketArchives[0].CoverageStartUtc.ToOffset(offset) }] },
            "native-none" => source with { ReplayExecutable = null },
            "definition-source" => source with { Definitions = source.Definitions with { SourceSha256 = new('e', 64) } },
            "warmup-contract" => source with { Warmup = source.Warmup with { Contract = "NQ20261218" } },
            "date-window" => source with { ValueDate = new(2026, 11, 5) },
            "reversed-window" => source with { BusinessExclusiveEndUtc = source.BusinessStartUtc },
            "archive-gap" => source with { MarketArchives = [source.MarketArchives[0] with { CoverageStartUtc = source.BusinessStartUtc.AddSeconds(1) }] },
            _ => throw new ArgumentOutOfRangeException(nameof(defect))
        };
        var invalid = f.WithSource(source);
        using var prepare = f.Preparation(f.Local, invalid);
        Assert.Single(await prepare.ListAsync(default));
        var error = await Assert.ThrowsAsync<BacktestingControlFailure>(() => prepare.PrepareAsync(
            f.Input with { SourceManifestSha256 = invalid.Choice.SourceManifestSha256 }, default));
        Assert.Equal(422, error.Status); Assert.Equal("BACKTEST.INPUT.SOURCE_NOT_QUALIFIED", error.Message);
        Assert.Null(f.Current); Assert.Empty(f.Actors.ReceivedCalls());
        Assert.False(Directory.Exists(Path.Combine(f.Root, "control")));
        Assert.False(Directory.Exists(Path.Combine(f.Root, "runs")));
    }

    [Fact]
    public async Task ExactRequestedDateWindowIsRequiredBeforePreparationAndCancellationIsNotHiddenByCatalogFiltering()
    {
        using var f = new Fixture(); using var prepare = f.Preparation();
        await Assert.ThrowsAsync<BacktestingControlFailure>(() => prepare.PrepareAsync(f.Input with { EndDateInclusive = new(2026, 11, 5) }, default));
        using var cancel = new CancellationTokenSource(); cancel.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => prepare.ListAsync(cancel.Token));
        Assert.Empty(f.Actors.ReceivedCalls()); Assert.False(Directory.Exists(Path.Combine(f.Root, "control")));
    }

    [Fact]
    public async Task RangeMetadataAndEveryReferencedDatasetHashAreCheckedBeforeResetPreparation()
    {
        using var f = new Fixture();
        ReplayLocalFile Save(ReplayEsDataset source)
        {
            var file = f.WithSource(source); var bytes = File.ReadAllBytes(file.SourceManifestPath);
            return new(file.SourceManifestPath, bytes.Length, file.Choice.SourceManifestSha256);
        }
        var first = Save(f.Source); var next = Save(f.Dataset(new(2026, 11, 5)));
        var path = Path.Combine(f.Root, "range.json");
        File.WriteAllText(path, JsonSerializer.Serialize(new { Version = 1, Kind = "ES.Daily.SessionRange.v1", Sessions = new[] { first, next } }));
        var range = f.Local with { SourceManifestPath = path, Choice = f.Local.Choice with
            { LastDate = new(2026, 11, 5), SourceManifestSha256 = Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(path))) } };
        using var prepare = f.Preparation(range); Assert.Single(await prepare.ListAsync(default));
        await File.AppendAllTextAsync(next.Path, " ");
        Assert.Empty(await prepare.ListAsync(default));
        await Assert.ThrowsAsync<BacktestingControlFailure>(() => prepare.PrepareAsync(f.Input with
            { SourceManifestSha256 = range.Choice.SourceManifestSha256, EndDateInclusive = new(2026, 11, 5) }, default));
        Assert.Empty(f.Actors.ReceivedCalls()); Assert.False(Directory.Exists(Path.Combine(f.Root, "control")));
    }

    sealed class LocalSourceFactAttribute : FactAttribute
    {
        public LocalSourceFactAttribute()
        { if (Environment.GetEnvironmentVariable("IFM_TEST_BACKTEST_INPUT_SOURCE") is not { Length: > 0 }) Skip = "Requires an explicitly selected local immutable source; metadata only, no native execution."; }
    }

    [LocalSourceFact]
    public async Task GenuineLocalUtcRangeCanBeQualifiedWithoutLoadingNativeOrAcceptingAnActorRun()
    {
        using var f = new Fixture();
        var path = Environment.GetEnvironmentVariable("IFM_TEST_BACKTEST_INPUT_SOURCE")!;
        var bytes = await File.ReadAllBytesAsync(path);
        var genuine = f.Local with { SourceManifestPath = path, Choice = f.Local.Choice with
            { SourceManifestSha256 = Convert.ToHexStringLower(SHA256.HashData(bytes)),
                FirstDate = new(2026, 11, 4), LastDate = new(2026, 11, 6) } };
        using var prepare = f.Preparation(genuine);
        Assert.Single(await prepare.ListAsync(default));
        var result = await prepare.PrepareAsync(f.Input with { SourceManifestSha256 = genuine.Choice.SourceManifestSha256,
            EndDateInclusive = genuine.Choice.LastDate }, default);
        Assert.True(result.RunId.IsValid); Assert.False(Directory.Exists(Path.Combine(f.Root, "runs")));
        Assert.All(f.Actors.ReceivedCalls(), call => Assert.StartsWith("RequestAsync", call.GetMethodInfo().Name));
    }

    [Fact]
    public async Task HistoricalFrozenOutputCanStillResolveAFormerlyAcceptedNowUnqualifiedPrivateSource()
    {
        using var f = new Fixture();
        var old = f.WithSource(f.Source with { ReplayExecutable = null });
        using var prepare = f.Preparation(f.Local, old);
        var valid = await prepare.PrepareAsync(f.Input, default);
        // Model a previous-version accepted operation entirely inside this
        // synthetic GUID-owned fixture. No real event stream/history is edited.
        var legacyInput = f.Input with { SourceManifestSha256 = old.Choice.SourceManifestSha256 };
        var requestHash = BacktestingInputFingerprint.Compute(legacyInput);
        var evidence = JsonSerializer.SerializeToUtf8Bytes(new { Version = 1, RunId = valid.RunId.Value,
            RequestSha256 = requestHash, valid.TargetRegistrySha256, legacyInput.SourceManifestSha256, legacyInput.StrategyPresetSha256 });
        await File.WriteAllBytesAsync(prepare.ManifestPath(valid.RunId.Value) + ".input-evidence.json", evidence);
        var legacy = valid with { RequestSha256 = requestHash, EvidenceSha256 = BacktestingControlEvidence.Hash(evidence) };
        await File.WriteAllBytesAsync(prepare.FrozenOperationPath(legacyInput.OperationId),
            JsonSerializer.SerializeToUtf8Bytes(new BacktestingFrozenRunInput(1, legacyInput, legacy)));
        var run = new BacktestingRun { Id = legacy.RunId, OperationId = legacy.OperationId, Generation = legacy.Generation,
            RequestSha256 = legacy.RequestSha256, TargetRegistrySha256 = legacy.TargetRegistrySha256,
            InfrastructureInstance = legacy.InfrastructureInstance, PredecessorFenceRequired = true, PreviousTargetSha256 = "" };
        Assert.Equal(old.SourceManifestPath, (await prepare.ResolveLocalAsync(run, default)).SourceManifestPath);
        Assert.Single(await prepare.ListAsync(default));
        await Assert.ThrowsAsync<BacktestingControlFailure>(() => prepare.PrepareAsync(legacyInput, default));
    }
}
