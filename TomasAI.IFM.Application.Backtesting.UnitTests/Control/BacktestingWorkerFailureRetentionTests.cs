using System.Text.Json;
using TomasAI.IFM.Application.Backtesting.Control;
using TomasAI.IFM.Application.HostLifecycle.StackOwnership;
using TomasAI.IFM.Domain.SystemAdmin.Shared.Backtesting.Run.Contracts;

namespace TomasAI.IFM.Application.Backtesting.UnitTests.Control;

public sealed class BacktestingWorkerFailureRetentionTests
{
    sealed class Files : IDisposable
    {
        internal readonly string Root = Path.Combine(Path.GetTempPath(), "ifm-retained-failure-" + Guid.NewGuid().ToString("N"));
        internal readonly string DirectoryPath, Mutable;
        internal readonly BacktestingWorkerInvocation Invocation;
        internal readonly BacktestingWorkerOwnership Owner;
        internal readonly BacktestingWorkerFailure Failure;
        internal readonly byte[] Proof;
        internal Files()
        {
            DirectoryPath = Path.Combine(Root, "controller"); Mutable = Path.Combine(Root, "mutable");
            Directory.CreateDirectory(DirectoryPath); Directory.CreateDirectory(Mutable);
            var run = new BacktestingRun { Id = new(Guid.NewGuid()), Generation = 1, OperationId = Guid.NewGuid(),
                RequestSha256 = new('a', 64), TargetRegistrySha256 = new('b', 64), Stage = BacktestingRunStage.Replaying };
            var input = new BacktestingStartInput(run.OperationId, new(2026, 11, 4), new(2026, 11, 4), 50_000, new('c', 64), new('d', 64));
            Invocation = new(1, run, input, Path.Combine(Root, "frozen.json"), Path.Combine(Root, "source.json"),
                Path.Combine(Root, "preset.json"), Path.Combine(Root, "target.json"), Path.Combine(Root, "generation.json"), Mutable,
                Path.Combine(DirectoryPath, "ready.json"), Path.Combine(DirectoryPath, "completed.json"), Guid.NewGuid(),
                new(101, 100, "C:/fixture/controller.exe"), Path.Combine(Root, "stack-owner.json"));
            var bytes = JsonSerializer.SerializeToUtf8Bytes(Invocation); File.WriteAllBytes(Path.Combine(DirectoryPath, "invocation.json"), bytes);
            Owner = new(1, run.Id.Value, 1, run.TargetRegistrySha256, Invocation.StackOwnerToken, Invocation.Controller,
                new(102, 200, "C:/fixture/worker.exe"), BacktestingControlEvidence.Hash(bytes));
            File.WriteAllBytes(Path.Combine(DirectoryPath, "ready.json.ownership.json"), JsonSerializer.SerializeToUtf8Bytes(Owner));
            Failure = new(1, run.Id.Value, 1, run.RequestSha256, run.TargetRegistrySha256, "REPLAY.ORIGINAL_PROCESSING_FAILED", "Original redacted processing failure");
            File.WriteAllBytes(BacktestingOwnedWorkerProcess.FailurePath(Invocation), JsonSerializer.SerializeToUtf8Bytes(Failure));
            Proof = JsonSerializer.SerializeToUtf8Bytes(new { Version = 1, RunId = run.Id.Value, Generation = 1,
                TargetSha256 = run.TargetRegistrySha256, Scope = "BacktestingWorkers", TradingWorkers = new[] { Owner.Worker }, RetiringRuns = Array.Empty<object>() });
        }
        internal Task Retain() => BacktestingRetainedWorkerFailure.RetainAsync(Invocation, Owner, DirectoryPath, Proof, default);
        internal Task<BacktestingWorkerFailure?> Read() => BacktestingRetainedWorkerFailure.ReadAsync(Invocation, DirectoryPath, default);
        public void Dispose() => Directory.Delete(Root, true);
    }

    [Fact]
    public async Task Exact_original_failure_survives_retirement_without_creating_completion_or_financial_evidence()
    {
        using var f = new Files(); var original = File.ReadAllBytes(BacktestingOwnedWorkerProcess.FailurePath(f.Invocation));
        await f.Retain(); Assert.Equal(f.Failure, await f.Read());
        Assert.Equal(original, File.ReadAllBytes(Path.Combine(f.DirectoryPath, "worker-failure.original.json")));
        Directory.Delete(f.Mutable, true); Assert.Equal(f.Failure, await f.Read());
        Assert.False(File.Exists(f.Invocation.CompletionReceiptPath)); Assert.False(File.Exists(Path.Combine(f.DirectoryPath, "completion-evidence.json")));
    }

