using System.Text.Json;
using NSubstitute;
using TomasAI.IFM.Application.Backtesting.Control;
using TomasAI.IFM.Domain.SystemAdmin.Backtesting.Run.Command.Model;
using TomasAI.IFM.Domain.SystemAdmin.Shared.Backtesting.Run.Commands;
using TomasAI.IFM.Domain.SystemAdmin.Shared.Backtesting.Run.Contracts;
using TomasAI.IFM.Domain.SystemAdmin.Shared.Backtesting.Run.Queries;
using TomasAI.IFM.Shared.EventSourcing;

namespace TomasAI.IFM.Application.Backtesting.UnitTests.Control;

public sealed partial class BacktestingProcessRunEffectsTests
{
    [PythonTheory]
    [InlineData("none")]
    [InlineData("original-changed")]
    [InlineData("rejection-changed")]
    [InlineData("proof-missing")]
    [InlineData("receipt-missing")]
    [InlineData("history-missing")]
    [InlineData("history-not-failed")]
    [InlineData("history-request")]
    [InlineData("ownership")]
    public async Task Rejected_original_stays_failed_while_distinct_successor_requires_exact_persisted_failure_authority(string fault)
    {
        // Actual worker/Stop/process effects and reset coordinator. Administrative
        // persistence/resource imports are explicitly substituted test boundaries.
        using var f = new Fixture(ArchiveWorker); var (stop, invocation, replay) = await StartArchiveWorker(f);
        var owner = await BacktestingControlEvidence.ReadAsync<BacktestingWorkerOwnership>(BacktestingOwnedWorkerProcess.OwnershipPath(invocation), default);
        await f.Workers.QuiesceAsync([owner], Guid.NewGuid(), default);
        await Assert.ThrowsAnyAsync<Exception>(async () => await replay);
        var good = await BacktestingControlEvidence.ReadAsync<BacktestingWorkerCompletion>(invocation.CompletionReceiptPath, default);
        var bad = JsonSerializer.SerializeToUtf8Bytes(good with { Detail = new('x', 70_000) });
        await File.WriteAllBytesAsync(invocation.CompletionReceiptPath, bad);
        var current = stop; var history = new Dictionary<Guid, BacktestingRun> { [stop.Id.Value] = stop };
        f.Actors.RequestAsync<BacktestingControlStatus, GetSystemAdminBacktestingStatusQuery>(Arg.Any<GetSystemAdminBacktestingStatusQuery>(), Arg.Any<CancellationToken>())
            .Returns(_ => ValueTask.FromResult<ServiceResult<BacktestingControlStatus>>(new ServiceOk<BacktestingControlStatus>(new(current.IsTerminal ? null : current, current))));
        f.Actors.RequestAsync<BacktestingRun, GetSystemAdminBacktestingRunQuery>(Arg.Any<GetSystemAdminBacktestingRunQuery>(), Arg.Any<CancellationToken>())
            .Returns(call => ValueTask.FromResult<ServiceResult<BacktestingRun>>(
                history.TryGetValue(call.Arg<GetSystemAdminBacktestingRunQuery>().EntityId.Value, out var value)
                    ? new ServiceOk<BacktestingRun>(value) : new ServiceFailed<BacktestingRun>(404, "missing controlled history")));
        f.Actors.RequestAsync<BacktestingRun, GetSystemAdminBacktestingOperationQuery>(Arg.Any<GetSystemAdminBacktestingOperationQuery>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                var value = history.Values.SingleOrDefault(run => run.OperationId == call.Arg<GetSystemAdminBacktestingOperationQuery>().OperationId);
                return ValueTask.FromResult<ServiceResult<BacktestingRun>>(value is null
                    ? new ServiceFailed<BacktestingRun>(404, "new operation") : new ServiceOk<BacktestingRun>(value));
            });
        void Register<T>() where T : class, IBacktestingRunCommand =>
            f.Actors.SendAsync<T, BacktestingRunId>(Arg.Any<T>(), Arg.Any<BacktestingRunId>(), Arg.Any<CancellationToken>()).Returns(call =>
            {
                var command = call.Arg<T>(); history.TryGetValue(command.EntityId.Value, out var prior);
                var computed = BacktestingRunComputation.Compute(command, prior, DateTimeOffset.UtcNow);
                current = computed.Run ?? throw new InvalidOperationException(computed.Rejection);
                history[current.Id.Value] = current;
                return ValueTask.FromResult<ServiceResult<Guid>>(new ServiceOk<Guid>(command.CommandId));
            });
        Register<FailSystemAdminBacktestingRunCommand>(); Register<StartSystemAdminBacktestingRunCommand>();
        Register<RecordSystemAdminBacktestingRunQuiescenceCommand>(); Register<RecordSystemAdminBacktestingRunResetCommand>();
        var ready = new Ready(); var gateway = new BacktestingControlGateway(f.Actors, ready, ready);
        await using var workers = new BacktestingOwnedWorkerProcess(f.Options, f.Lease);
        var effects = new BacktestingProcessRunEffects(f.Inputs, new(f.Resources), workers, f.Options, f.Lease);
        var coordinator = new BacktestingRunCoordinator(gateway, f.Actors, effects);
        var failed = await coordinator.RecoverAsync(stop, default);
        Assert.Equal(BacktestingRunStage.Failed, failed.Stage);
        var failedBytes = JsonSerializer.SerializeToUtf8Bytes(failed);
        var prefix = Path.Combine(f.Root, "control", "effects", failed.Id.Value.ToString("N"), failed.LastCommandId.ToString("N"));
        switch (fault)
        {
            case "original-changed": await File.AppendAllTextAsync(invocation.CompletionReceiptPath, " "); break;
            case "rejection-changed": await File.AppendAllTextAsync(prefix + ".completion-rejection.json", " "); break;
            case "proof-missing": File.Delete(prefix + ".evidence.json"); break;
            case "receipt-missing": File.Delete(prefix + ".receipt.json"); break;
            case "history-missing": history.Remove(failed.Id.Value); break;
            case "history-not-failed": history[failed.Id.Value] = failed with { Stage = BacktestingRunStage.Completed }; break;
            case "history-request": history[failed.Id.Value] = failed with { RequestSha256 = new('f', 64) }; break;
            case "ownership":
                await File.WriteAllBytesAsync(BacktestingOwnedWorkerProcess.OwnershipPath(invocation),
                    JsonSerializer.SerializeToUtf8Bytes(owner with { StackOwnerToken = Guid.NewGuid() })); break;
        }
        var choice = Assert.Single(await f.Inputs.ListAsync(default));
        var start = new BacktestingStartInput(Guid.NewGuid(), choice.FirstDate, choice.LastDate, 50_000,
            choice.SourceManifestSha256, choice.StrategyPresetSha256);
        var prepared = await f.Inputs.PrepareAsync(start, default);
        var accepted = await gateway.AcceptPreparedStartAsync(prepared, default);
        Assert.NotEqual(failed.Id, accepted.Id); Assert.Equal(failed.Id.Value, accepted.PreviousRunId);
        var next = await coordinator.AdvanceAsync(accepted, default);
        if (fault == "none")
        {
            Assert.Equal(BacktestingRunStage.Quiesced, next.Stage);
            f.Resources.ExecuteAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string?>(), Arg.Any<CancellationToken>()).Returns(async call =>
            {
                var action = call.ArgAt<string>(0); var manifest = call.ArgAt<string>(1);
                var bytes = await File.ReadAllBytesAsync(manifest); using var document = JsonDocument.Parse(bytes);
                var target = document.RootElement.GetProperty("Targets"); var identity = target.GetProperty("Identity");
                if (action == "prepare")
                {
                    var mutable = target.GetProperty("MutableDirectory").GetString()!;
                    Assert.StartsWith(Path.GetFullPath(f.Root) + Path.DirectorySeparatorChar, Path.GetFullPath(mutable));
                    Directory.CreateDirectory(mutable);
                    await File.WriteAllTextAsync(Path.Combine(mutable, "synthetic-import-admitted.json"), "Substituted resource adapter; no historical import claim");
                }
                return JsonSerializer.Serialize(new { Status = action == "retire" ? "Retired" : "Prepared",
                    RunId = identity.GetProperty("RunId").GetGuid(), Generation = identity.GetProperty("Generation").GetInt64(),
                    TargetSha256 = BacktestingControlEvidence.Hash(bytes) });
            });
            Assert.Equal(BacktestingRunStage.Reset, (await coordinator.AdvanceAsync(next, default)).Stage);
            Assert.Equal(2, f.Resources.ReceivedCalls().Count());
            Assert.Equal(failedBytes, JsonSerializer.SerializeToUtf8Bytes(history[failed.Id.Value]));
        }
        else
        {
            Assert.Equal(BacktestingRunStage.Failed, next.Stage);
            Assert.Empty(f.Resources.ReceivedCalls());
        }
        Assert.Equal(fault == "original-changed" ? bad.Concat(new byte[] { 32 }).ToArray() : bad,
            await File.ReadAllBytesAsync(invocation.CompletionReceiptPath));
        Assert.False(File.Exists(Path.Combine(Path.GetDirectoryName(invocation.CompletionReceiptPath)!, "completion-evidence.json")));
    }
}
