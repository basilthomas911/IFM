using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.Identity;
using TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Command.Actor;
using TomasAI.IFM.Framework.SequenceId;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.Identity;

namespace TomasAI.IFM.Application.Backtesting.Worker.UnitTests;

// Actual resident Host API; fake identity provider/pools only. No actor startup or financial execution.
public sealed class BacktestingResidentIdentifierPoolsTests
{
    static readonly SequenceIdPoolOptions Budget = new(2, 10);

    sealed class Pool(string owner, SequenceName sequence, int available = 0) : ICachedSequenceIdPool
    {
        public string Owner { get; } = owner;
        public SequenceName Sequence { get; } = sequence;
        public int Available { get; set; } = available;
        public int Refills;
        public int FailuresRemaining;
        public bool StayEmpty;
        public TaskCompletionSource? Entered, Continue;
        public bool TryGetNext(out long identifier) { identifier = 0; throw new InvalidOperationException("Preparation must not consume an identifier."); }
        public async ValueTask ReplenishAsync(CancellationToken token = default)
        {
            token.ThrowIfCancellationRequested(); Interlocked.Increment(ref Refills);
            Entered?.TrySetResult();
            if (Continue is not null) await Continue.Task.WaitAsync(token);
            if (FailuresRemaining > 0) { FailuresRemaining--; throw new IOException("Controlled partial startup refill failure"); }
            if (!StayEmpty) Available = 200;
        }
    }

    sealed class Api : ISequenceIdApi
    {
        public readonly List<(string Owner, SequenceName Sequence, SequenceIdPoolOptions Budget, Pool Pool)> Calls = [];
        public Func<string, SequenceName, Pool> Create = (owner, sequence) => new(owner, sequence);
        public ICachedSequenceIdPool GetOrCreatePool(string owner, SequenceName name, SequenceIdPoolOptions options)
        { var pool = Create(owner, name); Calls.Add((owner, name, options, pool)); return pool; }
        public ValueTask<long> GetSequenceIdAsync(SequenceName name, CancellationToken token = default)
            => throw new InvalidOperationException("Startup must use the existing cached pool API.");
        public ValueTask<long> GetHighWatermarkAsync(SequenceName name, CancellationToken token = default)
            => throw new InvalidOperationException("Startup must not query another identity API.");
    }

    static EsDailyResidentExecutionHost Host()
    {
        var context = Substitute.For<ICommandActorContext<EsDailyTradeExecutionCommandActor>>();
        context.ActorId.Returns(new ActorMailboxId(ActorType.Command, EsDailyTradeExecutionCommandActor.ActorName));
        return new(context, new(true, $"Emulator/identifier-component-{Guid.NewGuid():N}/ES/Daily", TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(2)),
            new ActorSystemBootstrap(), Substitute.For<IEsDailyExecutionActorRunBinding>(), NullLogger<EsDailyTradeExecutionCommandActor>.Instance);
    }

    [Fact]
    public async Task StartupPreparesThreeOwnedPoolsOnceAndRepeatedPreparationReusesExactHandles()
    {
        await using var host = Host(); var api = new Api();
        // Capacity exactly at the low watermark still needs the explicit startup prewarm.
        api.Create = (owner, sequence) => new(owner, sequence, Budget.LowWatermark);
        Assert.Throws<InvalidOperationException>(() => host.IdentifierPools);
        await host.PrepareIdentifierPoolsAsync(api, Budget, default);
        var prepared = host.IdentifierPools;
        Assert.Equal(3, api.Calls.Count);
        Assert.Same(api.Calls[0].Pool, prepared.Openings); Assert.Same(api.Calls[1].Pool, prepared.Closings); Assert.Same(api.Calls[2].Pool, prepared.Trades);
        Assert.Equal(SequenceName.Trade_OrderId, prepared.Openings.Sequence);
        Assert.Equal(SequenceName.Trade_OrderId, prepared.Closings.Sequence);
        Assert.Equal(SequenceName.Trade_TradeId, prepared.Trades.Sequence);
        Assert.NotSame(prepared.Openings, prepared.Closings);
        var prefix = api.Calls[0].Owner[..^"open".Length];
        Assert.StartsWith("ES.Daily/Resident/", prefix);
        Assert.Equal(prefix + "close", api.Calls[1].Owner); Assert.Equal(prefix + "trade", api.Calls[2].Owner);
        Assert.All(api.Calls, call => { Assert.Equal(call.Owner, call.Pool.Owner); Assert.Equal(Budget, call.Budget); Assert.Equal(1, call.Pool.Refills); });
        await host.PrepareIdentifierPoolsAsync(api, Budget with { }, default);
        Assert.Same(prepared, host.IdentifierPools); Assert.Equal(3, api.Calls.Count);
        Assert.All(api.Calls, call => Assert.Equal(1, call.Pool.Refills));
    }

