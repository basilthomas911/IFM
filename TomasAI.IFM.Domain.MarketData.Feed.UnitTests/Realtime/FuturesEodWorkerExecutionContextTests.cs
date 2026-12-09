using Microsoft.Extensions.Logging.Abstractions;
using TomasAI.IFM.Domain.MarketData.Feed.FuturesEodData.Realtime;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.TickAggregation.Events;

namespace TomasAI.IFM.Domain.MarketData.Feed.UnitTests.Realtime;

public sealed class FuturesEodWorkerExecutionContextTests
{
    static readonly AsyncLocal<Scope?> Current = new();

    sealed class Scope(string id)
    {
        public bool Expired;
        public string Read() => Expired ? throw new InvalidOperationException("expired causal scope") : id;
    }

    [Fact]
    public async Task Every_message_uses_its_own_live_scope_across_async_projection()
    {
        var creation = new Scope("creation");
        Current.Value = creation;
        var observed = new List<string>();
        var worker = new FuturesEodTradeWorker(2, async _ =>
        {
            observed.Add(Current.Value!.Read());
            await Task.Yield();
            observed.Add(Current.Value!.Read());
            return true;
        }, NullLogger.Instance);
        try
        {
            creation.Expired = true;
            foreach (var id in new[] { "frame-one", "frame-two" })
            {
                var frame = new Scope(id);
                Current.Value = frame;
                await worker.EnqueueAsync(new FuturesTickTradeDataInsertedEvent());
                frame.Expired = true;
            }
            Current.Value = null;
            await worker.EnqueueOperationAsync(async () =>
            {
                Assert.Null(Current.Value);
                await Task.Yield();
                Assert.Null(Current.Value);
            });
            Assert.Equal(new[] { "frame-one", "frame-one", "frame-two", "frame-two" }, observed);
            Assert.Equal(0, worker.Pending);
        }
        finally { Current.Value = null; await worker.StopAsync(); }
    }

    [Fact]
    public async Task Operation_failure_is_reported_and_does_not_leak_context_into_next_item()
    {
        var worker = new FuturesEodTradeWorker(1, _ => ValueTask.FromResult(true), NullLogger.Instance);
        try
        {
            Current.Value = new Scope("failure");
            await Assert.ThrowsAsync<InvalidOperationException>(() => worker.EnqueueOperationAsync(async () =>
            {
                await Task.Yield();
                Assert.Equal("failure", Current.Value!.Read());
                throw new InvalidOperationException("projection failed");
            }).AsTask());
            Current.Value = new Scope("next");
            await worker.EnqueueOperationAsync(() =>
            {
                Assert.Equal("next", Current.Value!.Read());
                return ValueTask.CompletedTask;
            });
            Assert.Equal(0, worker.Pending);
        }
        finally { Current.Value = null; await worker.StopAsync(); }
    }
}
