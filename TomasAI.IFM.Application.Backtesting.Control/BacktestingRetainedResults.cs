using System.Text.Json;
using TomasAI.IFM.Application.Backtesting.ResultViews;
using TomasAI.IFM.Domain.SystemAdmin.Shared.Backtesting.Run.Contracts;

namespace TomasAI.IFM.Application.Backtesting.Control;

public static class BacktestingRetainedResults
{
    public static async Task RetainAsync(BacktestingRun run, BacktestingStartInput input, string mutable,
        string workerDirectory, BacktestingResultsArtifact artifact, CancellationToken token, bool verifiedFinancialFailure = false,
        bool verifiedFinalObservationFailure = false)
    {
        BacktestingControlEvidence.RequireWithin(artifact.Path, Path.Combine(mutable, "readonly-results"));
        var bytes = await BacktestingResultsFileStore.ReadBounded(artifact.Path, BacktestingResultsDataReader.MaximumBytes, token).ConfigureAwait(false);
        if (bytes.Length != artifact.Bytes || BacktestingResultsFileStore.Hash(bytes) != artifact.Sha256)
            throw new InvalidDataException("BACKTEST.RESULTS.ARCHIVE_CHANGED");
        var data = JsonSerializer.Deserialize<BacktestingResultsData>(bytes, BacktestingResultsDataReader.Json)
            ?? throw new InvalidDataException("BACKTEST.RESULTS.ARCHIVE_INVALID");
        RequireScope(run, input, data);
        if (!QualifiedArchive(data, artifact, verifiedFinancialFailure, verifiedFinalObservationFailure) || data.Scope.Revision != artifact.Revision)
            throw new InvalidDataException("BACKTEST.RESULTS.TERMINAL_ARCHIVE_REQUIRED");
        var directory = Path.Combine(workerDirectory, "results");
        var path = Path.Combine(directory, artifact.Revision + ".json");
        await BacktestingResultsFileStore.WriteOrVerify(path, bytes, token).ConfigureAwait(false);
        await BacktestingResultsFileStore.WriteOrVerify(Path.Combine(directory, "current.json"),
            JsonSerializer.SerializeToUtf8Bytes(artifact with { Path = path }, BacktestingResultsDataReader.Json), token).ConfigureAwait(false);
    }

    public static async Task<BacktestingResultsData?> ReadAsync(BacktestingRun run, BacktestingStartInput input,
        string workerDirectory, string? revision, CancellationToken token)
    {
        var directory = Path.Combine(workerDirectory, "results");
        if (!File.Exists(Path.Combine(directory, "current.json"))) return null;
        var data = await new BacktestingResultsFileStore(directory, run.Id.Value, run.Generation).ReadAsync(revision, token).ConfigureAwait(false);
        if (data is not null) RequireScope(run, input, data);
        return data;
    }
    public static async Task RequireRetainedAsync(BacktestingRun run, BacktestingStartInput input,
        string workerDirectory, BacktestingResultsArtifact artifact, CancellationToken token)
    {
        var path = Path.Combine(workerDirectory, "results", artifact.Revision + ".json");
        var bytes = await BacktestingResultsFileStore.ReadBounded(path, BacktestingResultsDataReader.MaximumBytes, token).ConfigureAwait(false);
        if (bytes.Length != artifact.Bytes || BacktestingResultsFileStore.Hash(bytes) != artifact.Sha256)
            throw new InvalidDataException("BACKTEST.RESULTS.RETAINED_ARCHIVE_CHANGED");
        var data = await ReadAsync(run, input, workerDirectory, artifact.Revision, token).ConfigureAwait(false);
        if (data is null || !QualifiedArchive(data, artifact, run.Stage == BacktestingRunStage.Failed, run.IsTerminal)) throw new InvalidDataException("BACKTEST.RESULTS.RETAINED_ARCHIVE_REQUIRED");
    }
    static bool QualifiedArchive(BacktestingResultsData data, BacktestingResultsArtifact artifact, bool verifiedFinancialFailure = false,
        bool verifiedFinalObservationFailure = false) =>
        artifact.Qualifier is null ? data.Scope.IsTerminal
        : !data.Scope.IsTerminal && (artifact.Qualifier == BacktestingResultsArtifact.QualifiedLivePrefix && verifiedFinancialFailure
            || artifact.Qualifier == BacktestingResultsArtifact.FinalObservationUnavailable && verifiedFinalObservationFailure);

    public static async Task<string?> ReadQualifierAsync(string workerDirectory, CancellationToken token)
    {
        var bytes = await BacktestingResultsFileStore.ReadBounded(Path.Combine(workerDirectory, "results", "current.json"), 4096, token).ConfigureAwait(false);
        var artifact = JsonSerializer.Deserialize<BacktestingResultsArtifact>(bytes, BacktestingResultsDataReader.Json)
            ?? throw new InvalidDataException("BACKTEST.RESULTS.POINTER_INVALID");
        if (artifact.Qualifier is not null && artifact.Qualifier != BacktestingResultsArtifact.QualifiedLivePrefix
            && artifact.Qualifier != BacktestingResultsArtifact.FinalObservationUnavailable)
            throw new InvalidDataException("BACKTEST.RESULTS.QUALIFIER_INVALID");
        return artifact.Qualifier;
    }
    public static void RequireScope(BacktestingRun run, BacktestingStartInput input, BacktestingResultsData data)
    {
        BacktestingResultsDataReader.Validate(data, run.Id.Value, run.Generation);
        if (data.Scope.RequestSha256 != run.RequestSha256 || data.Scope.TargetRegistrySha256 != run.TargetRegistrySha256
            || data.Scope.SourceManifestSha256 != input.SourceManifestSha256 || data.Scope.StrategyPresetSha256 != input.StrategyPresetSha256)
            throw new InvalidDataException("BACKTEST.RESULTS.INPUT_SCOPE_FENCED");
    }
}
