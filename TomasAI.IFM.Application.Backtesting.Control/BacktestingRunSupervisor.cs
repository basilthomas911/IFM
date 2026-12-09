using System.Security.Cryptography;
using System.Text;
using TomasAI.IFM.Domain.SystemAdmin.Shared.Backtesting.Run.Contracts;

namespace TomasAI.IFM.Application.Backtesting.Control;

/// <summary>Physical control-plane supervision, explicitly started after
/// administrative bootstrap and exclusive stack ownership. Polls committed
/// control state, cancels replaced/Stopping work, and joins the real operation
/// before quiescence. It never advances a market clock or infers completion
/// from a timeout. Effects must retain owned children until verified exit.</summary>
public sealed class BacktestingRunSupervisor
{
    readonly BacktestingControlGateway gateway;
    readonly BacktestingRunCoordinator coordinator;
    readonly TimeSpan pollInterval, joinBudget;
    int started, recovered;
    public bool RecoveryCompleted => Volatile.Read(ref recovered) != 0;

    public BacktestingRunSupervisor(BacktestingControlGateway gateway, BacktestingRunCoordinator coordinator,
        TimeSpan? pollInterval = null, TimeSpan? joinBudget = null)
    {
        this.gateway = gateway ?? throw new ArgumentNullException(nameof(gateway));
        this.coordinator = coordinator ?? throw new ArgumentNullException(nameof(coordinator));
        this.pollInterval = pollInterval ?? TimeSpan.FromMilliseconds(100);
        this.joinBudget = joinBudget ?? TimeSpan.FromSeconds(20);
        if (this.pollInterval <= TimeSpan.Zero || this.pollInterval > TimeSpan.FromSeconds(5)
            || this.joinBudget <= TimeSpan.Zero || this.joinBudget > TimeSpan.FromMinutes(5))
            throw new ArgumentOutOfRangeException(nameof(pollInterval));
    }

