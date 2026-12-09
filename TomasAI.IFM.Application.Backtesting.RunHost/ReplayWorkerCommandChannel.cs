using System.Text;
using System.Text.Json;
using TomasAI.IFM.Application.Backtesting.Control;

namespace TomasAI.IFM.Application.Backtesting.RunHost;

/// <summary>Administrative pipe only. A Stop after Replay cancels future source
/// admission without cancelling work already admitted into a causal frame.</summary>
public sealed class ReplayWorkerCommandChannel : IDisposable
{
    readonly BacktestingWorkerInvocation invocation;
    readonly Guid replayOperation;
    readonly CancellationTokenSource startup = new(), admission = new();
    readonly TaskCompletionSource<Guid> replay = new(TaskCreationOptions.RunContinuationsAsynchronously);
    readonly object state = new();
    int started, stopping, ready;
    public ReplayWorkerCommandChannel(BacktestingWorkerInvocation invocation)
    {
        this.invocation = invocation ?? throw new ArgumentNullException(nameof(invocation));
        replayOperation = BacktestingRunEffect.Create(invocation.Run, "Replaying").OperationId;
    }
    public CancellationToken StartupCancellation => startup.Token;
    public CancellationToken StopAdmission => admission.Token;
    public bool IsReplayRequested => replay.Task.IsCompletedSuccessfully;
    /// <summary>Called after actual readiness/capital qualification and before
    /// publishing its atomic receipt, so a fast controller cannot race this gate.</summary>
    public void MarkReady()
    {
        lock (state)
        {
            if (stopping != 0 || ready != 0)
                throw new InvalidOperationException("BACKTEST.WORKER.READINESS_ALREADY_SET_OR_STOPPING");
            ready = 1;
        }
    }
    public Task<Guid> WaitForReplayAsync(CancellationToken physicalCancellation = default)
        => replay.Task.WaitAsync(physicalCancellation);
    public async Task RunAsync(TextReader input, CancellationToken physicalCancellation = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (Interlocked.Exchange(ref started, 1) != 0) throw new InvalidOperationException("BACKTEST.WORKER.CHANNEL_ALREADY_STARTED");
        try
        {
            while (true)
            {
                var line = await ReadBoundedLineAsync(input, physicalCancellation).ConfigureAwait(false);
                if (line is null) { await RequestStopAsync().ConfigureAwait(false); return; }
                var command = JsonSerializer.Deserialize<BacktestingWorkerCommand>(line)
                    ?? throw new InvalidDataException("BACKTEST.WORKER.CONTROL_INVALID");
                if (command.Version != 1 || command.RunId != invocation.Run.Id.Value || command.Generation != invocation.Run.Generation
                    || command.OperationId == Guid.Empty || command.Kind is not ("Replay" or "Stop"))
                    throw new InvalidDataException("BACKTEST.WORKER.CONTROL_FENCED");
                if (command.Kind == "Stop") { await RequestStopAsync().ConfigureAwait(false); return; }
                lock (state)
                {
                    if (command.OperationId != replayOperation || stopping != 0 || ready == 0)
                        throw new InvalidDataException("BACKTEST.WORKER.REPLAY_OPERATION_FENCED");
                    replay.TrySetResult(command.OperationId); // Exact duplicate admission does not run a second replay.
                }
            }
        }
        catch
        {
            await RequestStopAsync().ConfigureAwait(false);
            throw;
        }
    }
    public async Task RequestStopAsync()
    {
        bool cancelStartup;
        lock (state)
        {
            if (stopping != 0) return;
            stopping = 1; cancelStartup = !replay.Task.IsCompletedSuccessfully;
        }
        if (cancelStartup)
        {
            await startup.CancelAsync().ConfigureAwait(false);
            replay.TrySetCanceled(startup.Token);
        }
        await admission.CancelAsync().ConfigureAwait(false);
    }
    static async Task<string?> ReadBoundedLineAsync(TextReader input, CancellationToken token)
    {
        var line = new StringBuilder(); var character = new char[1];
        while (await input.ReadAsync(character.AsMemory(), token).ConfigureAwait(false) != 0)
        {
            if (character[0] == '\n') return line.ToString().TrimEnd('\r');
            if (line.Length >= 4096) throw new InvalidDataException("BACKTEST.WORKER.CONTROL_TOO_LARGE");
            line.Append(character[0]);
        }
        if (line.Length != 0) throw new InvalidDataException("BACKTEST.WORKER.CONTROL_TRUNCATED");
        return null;
    }
    public void Dispose() { startup.Dispose(); admission.Dispose(); }
}
