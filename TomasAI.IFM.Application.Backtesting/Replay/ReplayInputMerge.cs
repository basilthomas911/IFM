using System.Runtime.CompilerServices;

namespace TomasAI.IFM.Application.Backtesting.Replay;

/// <summary>Versioned same-instant ordering; domain stop/target/cutoff precedence remains in the existing exit engine.</summary>
public enum ReplayInputPriority { MarketData = 0, SessionBoundary = 10, BrokerResponse = 20, BusinessTimer = 30 }

/// <summary>Owned input metadata. Availability is distinct from original exchange/receive times.</summary>
public sealed record ReplayScheduledInput<T>(long AvailabilityNs, long EventNs, long ReceiveNs,
    string SourceId, long SourceOrdinal, ReplayInputPriority Priority, T Payload);

/// <summary>Deterministically merges ordered inputs with at most one buffered record per source.</summary>
public static class ReplayInputMerge
{
    public const string OrderingVersion = "IFM.Replay.AvailabilityPrioritySourceOrdinal.v1";

    /// <summary>Ceiling avoids treating a genuine nanosecond source record as future data in the 100ns .NET clock.</summary>
    public static DateTimeOffset ClockInstant(long availabilityNs)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(availabilityNs);
        return DateTimeOffset.UnixEpoch.AddTicks(checked(availabilityNs / 100 + (availabilityNs % 100 == 0 ? 0 : 1)));
    }

    public static async IAsyncEnumerable<ReplayScheduledInput<T>> MergeAsync<T>(
        IReadOnlyDictionary<string, IAsyncEnumerable<ReplayScheduledInput<T>>> sources,
        int maximumSources = 128, [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(sources);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maximumSources);
        if (sources.Count > maximumSources) throw new InvalidOperationException("REPLAY.SOURCE_CAPACITY_EXCEEDED");
        if (sources.Keys.Any(string.IsNullOrWhiteSpace)) throw new ArgumentException("Explicit source identities are required.", nameof(sources));
        var cursors = new List<Cursor<T>>(sources.Count);
        var queue = new PriorityQueue<Cursor<T>, InputKey>(new InputKeyComparer());
        try
        {
            foreach (var source in sources.OrderBy(pair => pair.Key, StringComparer.Ordinal))
            {
                var cursor = new Cursor<T>(source.Key, source.Value.GetAsyncEnumerator(cancellationToken));
                cursors.Add(cursor);
                if (await cursor.MoveNextAsync().ConfigureAwait(false)) queue.Enqueue(cursor, cursor.Key);
            }
            while (queue.TryDequeue(out var current, out _))
            {
                cancellationToken.ThrowIfCancellationRequested();
                yield return current.Current;
                if (await current.MoveNextAsync().ConfigureAwait(false)) queue.Enqueue(current, current.Key);
            }
        }
        finally
        {
            // Attempt every close even if a source's cleanup fails.
            List<Exception>? failures = null;
            foreach (var cursor in cursors)
            {
                try { await cursor.Enumerator.DisposeAsync().ConfigureAwait(false); }
                catch (Exception error) { (failures ??= []).Add(error); }
            }
            if (failures is not null) throw new AggregateException("Replay source cleanup failed.", failures);
        }
    }

    readonly record struct InputKey(long Availability, ReplayInputPriority Priority, string Source, long Ordinal);
    sealed class InputKeyComparer : IComparer<InputKey>
    {
        public int Compare(InputKey left, InputKey right)
        {
            var result = left.Availability.CompareTo(right.Availability);
            if (result != 0) return result;
            result = left.Priority.CompareTo(right.Priority);
            if (result != 0) return result;
            result = StringComparer.Ordinal.Compare(left.Source, right.Source);
            return result != 0 ? result : left.Ordinal.CompareTo(right.Ordinal);
        }
    }

    sealed class Cursor<T>(string sourceId, IAsyncEnumerator<ReplayScheduledInput<T>> enumerator)
    {
        long lastAvailability;
        long lastOrdinal;
        ReplayInputPriority lastPriority;
        public IAsyncEnumerator<ReplayScheduledInput<T>> Enumerator { get; } = enumerator;
        public ReplayScheduledInput<T> Current => Enumerator.Current;
        public InputKey Key => new(Current.AvailabilityNs, Current.Priority, sourceId, Current.SourceOrdinal);

        public async ValueTask<bool> MoveNextAsync()
        {
            if (!await Enumerator.MoveNextAsync().ConfigureAwait(false)) return false;
            var value = Current;
            if (value.SourceId != sourceId || value.AvailabilityNs <= 0 || value.SourceOrdinal <= lastOrdinal ||
                value.AvailabilityNs < lastAvailability || value.EventNs <= 0 || value.ReceiveNs <= 0 ||
                value.AvailabilityNs == lastAvailability && value.Priority < lastPriority ||
                value.EventNs > value.AvailabilityNs || value.ReceiveNs > value.AvailabilityNs || !Enum.IsDefined(value.Priority))
                throw new InvalidDataException("REPLAY.SOURCE_ORDER_OR_AVAILABILITY_INVALID: " + sourceId);
            lastAvailability = value.AvailabilityNs;
            lastOrdinal = value.SourceOrdinal;
            lastPriority = value.Priority;
            return true;
        }
    }
}
