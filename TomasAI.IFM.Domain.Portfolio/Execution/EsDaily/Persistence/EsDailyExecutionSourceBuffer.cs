using System.Threading.Channels;
using System.Diagnostics;
using MessagePack;
using TomasAI.IFM.Domain.Portfolio.Shared.Execution.EsDaily;
using TomasAI.IFM.Domain.Portfolio.Operations;

namespace TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Persistence;

/// <summary>Bounded volatile source buffer. Only the supervised writer performs serialization/storage.</summary>
public sealed class EsDailyExecutionSourceBuffer
{
    public const int MaximumEventBytes = 4 * 1024 * 1024;
    readonly Channel<Batch> batches;
    readonly bool preserveExecutionContext;
    int available;
    Exception? failure;
    long durableRevision;
    int running;
    int startedEver;
    readonly object startup = new();
    readonly object progress = new();
    TaskCompletionSource committed = new(TaskCreationOptions.RunContinuationsAsynchronously);
    bool initialized;
    Batch? pendingBatch;
    public EsDailyExecutionSourceBuffer(int slots, bool preserveExecutionContext = false)
    {
        if (slots is < 4 or > 256) throw new ArgumentOutOfRangeException(nameof(slots));
        available = slots;
        this.preserveExecutionContext=preserveExecutionContext;
        batches = Channel.CreateBounded<Batch>(new BoundedChannelOptions(slots)
        { SingleReader = true, AllowSynchronousContinuations = false, FullMode = BoundedChannelFullMode.Wait });
    }
    public bool IsHealthy => Volatile.Read(ref running) != 0 && Volatile.Read(ref failure) is null;
    public Exception? LastFailure => Volatile.Read(ref failure);
    public long DurableRevision => Interlocked.Read(ref durableRevision);
    public int AvailableSlots => Volatile.Read(ref available);

    /// <summary>Awaits the writer's completed commit scope, without timer polling or early acknowledgement.</summary>
    public async Task WaitForDurableAsync(long revision,CancellationToken token)
    {
        if(revision<0)throw new ArgumentOutOfRangeException(nameof(revision));
        while(true)
        {
            Task changed;
            lock(progress)
            {
                if(DurableRevision>=revision)return;
                if(Volatile.Read(ref running)==0)throw new InvalidOperationException("Execution source writer stopped before the required durable revision.",LastFailure);
                changed=committed.Task;
            }
            await changed.WaitAsync(token).ConfigureAwait(false);
        }
    }
    void SignalProgress()
    {
        TaskCompletionSource prior;
        lock(progress){prior=committed;committed=new(TaskCreationOptions.RunContinuationsAsynchronously);}
        prior.TrySetResult();
    }

    /// <summary>Off-path restoration before the first writer lifetime; never resets an active or previously used writer.</summary>
    public void InitializeCommittedRevision(long revision)
    {
        lock (startup)
        {
            if (revision < 0 || startedEver != 0 || initialized)
                throw new InvalidOperationException("Committed source metadata must be restored before starting a fresh writer.");
            Interlocked.Exchange(ref durableRevision, revision);
            initialized = true;
        }
    }
    public bool TryReserve(int slots, out Reservation? reservation)
    {
        reservation = null;
        if (slots <= 0 || !IsHealthy) return false;
        while (true)
        {
            var current = Volatile.Read(ref available);
            if (current < slots) return false;
            if (Interlocked.CompareExchange(ref available, current - slots, current) != current) continue;
            reservation = new(this, slots);
            return true;
        }
    }
    public async Task RunWriterAsync(Func<IReadOnlyList<EsDailyTradeExecutionChangedEvent>, CancellationToken, Task> commit,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(commit);
        lock (startup)
        {
            if (Interlocked.CompareExchange(ref running, 1, 0) != 0)
                throw new InvalidOperationException("Only one execution source writer can run.");
            startedEver = 1;
        }
        try
        {
        while (true)
        {
            var batch = pendingBatch ??= await batches.Reader.ReadAsync(cancellationToken).ConfigureAwait(false);
            var retry = TimeSpan.FromMilliseconds(25);
            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();
                try
                {
                    foreach (var source in batch.Events)
                        if (MessagePackSerializer.Serialize(source).Length > MaximumEventBytes)
                            throw new InvalidDataException("Execution source exceeds its reserved byte bound.");
                    // Publish the durable revision only after the complete commit scope has closed.
                    using (var trace = PortfolioTelemetry.ActivitySource.StartActivity("portfolio.es_daily.source_commit", ActivityKind.Internal, batch.Parent))
                    {
                        trace?.SetTag("ifm.execution.role", "background_persistence");
                        if (batch.Context is null) await commit(batch.Events, cancellationToken).ConfigureAwait(false);
                        else
                        {
                            Task pending=Task.CompletedTask;
                            ExecutionContext.Run(batch.Context.CreateCopy(),_ => pending=commit(batch.Events,cancellationToken),null);
                            await pending.ConfigureAwait(false);
                        }
                    }
                    Interlocked.Add(ref available, batch.Slots);
                    pendingBatch = null;
                    Volatile.Write(ref failure, null);
                    Interlocked.Exchange(ref durableRevision, batch.Events[^1].Revision);
                    SignalProgress();
                    break;
                }
                catch (Exception exception) when (exception is not OperationCanceledException)
                {
                    Volatile.Write(ref failure, exception);
                    await Task.Delay(retry, cancellationToken).ConfigureAwait(false);
                    retry = TimeSpan.FromMilliseconds(Math.Min(1000, retry.TotalMilliseconds * 2));
                }
            }
        }
        }
        finally { Volatile.Write(ref running, 0); SignalProgress(); }
    }
    sealed record Batch(EsDailyTradeExecutionChangedEvent[] Events, int Slots, ActivityContext Parent, ExecutionContext? Context);
    public sealed class Reservation : IDisposable
    {
        readonly EsDailyExecutionSourceBuffer owner;
        readonly int slots;
        int finished;
        internal Reservation(EsDailyExecutionSourceBuffer owner, int slots) { this.owner = owner; this.slots = slots; }
        public void Publish(EsDailyTradeExecutionChangedEvent[] events)
        {
            if (events.Length == 0 || events.Length > slots || Interlocked.CompareExchange(ref finished, 1, 0) != 0)
                throw new InvalidOperationException("Invalid execution source reservation use.");
            if (!owner.batches.Writer.TryWrite(new(events, slots, Activity.Current?.Context ?? default,
                owner.preserveExecutionContext ? ExecutionContext.Capture() : null)))
                throw new InvalidOperationException("Reserved execution source capacity was unavailable.");
        }
        public void Dispose()
        {
            if (Interlocked.CompareExchange(ref finished, 1, 0) == 0) Interlocked.Add(ref owner.available, slots);
        }
    }
}
