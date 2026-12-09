using TomasAI.IFM.Application.Backtesting.ResultViews;
using TomasAI.IFM.Application.Backtesting.Worker.Preparation;
using TomasAI.IFM.Application.Backtesting.Worker.ResultViews;

namespace TomasAI.IFM.Application.Backtesting.Worker.UnitTests;

public sealed class ReplayResultsPublisherTests
{
    sealed class Reader(Func<CancellationToken, Task<BacktestingResultsData>> capture) : IReplayResultsReader
    {
        public Task<BacktestingResultsData> CaptureAsync(bool terminal, CancellationToken token, ReplayFinancialReconciliationReport? final = null)
            => capture(token);
    }
    static BacktestingResultsData Data(Guid run)
    {
        var at = new DateTimeOffset(2026, 11, 4, 14, 33, 0, TimeSpan.Zero);
        var hash = new string('a', 64);
        var scope = new BacktestingResultsScope(run, 1, hash, hash, hash, hash, 101, 701, "", at, at, 1,
            "IndependentCommittedObservation", at, at, false, new Dictionary<string, string> { ["scope"] = "UnitFixture" });
        var data = new BacktestingResultsData(1, scope, [new(new(2026, 11, 4), at.AddHours(-1), at.AddHours(1))], [], [], [], true);
        return data with { Scope = scope with { Revision = BacktestingResultsDataReader.Revision(data) } };
    }
    [Fact]
    public async Task Read_failure_preserves_exact_immutable_prefix_and_never_fabricates_terminal_observation()
    {
        var run = Guid.NewGuid(); var directory = Path.Combine(Path.GetTempPath(), "ifm-results-publisher-" + run.ToString("N"));
        var data = Data(run); var fail = false;
        var reader = new Reader(_ => fail ? Task.FromException<BacktestingResultsData>(new IOException("Unavailable")) : Task.FromResult(data));
        try
        {
            await using var publisher = new ReplayResultsPublisher(reader, new(directory, run, 1));
            Assert.Null(await publisher.RetainQualifiedPrefixAsync(default));
            Assert.True(await publisher.PollOnceAsync(default));
            fail = true; Assert.False(await publisher.PollOnceAsync(default));
            var saved = await publisher.ReadAsync(null, default); Assert.NotNull(saved);
            Assert.Equal(System.Text.Json.JsonSerializer.Serialize(data.Scope, BacktestingResultsDataReader.Json),
                System.Text.Json.JsonSerializer.Serialize(saved.Scope, BacktestingResultsDataReader.Json)); Assert.False(saved.Scope.IsTerminal);
            var artifact = await publisher.RetainQualifiedPrefixAsync(default); Assert.NotNull(artifact);
            Assert.Equal(data.Scope.Revision, artifact.Revision);
            Assert.Equal(BacktestingResultsArtifact.QualifiedLivePrefix, artifact.Qualifier);
            Assert.Equal(1, publisher.PublishedSnapshots);
        }
        finally { if (Directory.Exists(directory)) Directory.Delete(directory, true); }
    }
    [Fact]
    public async Task Concurrent_poll_is_coalesced_and_disposal_joins_the_active_read_before_releasing_contexts()
    {
        var run = Guid.NewGuid(); var directory = Path.Combine(Path.GetTempPath(), "ifm-results-publisher-" + run.ToString("N"));
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var complete = new TaskCompletionSource<BacktestingResultsData>(TaskCreationOptions.RunContinuationsAsynchronously);
        var released = false;
        var publisher = new ReplayResultsPublisher(new Reader(_ => { entered.SetResult(); return complete.Task; }), new(directory, run, 1),
            () => { released = true; return ValueTask.CompletedTask; });
        try
        {
            var poll = publisher.PollOnceAsync(default); await entered.Task;
            Assert.False(await publisher.PollOnceAsync(default));
            var dispose = publisher.DisposeAsync().AsTask(); Assert.False(dispose.IsCompleted); Assert.False(released);
            complete.SetResult(Data(run)); Assert.True(await poll); await dispose; Assert.True(released);
        }
        finally { if (Directory.Exists(directory)) Directory.Delete(directory, true); }
    }
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Terminal_observation_failure_or_timeout_retains_exact_prior_prefix_without_relabeling_it_final(bool timeout)
    {
        var run = Guid.NewGuid(); var directory = Path.Combine(Path.GetTempPath(), "ifm-results-publisher-" + run.ToString("N"));
        var data = Data(run); var finalizing = false;
        var reader = new Reader(async token =>
        {
            if (!finalizing) return data;
            if (timeout) await Task.Delay(Timeout.InfiniteTimeSpan, token);
            throw new IOException("Final source unavailable");
        });
        try
        {
            await using var publisher = new ReplayResultsPublisher(reader, new(directory, run, 1));
            Assert.True(await publisher.PollOnceAsync(default)); finalizing = true;
            // The substituted reader deliberately does not use the financial argument.
            var artifact = await publisher.FinalizeAsync(null!, default); Assert.NotNull(artifact);
            Assert.Equal(BacktestingResultsArtifact.FinalObservationUnavailable, artifact.Qualifier);
            Assert.Equal(data.Scope.Revision, artifact.Revision);
            var saved = await publisher.ReadAsync(null, default); Assert.NotNull(saved); Assert.False(saved.Scope.IsTerminal);
            Assert.Equal(System.Text.Json.JsonSerializer.Serialize(data.Scope, BacktestingResultsDataReader.Json),
                System.Text.Json.JsonSerializer.Serialize(saved.Scope, BacktestingResultsDataReader.Json));
        }
        finally { if (Directory.Exists(directory)) Directory.Delete(directory, true); }
    }
}
