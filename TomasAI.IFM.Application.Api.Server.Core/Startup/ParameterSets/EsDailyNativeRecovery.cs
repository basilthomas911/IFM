using System.Threading.Channels;
using TomasAI.IFM.Application.MarketData.Contracts.Historical;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Commands;

namespace TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;

/// <summary>Trading-date durable capture lanes, with independent legacy migration.
/// Business authority remains in actor streams; replay retains its original FIFO.</summary>
public sealed class EsDailyNativeRecovery(EsDailyNativeInputQueue live, TimeProvider clock, IMarketSessionCalendar calendar) : IAsyncDisposable
{
    readonly SemaphoreSlim initialize = new(1, 1);
    readonly Dictionary<DateOnly, EsDailyNativeInputQueue> lanes = [];
    readonly HashSet<DateOnly> restored = [];
    readonly Channel<byte> available = Channel.CreateBounded<byte>(new BoundedChannelOptions(1)
        { FullMode = BoundedChannelFullMode.DropWrite, AllowSynchronousContinuations = false });
    EsDailyNativeInputQueue? leaseOwner;
    EsDailyNativeInputQueue.Lease? currentLease;
    public EsDailyNativeInputQueue? Historical { get; } = live.IsReplay ? null : live.CreateHistoricalRecoveryQueue();
    public static bool IsCurrentSession(DateOnly date, TimeProvider clock, IMarketSessionCalendar calendar)
        => date == calendar.GetValueDate(clock.GetUtcNow());
    internal bool AllowsEntries(DateOnly date, bool historical)
        => !historical && (live.IsReplay || IsCurrentSession(date, clock, calendar));
    EsDailyNativeInputQueue Lane(DateOnly date)
    {
        lock (lanes)
        {
            if (!lanes.TryGetValue(date, out var lane)) lanes.Add(date, lane = live.CreateSessionQueue(date));
            return lane;
        }
    }
    async Task RestoreAsync(DateOnly date, CancellationToken token)
    {
        await initialize.WaitAsync(token).ConfigureAwait(false);
        try
        {
            if (restored.Contains(date)) return;
            // Restore only this date's authentic pending batches before fresh
            // captures, preserving same-session chronology across migration.
            await live.CopySessionAsync(date, Lane(date), token).ConfigureAwait(false);
            restored.Add(date);
        }
        finally { initialize.Release(); }
    }
    public async ValueTask AppendAsync(IReadOnlyList<GenerateFuturesItiSignalCommand> sources, CancellationToken token)
    {
        if (live.IsReplay) { await live.AppendAsync(sources, token).ConfigureAwait(false); return; }
        if (sources.Count is < 1 or > 64 || sources.Any(source => source.ValueDate != sources[0].ValueDate || source.ContractId != sources[0].ContractId))
            throw new InvalidDataException("ES_DAILY.MIXED_NATIVE_SESSION_BATCH");
        var date = sources[0].ValueDate;
        await RestoreAsync(date, token).ConfigureAwait(false);
        await Lane(date).AppendAsync(sources, token).ConfigureAwait(false);
        available.Writer.TryWrite(1);
    }
    public async Task<EsDailyNativeInputQueue.Lease?> PeekCurrentAsync(CancellationToken token)
    {
        var owner = live;
        if (!live.IsReplay)
        {
            var today = calendar.GetValueDate(clock.GetUtcNow());
            await RestoreAsync(today, token).ConfigureAwait(false);
            owner = Lane(today);
        }
        var lease = await owner.PeekAsync(token).ConfigureAwait(false);
        if (lease is not null) { leaseOwner = owner; currentLease = lease; }
        return lease;
    }
    public async Task AcknowledgeCurrentAsync(EsDailyNativeInputQueue.Lease lease, CancellationToken token)
    {
        if (!ReferenceEquals(lease, currentLease) || leaseOwner is null) throw new InvalidOperationException("ES_DAILY.QUEUE_LEASE_NOT_OWNED");
        await leaseOwner.AcknowledgeAsync(lease, token).ConfigureAwait(false);
        currentLease = null; leaseOwner = null;
    }
    public async ValueTask WaitForCurrentAsync(CancellationToken token)
    {
        if (live.IsReplay) await live.WaitForAvailableAsync(token).ConfigureAwait(false);
        else _ = await available.Reader.ReadAsync(token).ConfigureAwait(false);
    }
    public async Task MigratePendingAsync(CancellationToken token)
    {
        if (Historical is null) return;
        while (await live.PeekAsync(token).ConfigureAwait(false) is { } lease)
        {
            var first = lease.Sources[0];
            if (lease.Sources.Any(source => source.ContractId != first.ContractId || source.ValueDate != first.ValueDate))
                throw new InvalidDataException("ES_DAILY.MIXED_NATIVE_SESSION_BATCH");
            if (first.ValueDate >= calendar.GetValueDate(clock.GetUtcNow()))
            {
                await RestoreAsync(first.ValueDate, token).ConfigureAwait(false);
                await Lane(first.ValueDate).AppendAsync(lease.Sources, token).ConfigureAwait(false);
                available.Writer.TryWrite(1);
            }
            else await Historical.AppendAsync(lease.Sources, token).ConfigureAwait(false);
            await live.AcknowledgeAsync(lease, token).ConfigureAwait(false);
        }
        foreach (var date in live.ExistingSessionDates().Where(date => date < calendar.GetValueDate(clock.GetUtcNow())))
        {
            var lane = Lane(date);
            while (await lane.PeekAsync(token).ConfigureAwait(false) is { } lease)
            {
                await Historical.AppendAsync(lease.Sources, token).ConfigureAwait(false);
                await lane.AcknowledgeAsync(lease, token).ConfigureAwait(false);
            }
        }
    }
    public async ValueTask DisposeAsync()
    {
        available.Writer.TryComplete();
        foreach (var lane in lanes.Values) await lane.DisposeAsync().ConfigureAwait(false);
        if (Historical is not null) await Historical.DisposeAsync().ConfigureAwait(false);
    }
}