    [Fact]
    public async Task Repeated_quiescence_keeps_the_first_immutable_exit_and_failure_receipts()
    {
        using var f = new Files(); await f.Retain(); var before = File.ReadAllBytes(Path.Combine(f.DirectoryPath, "worker-failure.retained.json"));
        await f.Retain(); Assert.Equal(before, File.ReadAllBytes(Path.Combine(f.DirectoryPath, "worker-failure.retained.json")));
        Assert.Equal(f.Failure, await f.Read());
    }

    [Theory]
    [InlineData("body")] [InlineData("descriptor")] [InlineData("exit")] [InlineData("invocation")] [InlineData("owner")]
    public async Task Retained_tamper_or_foreign_authority_is_never_replaced_with_a_valid_looking_failure(string fault)
    {
        using var f = new Files(); await f.Retain();
        var file = fault switch { "body" => "worker-failure.original.json", "descriptor" => "worker-failure.retained.json",
            "exit" => "worker-failure.quiescence.json", "owner" => "ready.json.ownership.json", _ => "invocation.json" };
        var path = Path.Combine(f.DirectoryPath, file);
        if (fault == "descriptor")
        {
            var d = JsonSerializer.Deserialize<BacktestingRetainedFailureDescriptor>(File.ReadAllBytes(path))!;
            File.WriteAllBytes(path, JsonSerializer.SerializeToUtf8Bytes(d with { RunId = Guid.NewGuid() }));
        }
        else File.AppendAllText(path, " ");
        // Added whitespace is still a different immutable body/owner/invocation or exit proof.
        if (fault == "owner")
        {
            File.WriteAllBytes(path, JsonSerializer.SerializeToUtf8Bytes(f.Owner with { Generation = 2 }));
        }
        await Assert.ThrowsAsync<InvalidDataException>(() => f.Read());
    }

    [Fact]
    public async Task Different_supplied_attempt_cannot_read_retained_originals()
    {
        using var f = new Files(); await f.Retain();
        await Assert.ThrowsAsync<InvalidDataException>(() => BacktestingRetainedWorkerFailure.ReadAsync(
            f.Invocation with { Run = f.Invocation.Run with { RequestSha256 = new('f', 64) } }, f.DirectoryPath, default));
    }

    [Theory]
    [InlineData("worker")] [InlineData("target")]
    public async Task Retention_requires_the_exact_current_or_retiring_writer_in_actual_quiescence_proof(string fault)
    {
        using var f = new Files();
        var proof = JsonSerializer.SerializeToUtf8Bytes(new { Version = 1, RunId = f.Owner.RunId, Generation = 1,
            TargetSha256 = fault == "target" ? new string('e', 64) : f.Owner.TargetRegistrySha256, Scope = "BacktestingWorkers",
            TradingWorkers = fault == "worker" ? Array.Empty<StackProcessIdentity>() : new[] { f.Owner.Worker }, RetiringRuns = Array.Empty<object>() });
        await Assert.ThrowsAsync<InvalidDataException>(() => BacktestingRetainedWorkerFailure.RetainAsync(f.Invocation, f.Owner, f.DirectoryPath, proof, default));
        Assert.False(File.Exists(Path.Combine(f.DirectoryPath, "worker-failure.retained.json")));
    }

    [Theory]
    [InlineData("oversized")] [InlineData("foreign")] [InlineData("detail")]
    public async Task Unqualified_original_failure_is_not_retained(string fault)
    {
        using var f = new Files(); var body = fault == "oversized" ? new byte[65537] : JsonSerializer.SerializeToUtf8Bytes(f.Failure with
            { RunId = fault == "foreign" ? Guid.NewGuid() : f.Failure.RunId, Detail = fault == "detail" ? new('x', 4097) : f.Failure.Detail });
        File.WriteAllBytes(BacktestingOwnedWorkerProcess.FailurePath(f.Invocation), body);
        await Assert.ThrowsAsync<InvalidDataException>(() => f.Retain()); Assert.False(File.Exists(Path.Combine(f.DirectoryPath, "worker-failure.retained.json")));
    }