    public async Task RunAsync(CancellationToken physicalShutdown)
    {
        if (Interlocked.Exchange(ref started, 1) != 0) throw new InvalidOperationException("BACKTEST.CONTROLLER.ALREADY_STARTED");
        var mayStop = true;
        BacktestingRun? owned = null;
        try
        {
            var initial = (await gateway.GetStatusAsync(physicalShutdown).ConfigureAwait(false)).CurrentRun;
            owned = initial;
            if (initial is { IsTerminal: false })
            {
                using var bootstrap = CancellationTokenSource.CreateLinkedTokenSource(physicalShutdown);
                var recovering = coordinator.RecoverAsync(initial, bootstrap.Token);
                try { await recovering.WaitAsync(joinBudget, TimeProvider.System, physicalShutdown).ConfigureAwait(false); }
                catch
                {
                    bootstrap.Cancel();
                    try { await recovering.WaitAsync(joinBudget, TimeProvider.System, CancellationToken.None).ConfigureAwait(false); }
                    catch (TimeoutException) { mayStop = false; throw new InvalidOperationException("BACKTEST.CONTROLLER.RECOVERY_EXIT_UNVERIFIED"); }
                    catch when (recovering.IsCompleted) { }
                    throw;
                }
            }
            Volatile.Write(ref recovered, 1);
            while (true)
            {
                physicalShutdown.ThrowIfCancellationRequested();
                var run = (await gateway.GetStatusAsync(physicalShutdown).ConfigureAwait(false)).CurrentRun;
                owned = run;
                if (run is null || run.IsTerminal)
                { await Task.Delay(pollInterval, TimeProvider.System, physicalShutdown).ConfigureAwait(false); continue; }
                using var operation = CancellationTokenSource.CreateLinkedTokenSource(physicalShutdown);
                var step = coordinator.AdvanceAsync(run, operation.Token);
                try
                {
                    while (!step.IsCompleted)
                    {
                        await Task.WhenAny(step, Task.Delay(pollInterval, TimeProvider.System, physicalShutdown)).ConfigureAwait(false);
                        physicalShutdown.ThrowIfCancellationRequested();
                        if (step.IsCompleted) break;
                        var current = (await gateway.GetStatusAsync(physicalShutdown).ConfigureAwait(false)).CurrentRun;
                        if (current is null || current.Id != run.Id || current.Generation != run.Generation
                            || current.IsTerminal || current.Stage == BacktestingRunStage.Stopping && run.Stage != BacktestingRunStage.Stopping)
                        { operation.Cancel(); throw new OperationCanceledException(operation.Token); }
                    }
                    await step.ConfigureAwait(false);
                }
                catch (Exception failure)
                {
                    operation.Cancel();
                    // Joining the underlying task is mandatory: cancelling an
                    // await alone cannot prove a worker/reset process stopped.
                    try { await step.WaitAsync(joinBudget, TimeProvider.System, CancellationToken.None).ConfigureAwait(false); }
                    catch (TimeoutException)
                    {
                        mayStop = false;
                        throw new InvalidOperationException("BACKTEST.CONTROLLER.OPERATION_EXIT_UNVERIFIED");
                    }
                    catch when (step.IsCompleted) { }
                    if (physicalShutdown.IsCancellationRequested) throw new OperationCanceledException(physicalShutdown);
                    using var cleanup = new CancellationTokenSource(joinBudget, TimeProvider.System);
                    var current = (await gateway.GetStatusAsync(cleanup.Token).ConfigureAwait(false)).CurrentRun;
                    if (current is { IsTerminal: false })
                    {
                        if (current.Id != run.Id || current.Generation != run.Generation)
                        {
                            mayStop = false;
                            throw new InvalidOperationException("BACKTEST.CONTROLLER.ATTEMPT_REPLACED_DURING_OPERATION");
                        }
                        if (current.Stage == BacktestingRunStage.Stopping) await coordinator.AdvanceAsync(current, cleanup.Token).ConfigureAwait(false);
                        else await coordinator.FailAsync(current, SafeFailure(failure), cleanup.Token).ConfigureAwait(false);
                    }
                }
            }
        }
        catch (OperationCanceledException) when (physicalShutdown.IsCancellationRequested) { }
        finally
        {
            Volatile.Write(ref recovered, 0);
            // A failed join leaves the active receipt and process ownership
            // intact. Never report Stopped or allow replacement in that case.
            if (mayStop && owned is not null) await StopCurrentAsync(owned).ConfigureAwait(false);
        }
    }

    static string SafeFailure(Exception failure)
    {
        if (failure is BacktestingWorkerProcessFailure worker)
        {
            var detail = worker.Failure.Code + ": " + worker.Failure.Detail;
            return detail[..Math.Min(detail.Length, 3500)];
        }
        var message = failure.Message;
        return message.StartsWith("BACKTEST.", StringComparison.Ordinal) || message.StartsWith("REPLAY.", StringComparison.Ordinal)
            ? message[..Math.Min(message.Length, 3500)] : failure.GetType().Name;
    }

    async Task StopCurrentAsync(BacktestingRun owned)
    {
        using var cleanup = new CancellationTokenSource(joinBudget, TimeProvider.System);
        var current = (await gateway.GetStatusAsync(cleanup.Token).ConfigureAwait(false)).CurrentRun;
        if (current is null || current.IsTerminal) return;
        if (current.Id != owned.Id || current.Generation != owned.Generation || current.OperationId != owned.OperationId
            || current.TargetRegistrySha256 != owned.TargetRegistrySha256 || current.RequestSha256 != owned.RequestSha256)
            throw new InvalidOperationException("BACKTEST.CONTROLLER.SHUTDOWN_ATTEMPT_FENCED");
        if (current.Stage != BacktestingRunStage.Stopping)
        {
            var intent = BacktestingRunEffect.Create(current, "ControllerShutdownStop");
            var hash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(intent.OperationId.ToString("N"))));
            current = await gateway.StopAsync(current.Id, current.Generation, current.Revision, intent.OperationId, hash, cleanup.Token).ConfigureAwait(false);
        }
        await coordinator.AdvanceAsync(current, cleanup.Token).ConfigureAwait(false);
    }
}
