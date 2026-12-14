namespace TomasAI.IFM.Framework.SequenceId;

/// <summary>Supervised by its caller; never starts work in construction or from an ID-consumption call.</summary>
public sealed class SequenceIdPoolRefillWorker
{
    readonly ICachedSequenceIdPool pool;
    readonly int lowWatermark;
    Exception? lastFailure;

    public SequenceIdPoolRefillWorker(ICachedSequenceIdPool pool, int lowWatermark)
    {
        this.pool = pool ?? throw new ArgumentNullException(nameof(pool));
        if (lowWatermark <= 0) throw new ArgumentOutOfRangeException(nameof(lowWatermark));
        this.lowWatermark = lowWatermark;
    }

    public Exception? LastFailure => Volatile.Read(ref lastFailure);

    /// <summary>Runs one bounded refill attempt; failure is visible and leaves existing capacity intact.</summary>
    public async ValueTask<bool> RefillIfNeededAsync(CancellationToken cancellationToken = default)
    {
        if (pool.Available > lowWatermark) return true;
        try
        {
            await pool.ReplenishAsync(cancellationToken).ConfigureAwait(false);
            Volatile.Write(ref lastFailure, null);
            return true;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            Volatile.Write(ref lastFailure, exception);
            return false;
        }
    }

    /// <summary>One observed lifetime task with bounded retry backoff. The host must await it on shutdown.</summary>
    public async Task RunAsync(TimeSpan pollInterval, TimeSpan maximumBackoff, CancellationToken cancellationToken)
    {
        if (pollInterval <= TimeSpan.Zero || maximumBackoff < pollInterval)
            throw new ArgumentOutOfRangeException(nameof(pollInterval));
        var delay = pollInterval;
        while (!cancellationToken.IsCancellationRequested)
        {
            var healthy = await RefillIfNeededAsync(cancellationToken).ConfigureAwait(false);
            delay = healthy ? pollInterval : TimeSpan.FromTicks(Math.Min(maximumBackoff.Ticks,
                delay.Ticks > maximumBackoff.Ticks / 2 ? maximumBackoff.Ticks : delay.Ticks * 2));
            await Task.Delay(delay, cancellationToken).ConfigureAwait(false);
        }
    }
}
