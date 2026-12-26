using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
using TomasAI.IFM.Application.Backtesting.CaseSupervision;
using System.Security.Cryptography;
using System.Text;

namespace Ifm.SnapshotFinancialCausality;

/// <summary>
/// Counts causally admitted work, not mailbox depth. A parent must register every child
/// before acknowledging its durable completion. A retry retains its existing ticket.
/// </summary>
/// <remarks>
/// This in-process accounting primitive is not a durable outbox or a cross-process
/// acknowledgement protocol. Those adapters must preserve the ticket until their
/// durable work is delivered or explicitly terminal. Future logical waits complete
/// their current work only after their future timer is durably registered.
/// </remarks>
public sealed class FinancialCausalBarrier
{
    readonly object sync = new();
    readonly HashSet<Work> outstanding = [];
    readonly int capacity;
    TaskCompletionSource quiescent = Completed();
    TaskCompletionSource? changed;
    Work? activeRoot;
    long sequence;
    bool fenced;
    Exception? failure;
    Guid frameId;
    public ReplayGeneration Identity { get; }

    public FinancialCausalBarrier(ReplayGeneration identity, int maximumOutstanding = 100_000)
    {
        ArgumentNullException.ThrowIfNull(identity);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maximumOutstanding);
        Identity = identity;
        capacity = maximumOutstanding;
    }

    internal void RequireCoordinatorRoot(Work root)
    {lock(sync){if(!ReferenceEquals(activeRoot,root))throw new InvalidOperationException("FINANCIAL.CAUSAL.ORIGINAL_ROOT_REQUIRED");root.RequireActive(Identity);}}
    public int OutstandingCount { get { lock (sync) return outstanding.Count; } }

    /// <summary>Continues after a genuinely drained bootstrap root. A caller
    /// cannot choose a counter or skip outstanding bootstrap effects.</summary>
    public long QuiescentFrameSequence(ReplayGeneration identity)
    {
        lock (sync)
        {
            RequireGeneration(identity);
            if (outstanding.Count != 0) throw new InvalidOperationException("REPLAY.CAUSAL_WORK_PENDING");
            return sequence;
        }
    }

    /// <summary>Rejects late/foreign actor work after its root frame drained or changed.</summary>
    public void RequireFrame(ReplayGeneration identity, Guid expectedFrame)
    {
        lock (sync)
        {
            RequireGeneration(identity);
            if (expectedFrame == Guid.Empty || expectedFrame != frameId || outstanding.Count == 0)
                throw new InvalidOperationException("REPLAY.CAUSAL_FRAME_NOT_ACTIVE");
        }
    }

    /// <summary>Admits exactly one source/timer frame after the previous frame is fully drained.</summary>
    public Work BeginFrame(ReplayGeneration identity, long frameSequence)
    {
        lock (sync)
        {
            RequireGeneration(identity);
            if (outstanding.Count != 0) throw new InvalidOperationException("REPLAY.CAUSAL_WORK_PENDING");
            if (frameSequence <= 0 || frameSequence != checked(sequence + 1)) throw new InvalidOperationException("REPLAY.FRAME_OUT_OF_ORDER");
            var text = "IFM.Replay.CausalFrame.v1:" + Identity.RunId.ToString("N") + ":" +
                Identity.Generation.ToString(System.Globalization.CultureInfo.InvariantCulture) + ":" +
                frameSequence.ToString(System.Globalization.CultureInfo.InvariantCulture);
            var hash = SHA256.HashData(Encoding.UTF8.GetBytes(text));
            hash[6] = (byte)((hash[6] & 15) | 128); hash[8] = (byte)((hash[8] & 63) | 128);
            frameId = new Guid(hash.AsSpan(0, 16), bigEndian: true);
            sequence = frameSequence;
            var work = Add();
            activeRoot = work;
            return work;
        }
    }

    /// <summary>Waits without moving logical time; cancellation must be supplied from physical time.</summary>
    public Task WaitForQuiescenceAsync(CancellationToken physicalCancellation)
    {
        lock (sync)
        {
            if (failure is not null) return Task.FromException(failure);
            if (fenced) return Task.FromException(new InvalidOperationException("REPLAY.GENERATION_FENCED"));
            return quiescent.Task.WaitAsync(physicalCancellation);
        }
    }

    /// <summary>Joins all descendants while the exact coordinator root remains
    /// admitted. A projection boundary can therefore await actual downstream
    /// durability before invoking business callbacks without completing its root,
    /// changing frame identities or advancing logical time.</summary>
    public async Task WaitForChildrenAsync(Work root, CancellationToken physicalCancellation)
    {
        ArgumentNullException.ThrowIfNull(root);
        while (true)
        {
            physicalCancellation.ThrowIfCancellationRequested();
            Task signal;
            lock (sync)
            {
                if (failure is not null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
                root.RequireOwner(this);
                if (!ReferenceEquals(activeRoot, root) || !outstanding.Contains(root))
                    throw new InvalidOperationException("REPLAY.BOUNDARY_REQUIRES_ACTIVE_ROOT");
                if (outstanding.Count == 1) return;
                signal = (changed ??= new(TaskCreationOptions.RunContinuationsAsynchronously)).Task;
            }
            await signal.WaitAsync(physicalCancellation).ConfigureAwait(false);
        }
    }

    void NotifyChanged()
    {
        var signal = changed;
        changed = null;
        signal?.TrySetResult();
    }

    /// <summary>Stops admission and wakes pending waiters without certifying unfinished work complete.</summary>
    public void Fence()
    {
        lock (sync)
        {
            fenced = true;
            NotifyChanged();
            if (outstanding.Count > 0) quiescent.TrySetException(new InvalidOperationException("REPLAY.GENERATION_FENCED"));
        }
    }

    void RequireGeneration(ReplayGeneration identity)
    {
        if (failure is not null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
        if (fenced || identity != Identity) throw new InvalidOperationException("REPLAY.GENERATION_FENCED");
    }

    Work Add()
    {
        if (outstanding.Count >= capacity) throw new InvalidOperationException("REPLAY.CAUSAL_CAPACITY_EXCEEDED");
        if (outstanding.Count == 0) quiescent = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var work = new Work(this);
        outstanding.Add(work);
        NotifyChanged();
        return work;
    }

    static TaskCompletionSource Completed()
    {
        var result = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        result.SetResult();
        return result;
    }

    /// <summary>One bounded live-work receipt. Completion is explicit; disposal cannot acknowledge a failed write.</summary>
    public sealed class Work
    {
        readonly FinancialCausalBarrier owner;
        bool completed;
        bool failed;
        internal Work(FinancialCausalBarrier owner) => (this.owner, FrameId, FrameSequence) = (owner, owner.frameId, owner.sequence);
        /// <summary>Stable root identity shared by children and persisted message origins.</summary>
        public Guid FrameId { get; }
        /// <summary>Immutable coordinator admission order, also shared by children.</summary>
        public long FrameSequence { get; }

        internal void RequireOwner(FinancialCausalBarrier expected)
        {
            if (!ReferenceEquals(owner, expected)) throw new InvalidOperationException("REPLAY.CAUSAL_WORK_OWNER_MISMATCH");
            RequireActive(expected.Identity);
        }

        /// <summary>Rejects stale, foreign or already-completed work before a side effect.</summary>
        public void RequireActive(ReplayGeneration identity)
        {
            lock (owner.sync)
            {
                owner.RequireGeneration(identity);
                if (completed) throw new InvalidOperationException("REPLAY.PARENT_ALREADY_ACKNOWLEDGED");
            }
        }

        public Work RegisterChild(ReplayGeneration identity)
        {
            lock (owner.sync)
            {
                owner.RequireGeneration(identity);
                if (completed) throw new InvalidOperationException("REPLAY.PARENT_ALREADY_ACKNOWLEDGED");
                return owner.Add();
            }
        }

        /// <summary>Reserves a bounded fan-out atomically; capacity rejection adds no partial children.</summary>
        public Work[] RegisterChildren(ReplayGeneration identity, int count)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(count);
            lock (owner.sync)
            {
                owner.RequireGeneration(identity);
                if (completed) throw new InvalidOperationException("REPLAY.PARENT_ALREADY_ACKNOWLEDGED");
                if (count > owner.capacity - owner.outstanding.Count) throw new InvalidOperationException("REPLAY.CAUSAL_CAPACITY_EXCEEDED");
                var children = new Work[count];
                for (var index = 0; index < children.Length; index++) children[index] = owner.Add();
                return children;
            }
        }

        /// <summary>Preserves this outstanding ticket and faults current/future waits; never certifies completion.</summary>
        public void ReportFailure(Exception error)
        {
            ArgumentNullException.ThrowIfNull(error);
            lock (owner.sync)
            {
                if (completed) throw new InvalidOperationException("REPLAY.COMPLETED_WORK_CANNOT_FAIL");
                failed = true;
                owner.failure ??= error;
                owner.quiescent.TrySetException(owner.failure);
                owner.NotifyChanged();
            }
        }

        /// <summary>Call only after durable commit and registration of all downstream effects.</summary>
        public void CompleteAfterDurableEffectsRegistered()
        {
            lock (owner.sync)
            {
                if (failed) throw new InvalidOperationException("REPLAY.FAILED_WORK_CANNOT_COMPLETE", owner.failure);
                if (completed) return; // Transport acknowledgement retries are idempotent.
                completed = true;
                owner.outstanding.Remove(this);
                owner.NotifyChanged();
                if (!owner.fenced && owner.outstanding.Count == 0) owner.quiescent.TrySetResult();
            }
        }
    }
}