    [Fact]
    public async Task Mutable_conflict_and_missing_retained_body_fail_closed_without_overwrite()
    {
        using var f = new Files(); await f.Retain();
        File.WriteAllBytes(BacktestingOwnedWorkerProcess.FailurePath(f.Invocation), JsonSerializer.SerializeToUtf8Bytes(f.Failure with { Detail = "changed" }));
        await Assert.ThrowsAsync<InvalidDataException>(() => f.Read()); await Assert.ThrowsAsync<InvalidDataException>(() => f.Retain());
        File.Delete(BacktestingOwnedWorkerProcess.FailurePath(f.Invocation)); File.Delete(Path.Combine(f.DirectoryPath, "worker-failure.original.json"));
        await Assert.ThrowsAsync<FileNotFoundException>(() => f.Read());
    }

    [Fact]
    public async Task Legitimate_absence_stays_absent_and_incomplete_retention_is_explicit()
    {
        using var f = new Files(); File.Delete(BacktestingOwnedWorkerProcess.FailurePath(f.Invocation)); await f.Retain(); Assert.Null(await f.Read());
        File.WriteAllText(Path.Combine(f.DirectoryPath, "worker-failure.quiescence.json"), "{}");
        await Assert.ThrowsAsync<InvalidDataException>(() => f.Read()); await Assert.ThrowsAsync<InvalidDataException>(() => f.Retain());
    }
}

public sealed partial class BacktestingProcessRunEffectsTests
{
    [PythonFact]
    public async Task Actual_joined_child_failure_and_completion_rejection_both_survive_mutable_retirement_and_tamper_is_visible()
    {
        using var f = new Fixture(ArchiveWorker); var (stop, invocation, replay) = await StartArchiveWorker(f);
        var owner = await BacktestingControlEvidence.ReadAsync<BacktestingWorkerOwnership>(BacktestingOwnedWorkerProcess.OwnershipPath(invocation), default);
        await f.Workers.QuiesceAsync([owner], Guid.NewGuid(), default); await Assert.ThrowsAnyAsync<Exception>(async () => await replay);
        var original = new BacktestingWorkerFailure(1, stop.Id.Value, stop.Generation, stop.RequestSha256, stop.TargetRegistrySha256,
            "REPLAY.ORIGINAL_PROCESSING_FAILED", "Original failure remains independent of missing completion");
        await File.WriteAllBytesAsync(BacktestingOwnedWorkerProcess.FailurePath(invocation), JsonSerializer.SerializeToUtf8Bytes(original));
        File.Delete(invocation.CompletionReceiptPath);
        var effect = BacktestingRunEffect.Create(stop, "Stopping");
        var rejected = await Assert.ThrowsAsync<BacktestingCompletionRejection>(() => f.Effects.QuiesceAsync(effect, default));
        var failed = stop with { Stage = BacktestingRunStage.Failed, Revision = stop.Revision + 1, LastCommandId = effect.OperationId,
            EvidenceSha256 = rejected.Quiescence.EvidenceSha256, Detail = "CompletionRejectionSha256=" + rejected.RejectionSha256 };
        var output = new BacktestingControlOutput(f.Inputs, f.Effects, f.Options);
        var before = await output.ReadAsync(failed, default); Assert.Equal(original, before.Failure);
        Directory.Delete(invocation.MutableDirectory, true);
        var after = await output.ReadAsync(failed, default); Assert.Equal(original, after.Failure);
        Assert.Equal("BACKTEST.WORKER.ADMITTED_REPLAY_COMPLETION_MISSING", after.CompletionUnavailable!.Code);
        Assert.Null(after.Completion); Assert.Null(after.Results); Assert.Null(after.Worker); Assert.Null(after.FailureUnavailable);
        var directory = Path.GetDirectoryName(invocation.ReadinessReceiptPath)!;
        await File.AppendAllTextAsync(Path.Combine(directory, "worker-failure.original.json"), " ");
        var tampered = await output.ReadAsync(failed, default);
        Assert.Null(tampered.Failure); Assert.NotNull(tampered.FailureUnavailable); Assert.NotNull(tampered.CompletionUnavailable);
        Assert.Null(tampered.Completion); Assert.Null(tampered.Results);
    }
}