    [Fact]
    public async Task ChangedProviderOrBudgetCannotReplaceAnAlreadyPreparedHost()
    {
        await using var host = Host(); var api = new Api(); var replacement = new Api();
        await host.PrepareIdentifierPoolsAsync(api, Budget, default); var prepared = host.IdentifierPools;
        await Assert.ThrowsAsync<InvalidOperationException>(() => host.PrepareIdentifierPoolsAsync(replacement, Budget, default));
        await Assert.ThrowsAsync<InvalidOperationException>(() => host.PrepareIdentifierPoolsAsync(api, Budget with { BlockCount = 3 }, default));
        Assert.Same(prepared, host.IdentifierPools); Assert.Empty(replacement.Calls); Assert.Equal(3, api.Calls.Count);
    }

    [Fact]
    public async Task PartialRefillFailureRetriesTheOriginalPoolsWithoutRegisteringOrRefillingWarmPoolsAgain()
    {
        await using var host = Host(); var api = new Api();
        api.Create = (owner, sequence) => new(owner, sequence) { FailuresRemaining = owner.EndsWith("/open", StringComparison.Ordinal) ? 1 : 0 };
        await Assert.ThrowsAsync<IOException>(() => host.PrepareIdentifierPoolsAsync(api, Budget, default));
        Assert.Throws<InvalidOperationException>(() => host.IdentifierPools);
        Assert.Equal(3, api.Calls.Count); var initial = api.Calls.Select(call => call.Pool).ToArray();
        Assert.Equal(1, initial[1].Refills); Assert.Equal(1, initial[0].Refills); Assert.Equal(0, initial[2].Refills);
        await host.PrepareIdentifierPoolsAsync(api, Budget, default);
        Assert.Same(initial[0], host.IdentifierPools.Openings); Assert.Same(initial[1], host.IdentifierPools.Closings); Assert.Same(initial[2], host.IdentifierPools.Trades);
        Assert.Equal(3, api.Calls.Count); Assert.Equal(1, initial[1].Refills); Assert.Equal(2, initial[0].Refills); Assert.Equal(1, initial[2].Refills);
    }

    [Theory]
    [InlineData("shared")]
    [InlineData("sequence")]
    [InlineData("owner")]
    public async Task InvalidPoolOwnershipOrSequenceCannotBecomeReadyOnRetry(string fault)
    {
        await using var host = Host(); var api = new Api(); Pool? shared = null;
        api.Create = (owner, sequence) =>
        {
            if (fault == "shared" && sequence == SequenceName.Trade_OrderId) return shared ??= new(owner, sequence, 200);
            if (fault == "sequence" && owner.EndsWith("/close", StringComparison.Ordinal)) return new(owner, SequenceName.Trade_TradeId, 200);
            if (fault == "owner" && owner.EndsWith("/open", StringComparison.Ordinal)) return new("Another application's pool", sequence, 200);
            return new(owner, sequence, 200);
        };
        for (var attempt = 0; attempt != 2; attempt++)
        {
            await Assert.ThrowsAsync<InvalidOperationException>(() => host.PrepareIdentifierPoolsAsync(api, Budget, default));
            Assert.Throws<InvalidOperationException>(() => host.IdentifierPools);
        }
        Assert.All(api.Calls, call => Assert.Equal(0, call.Pool.Refills));
    }

    [Fact]
    public async Task ConcurrentStartupCallsShareOnePoolSetAndOnePrewarmAttempt()
    {
        await using var host = Host(); var api = new Api();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var proceed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        api.Create = (owner, sequence) => new(owner, sequence) {
            Entered = owner.EndsWith("/close", StringComparison.Ordinal) ? entered : null,
            Continue = owner.EndsWith("/close", StringComparison.Ordinal) ? proceed : null };
        var first = host.PrepareIdentifierPoolsAsync(api, Budget, default);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var second = host.PrepareIdentifierPoolsAsync(api, Budget, default);
        try { Assert.False(second.IsCompleted); Assert.Equal(3, api.Calls.Count); }
        finally { proceed.TrySetResult(); }
        await Task.WhenAll(first, second).WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(3, api.Calls.Count); Assert.All(api.Calls, call => Assert.Equal(1, call.Pool.Refills));
        Assert.Same(api.Calls[0].Pool, host.IdentifierPools.Openings);
    }

    [Fact]
    public async Task AProviderThatCannotSupplyCapacityNeverPublishesReadyOrReallocatesPoolsOnRetry()
    {
        await using var host = Host(); var api = new Api(); api.Create = (owner, sequence) => new(owner, sequence) { StayEmpty = true };
        for (var attempt = 0; attempt != 2; attempt++)
        {
            await Assert.ThrowsAsync<InvalidOperationException>(() => host.PrepareIdentifierPoolsAsync(api, Budget, default));
            Assert.Throws<InvalidOperationException>(() => host.IdentifierPools);
        }
        Assert.Equal(3, api.Calls.Count); Assert.Equal(2, api.Calls[1].Pool.Refills);
    }
}
