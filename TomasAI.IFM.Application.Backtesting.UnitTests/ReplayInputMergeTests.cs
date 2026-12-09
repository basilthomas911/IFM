using System.Runtime.CompilerServices;
using TomasAI.IFM.Application.Backtesting.Replay;

namespace TomasAI.IFM.Application.Backtesting.UnitTests;

public sealed class ReplayInputMergeTests
{
    static ReplayScheduledInput<string> Input(string source, long ordinal, long time, ReplayInputPriority priority = ReplayInputPriority.MarketData) =>
        new(time, time - 2, time - 1, source, ordinal, priority, source + ordinal);
    static async IAsyncEnumerable<ReplayScheduledInput<string>> Rows(params ReplayScheduledInput<string>[] rows)
    {
        foreach (var row in rows) { yield return row; await Task.CompletedTask; }
    }
    static async Task<List<ReplayScheduledInput<string>>> Read(Dictionary<string, IAsyncEnumerable<ReplayScheduledInput<string>>> sources)
    {
        var result = new List<ReplayScheduledInput<string>>();
        await foreach (var item in ReplayInputMerge.MergeAsync(sources)) result.Add(item);
        return result;
    }

    [Fact]
    public async Task AvailabilityWinsOverExchangeTimestampAndEqualTimesUseFixedSourceOrder()
    {
        var lateExchangeEvent = Input("a", 2, 30) with { EventNs = 5 };
        var result = await Read(new()
        {
            ["b"] = Rows(Input("b", 1, 20)), ["a"] = Rows(Input("a", 1, 20), lateExchangeEvent)
        });
        Assert.Equal(["a1", "b1", "a2"], result.Select(row => row.Payload));
        Assert.Equal(5, result[^1].EventNs); // Original exchange time is preserved, never restamped.
    }

    [Fact]
    public async Task SameInstantMarketInputPrecedesBrokerResponseAndBusinessTimer()
    {
        var result = await Read(new()
        {
            ["a-timer"] = Rows(Input("a-timer", 1, 20, ReplayInputPriority.BusinessTimer)),
            ["b-broker"] = Rows(Input("b-broker", 1, 20, ReplayInputPriority.BrokerResponse)),
            ["z-market"] = Rows(Input("z-market", 1, 20))
        });
        Assert.Equal(["z-market1", "b-broker1", "a-timer1"], result.Select(row => row.Payload));
    }

    [Fact]
    public async Task RegressingSourceCannotBeReorderedUsingUnboundedLookAhead() =>
        await Assert.ThrowsAsync<InvalidDataException>(() => Read(new() { ["a"] = Rows(Input("a", 1, 30), Input("a", 2, 20)) }));

    [Fact]
    public async Task DuplicateOrdinalAndForgedSourceIdentityFailVisibly()
    {
        await Assert.ThrowsAsync<InvalidDataException>(() => Read(new() { ["a"] = Rows(Input("a", 1, 20), Input("a", 1, 30)) }));
        await Assert.ThrowsAsync<InvalidDataException>(() => Read(new() { ["a"] = Rows(Input("another", 1, 20)) }));
    }

    [Fact]
    public async Task FutureSourceFactsCannotBePublishedBeforeAvailability() =>
        await Assert.ThrowsAsync<InvalidDataException>(() => Read(new()
        { ["a"] = Rows(Input("a", 1, 20) with { ReceiveNs = 21 }) }));

    [Fact]
    public async Task EarlyStopClosesSourcesAndPrefetchRemainsOneRecordPerSource()
    {
        var read = 0; var closed = 0;
        async IAsyncEnumerable<ReplayScheduledInput<string>> Source(string id, [EnumeratorCancellation] CancellationToken token = default)
        {
            try
            {
                for (var index = 1; index <= 1000; index++)
                {
                    token.ThrowIfCancellationRequested(); read++;
                    yield return Input(id, index, index * 10);
                    await Task.CompletedTask;
                }
            }
            finally { closed++; }
        }
        await using (var merged = ReplayInputMerge.MergeAsync(new Dictionary<string, IAsyncEnumerable<ReplayScheduledInput<string>>>
            { ["a"] = Source("a"), ["b"] = Source("b") }).GetAsyncEnumerator())
        {
            Assert.True(await merged.MoveNextAsync());
            Assert.Equal(2, read);
        }
        Assert.Equal(2, closed);
    }

    [Fact]
    public void NanosecondFactsUseCeilingForDotnetClockWithoutChangingOriginalTimes()
    {
        Assert.Equal(DateTimeOffset.UnixEpoch.AddTicks(2), ReplayInputMerge.ClockInstant(101));
        Assert.Equal(DateTimeOffset.UnixEpoch.AddTicks(1), ReplayInputMerge.ClockInstant(100));
        Assert.Throws<ArgumentOutOfRangeException>(() => ReplayInputMerge.ClockInstant(0));
    }
}
