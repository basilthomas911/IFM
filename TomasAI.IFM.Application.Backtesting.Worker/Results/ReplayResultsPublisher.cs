using TomasAI.IFM.Application.Backtesting.ResultViews;
using TomasAI.IFM.Application.Backtesting.Worker.Preparation;

namespace TomasAI.IFM.Application.Backtesting.Worker.ResultViews;

/// <summary>Best-effort physical observer. It is never a replay barrier participant.</summary>
public sealed class ReplayResultsPublisher(IReplayResultsReader reader, BacktestingResultsFileStore files,
    Func<ValueTask>? releaseReader = null) : IAsyncDisposable
{
    readonly SemaphoreSlim singleFlight = new(1, 1);
    public string? LastFailure { get; private set; }
    public long PublishedSnapshots { get; private set; }

    public Task<BacktestingResultsData?> ReadAsync(string? revision, CancellationToken token) => files.ReadAsync(revision, token);
    public async Task RunAsync(CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            await PollOnceAsync(token).ConfigureAwait(false);
            // Physical cadence only; missed/coalesced observations never catch up on replay time.
            await Task.Delay(TimeSpan.FromSeconds(1), token).ConfigureAwait(false);
        }
    }
    public async Task<bool> PollOnceAsync(CancellationToken token)
    {
        if (!await singleFlight.WaitAsync(0, token).ConfigureAwait(false)) return false;
        try
        {
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
            deadline.CancelAfter(TimeSpan.FromMilliseconds(1500));
            var observation = await reader.CaptureAsync(false, deadline.Token).ConfigureAwait(false);
            await files.PublishAsync(observation, deadline.Token).ConfigureAwait(false);
            LastFailure = null; PublishedSnapshots++; return true;
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        { LastFailure = "ObserverReadDeadlineExceeded; previous committed snapshot retained."; return false; }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            LastFailure = error.Message.StartsWith("BACKTEST.RESULTS.", StringComparison.Ordinal)
                ? error.Message : "ObserverReadUnavailable:" + error.GetType().Name;
            return false;
        }
        finally { singleFlight.Release(); }
    }

    public async ValueTask DisposeAsync()
    {
        await singleFlight.WaitAsync().ConfigureAwait(false);
        try { if (releaseReader is not null) await releaseReader().ConfigureAwait(false); }
        finally { singleFlight.Release(); singleFlight.Dispose(); }
    }

    public async Task<BacktestingResultsArtifact> SealAsync(ReplayFinancialReconciliationReport financial, CancellationToken token)
    {
        await singleFlight.WaitAsync(token).ConfigureAwait(false);
        try
        {
            var observation = await reader.CaptureAsync(true, token, financial).ConfigureAwait(false);
            return await files.PublishAsync(observation, token).ConfigureAwait(false);
        }
        finally { singleFlight.Release(); }
    }

    public async Task<BacktestingResultsArtifact?> RetainQualifiedPrefixAsync(CancellationToken token)
        => await ReadPrefixAsync(BacktestingResultsArtifact.QualifiedLivePrefix, token).ConfigureAwait(false);

    public async Task<BacktestingResultsArtifact?> FinalizeAsync(ReplayFinancialReconciliationReport financial, CancellationToken token)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromMilliseconds(1500));
        try { return await SealAsync(financial, deadline.Token).ConfigureAwait(false); }
        catch (Exception error) when (!token.IsCancellationRequested)
        {
            LastFailure = "FinalResultsObservationUnavailable:" + error.GetType().Name;
            try
            {
                using var fallbackDeadline = CancellationTokenSource.CreateLinkedTokenSource(token);
                fallbackDeadline.CancelAfter(TimeSpan.FromMilliseconds(1500));
                return await ReadPrefixAsync(BacktestingResultsArtifact.FinalObservationUnavailable, fallbackDeadline.Token).ConfigureAwait(false);
            }
            catch (Exception) when (!token.IsCancellationRequested) { return null; }
        }
    }

    async Task<BacktestingResultsArtifact?> ReadPrefixAsync(string qualifier, CancellationToken token)
    {
        await singleFlight.WaitAsync(token).ConfigureAwait(false);
        try
        {
            var artifact = await files.ReadCurrentArtifactAsync(token).ConfigureAwait(false);
            return artifact is null ? null : artifact with { Qualifier = qualifier };
        }
        finally { singleFlight.Release(); }
    }
}
