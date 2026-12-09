using System.Text.Json;
using NSubstitute;
using TomasAI.IFM.Application.Backtesting.Control;
using TomasAI.IFM.Application.Backtesting.ResultViews;
using TomasAI.IFM.Domain.SystemAdmin.Shared.Backtesting.Run.Contracts;

namespace TomasAI.IFM.Application.Backtesting.UnitTests.Control;

public sealed partial class BacktestingProcessRunEffectsTests
{
    [Fact]
    public async Task Failed_financial_completion_retains_exact_qualified_live_prefix_after_mutable_retirement()
    {
        using var fixture = new Fixture(); await fixture.InitializeAsync();
        var run = fixture.Effect.Run;
        var invocation = await FrozenInvocationForResults(fixture);
        var input = (await fixture.Inputs.ReadForRunAsync(run, default)).Input;
        var original = Rehash(ResultsData(run, input) with { Scope = ResultsData(run, input).Scope with { IsTerminal = false } });
        var files = new BacktestingResultsFileStore(Path.Combine(invocation.MutableDirectory, "readonly-results"), run.Id.Value, run.Generation);
        var artifact = await files.PublishAsync(original, default);
        var bytes = await File.ReadAllBytesAsync(artifact.Path);
        artifact = artifact with { Qualifier = BacktestingResultsArtifact.QualifiedLivePrefix };
        var workerDirectory = Path.GetDirectoryName(invocation.CompletionReceiptPath)!;
        await Assert.ThrowsAsync<InvalidDataException>(() => BacktestingRetainedResults.RetainAsync(run, input,
            invocation.MutableDirectory, workerDirectory, artifact, default));
        await BacktestingRetainedResults.RetainAsync(run, input, invocation.MutableDirectory, workerDirectory,
            artifact, default, verifiedFinancialFailure: true);
        Directory.Delete(invocation.MutableDirectory, true); // Fixture-owned directory only.
        var failed = run with { Stage = BacktestingRunStage.Failed };
        await BacktestingRetainedResults.RequireRetainedAsync(failed, input, workerDirectory, artifact, default);
        var saved = await BacktestingRetainedResults.ReadAsync(failed, input, workerDirectory, null, default);
        Assert.NotNull(saved); Assert.False(saved.Scope.IsTerminal);
        Assert.Equal(bytes, JsonSerializer.SerializeToUtf8Bytes(saved, BacktestingResultsDataReader.Json));
        var qualifier = await BacktestingRetainedResults.ReadQualifierAsync(workerDirectory, default);
        var page = Assert.IsType<BacktestingResultsIndexPage>(new BacktestingResultsHttpQuery("index", "root", "run", "all", null, null, null, 128).Read(saved, qualifier));
        Assert.Equal(BacktestingResultsArtifact.QualifiedLivePrefix, page.AvailabilityReason);
        Assert.Equal(JsonSerializer.Serialize(original.Scope, BacktestingResultsDataReader.Json),
            JsonSerializer.Serialize(page.Scope, BacktestingResultsDataReader.Json));
        Assert.Empty(fixture.Workers.ReceivedCalls()); Assert.Empty(fixture.Resources.ReceivedCalls());
    }
}
