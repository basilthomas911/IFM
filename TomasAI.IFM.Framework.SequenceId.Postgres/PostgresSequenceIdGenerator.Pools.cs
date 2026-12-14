using System.Collections.Concurrent;

namespace TomasAI.IFM.Framework.SequenceId.Postgres;

public sealed partial class PostgresSequenceIdGenerator
{
    readonly ConcurrentDictionary<(string Owner, SequenceName Sequence), Lazy<CachedPool>> _pools = new();

    public ICachedSequenceIdPool GetOrCreatePool(string owner, SequenceName sequence, SequenceIdPoolOptions options)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        ArgumentException.ThrowIfNullOrWhiteSpace(owner);
        ArgumentNullException.ThrowIfNull(options);
        if (owner.Length > 256) throw new ArgumentOutOfRangeException(nameof(owner));
        if (!Enum.IsDefined(sequence)) throw new ArgumentOutOfRangeException(nameof(sequence));
        options.Validate();
        var pool = _pools.GetOrAdd((owner, sequence), key => new Lazy<CachedPool>(
            () => new CachedPool(this, key.Owner, key.Sequence, options))).Value;
        if (pool.Options != options)
            throw new InvalidOperationException("An existing sequence pool cannot change its capacity or ID domain.");
        return pool;
    }

    sealed class CachedPool(PostgresSequenceIdGenerator generator, string owner, SequenceName sequence,
        SequenceIdPoolOptions options) : ICachedSequenceIdPool, IDisposable
    {
        readonly SequenceBlock?[] blocks = new SequenceBlock?[options.BlockCount];
        readonly SemaphoreSlim preparationGate = new(1, 1);
        public SequenceIdPoolOptions Options => options;
        public string Owner => owner;
        public SequenceName Sequence => sequence;
        public int Available
        {
            get
            {
                if (Volatile.Read(ref generator._disposed) != 0) return 0;
                var available = 0;
                for (var index = 0; index < blocks.Length; index++)
                    available += Volatile.Read(ref blocks[index])?.Remaining ?? 0;
                return available;
            }
        }

        public bool TryGetNext(out long identifier)
        {
            identifier = 0;
            if (Volatile.Read(ref generator._disposed) != 0) return false;
            for (var index = 0; index < blocks.Length; index++)
                if (Volatile.Read(ref blocks[index]) is { } block && block.TryGetNext(out identifier))
                    return true;
            return false;
        }

        public async ValueTask ReplenishAsync(CancellationToken cancellationToken = default)
        {
            ObjectDisposedException.ThrowIf(Volatile.Read(ref generator._disposed) != 0, generator);
            await preparationGate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                var state = generator._states.GetOrAdd(sequence,
                    static _ => new Lazy<SequenceState>(static () => new SequenceState())).Value;
                await state.RefillGate.WaitAsync(cancellationToken).ConfigureAwait(false);
                try
                {
                    for (var index = 0; index < blocks.Length; index++)
                    {
                        if (Volatile.Read(ref blocks[index]) is { Remaining: > 0 }) continue;
                        var block = await generator.ReserveBlockAsync(state, sequence, cancellationToken).ConfigureAwait(false);
                        // An unusable range is burned, never installed or returned to another cursor.
                        if (block.End > options.MaximumId)
                            throw new OverflowException("Reserved range exceeds this pool's business ID domain.");
                        Volatile.Write(ref blocks[index], block);
                    }
                }
                finally { state.RefillGate.Release(); }
            }
            finally { preparationGate.Release(); }
        }

        public void Dispose() => preparationGate.Dispose();
    }
}
