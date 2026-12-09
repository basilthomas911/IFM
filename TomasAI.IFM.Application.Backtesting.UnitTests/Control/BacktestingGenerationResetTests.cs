using System.Security.Cryptography;
using System.Text.Json;
using NSubstitute;
using TomasAI.IFM.Application.Backtesting.Control;
using TomasAI.IFM.Application.Backtesting.Reset;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Domain.SystemAdmin.Shared.Backtesting.Run.Contracts;

namespace TomasAI.IFM.Application.Backtesting.UnitTests.Control;

public sealed class BacktestingGenerationResetTests
{
    sealed class Fixture : IDisposable
    {
        internal readonly string Root = Path.Combine(Path.GetTempPath(), "ifm-reset-unit-" + Guid.NewGuid().ToString("N"));
        internal string Manifest => Path.Combine(Root, "current.json");
        internal string Receipt => Path.Combine(Root, "reset.receipt.json");
        internal string Previous => Path.Combine(Root, "previous.json");
        internal readonly IBacktestingResourceProcess Process = Substitute.For<IBacktestingResourceProcess>();
        internal BacktestingRunEffect Effect { get; }
        internal BacktestingRunTargets Targets { get; }
        internal Fixture(bool previous = false)
        {
            Directory.CreateDirectory(Root);
            var instance = new string('a', 32);
            Targets = new(new(Guid.NewGuid(), 1), instance, Root);
            var old = new BacktestingRunTargets(new(Guid.NewGuid(), 1), instance, Root);
            var oldBytes = JsonSerializer.SerializeToUtf8Bytes(new { Version = 1, Targets = old });
            if (previous) File.WriteAllBytes(Previous, oldBytes);
            object? retiring = previous ? new { old.Identity.RunId, old.Identity.Generation, TargetSha256 = Hash(oldBytes) } : null;
            var bytes = JsonSerializer.SerializeToUtf8Bytes(new { Version = 1, Targets, PreviousRun = retiring });
            File.WriteAllBytes(Manifest, bytes);
            Effect = BacktestingRunEffect.Create(new BacktestingRun
            {
                Id = new(Targets.Identity.RunId), Generation = 1, Revision = 2, Stage = BacktestingRunStage.Quiesced,
                TargetRegistrySha256 = Hash(bytes), InfrastructureInstance = instance
            }, "Quiesced");
            Process.ExecuteAsync("prepare", Manifest, null, Arg.Any<CancellationToken>())
                .Returns(JsonSerializer.Serialize(new { Status = "Prepared", Targets.Identity.RunId, Generation = 1, TargetSha256 = Hash(bytes) }));
            Process.ExecuteAsync("retire", Previous, Manifest, Arg.Any<CancellationToken>())
                .Returns(JsonSerializer.Serialize(new { Status = "Retired", old.Identity.RunId, Generation = 1, TargetSha256 = Hash(oldBytes) }));
        }
        internal Task<BacktestingRunEffectReceipt> Reset(bool previous = false) => new BacktestingGenerationReset(Process)
            .ResetAsync(Effect, Manifest, previous ? Previous : null, Receipt, default);
        public void Dispose() => Directory.Delete(Root, true); // Exact test-owned GUID directory.
    }
    static string Hash(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));

    [Fact]
    public async Task CompletionIsRetainedOutsideRunStoresAndLostActorAcknowledgementDoesNotResetAgain()
    {
        using var f = new Fixture();
        var first = await f.Reset(); first.Require(f.Effect);
        Assert.Equal(first.EvidenceSha256, Hash(await File.ReadAllBytesAsync(f.Receipt + ".evidence.json")));
        Assert.Equal(first, await f.Reset());
        await f.Process.Received(1).ExecuteAsync("prepare", f.Manifest, null, Arg.Any<CancellationToken>());
        await f.Process.DidNotReceive().ExecuteAsync("retire", Arg.Any<string>(), Arg.Any<string?>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task PreviousRunIsRetiredBeforePreparingCurrentAndAnAmbiguousRetryUsesSameIdentities()
    {
        using var f = new Fixture(previous: true);
        var calls = new List<string>(); var fail = true;
        f.Process.When(x => x.ExecuteAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string?>(), Arg.Any<CancellationToken>()))
            .Do(call => { calls.Add(call.ArgAt<string>(0)); if (fail && call.ArgAt<string>(0) == "prepare") throw new IOException("Controlled lost process completion"); });
        await Assert.ThrowsAsync<IOException>(() => f.Reset(previous: true));
        Assert.False(File.Exists(f.Receipt));
        fail = false; await f.Reset(previous: true);
        Assert.Equal(new[] { "retire", "prepare", "retire", "prepare" }, calls);
    }

    [Fact]
    public async Task ChangedManifestOrWrongStageCannotInvokeResourceMutation()
    {
        using var f = new Fixture();
        await File.AppendAllTextAsync(f.Manifest, " ");
        await Assert.ThrowsAsync<InvalidDataException>(() => f.Reset());
        var wrong = f.Effect with { Run = f.Effect.Run with { Stage = BacktestingRunStage.Stopping } };
        await Assert.ThrowsAsync<InvalidOperationException>(() => new BacktestingGenerationReset(f.Process)
            .ResetAsync(wrong, f.Manifest, null, f.Receipt, default));
        Assert.Empty(f.Process.ReceivedCalls());
    }

    [Fact]
    public async Task AcceptedPredecessorCannotBeOmittedOrReplacedWithAnotherManifest()
    {
        using var f = new Fixture(previous: true);
        await Assert.ThrowsAsync<InvalidOperationException>(() => f.Reset());
        await File.AppendAllTextAsync(f.Previous, " ");
        await Assert.ThrowsAsync<InvalidDataException>(() => f.Reset(previous: true));
        Assert.Empty(f.Process.ReceivedCalls());
    }

    [Fact]
    public async Task WrongProcessReceiptCannotBeCommittedAndRetainedEvidenceCannotBeChanged()
    {
        using var f = new Fixture();
        f.Process.ExecuteAsync("prepare", f.Manifest, null, Arg.Any<CancellationToken>()).Returns(JsonSerializer.Serialize(new
            { Status = "Prepared", RunId = Guid.NewGuid(), Generation = 1, TargetSha256 = f.Effect.Run.TargetRegistrySha256 }));
        await Assert.ThrowsAsync<InvalidDataException>(() => f.Reset()); Assert.False(File.Exists(f.Receipt));
        using var valid = new Fixture(); await valid.Reset();
        await File.AppendAllTextAsync(valid.Receipt + ".evidence.json", " ");
        await Assert.ThrowsAsync<InvalidDataException>(() => valid.Reset());
        await valid.Process.Received(1).ExecuteAsync("prepare", valid.Manifest, null, Arg.Any<CancellationToken>());
    }
}
