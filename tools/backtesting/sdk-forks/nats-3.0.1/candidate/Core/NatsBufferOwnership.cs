using System.Buffers;
using System.Runtime.CompilerServices;
using System.Threading.Channels;
namespace NATS.Client.Core;
/// <summary>Optional process-wide resource owner. Install once before creating any candidate connection.</summary>
public interface INatsBufferBudget
{
    void OnReleaseFailure();
    void ValidateConcurrentGrowth(long retainedBytes,long newBytes){}
    int QueueCapacity {get;}
    int MaxPayloadBytes {get;}
    IDisposable Reserve(long allocatedBytes,string purpose);
    IDisposable Enter(string kind);
    ValueTask<IDisposable> EnterAsync(string kind,CancellationToken cancellationToken){cancellationToken.ThrowIfCancellationRequested();return new(Enter(kind));}
    void ValidateChannel(int capacity,BoundedChannelFullMode fullMode);
}
public static class NatsBufferOwnership
{
    private static INatsBufferBudget? current;
    private static readonly AsyncLocal<ConstructorLeaseScope?> constructorLease=new();
    private static readonly AsyncLocal<AllocationScope?> allocationScope=new();
    public static CancellationToken CurrentAllocationCancellation {get{for(var scope=allocationScope.Value;scope!=null;scope=scope.Prior)if(scope.Active)return scope.Token;return default;}}
    public static IDisposable? BeginAllocationScope(CancellationToken token){if(!Active)return null;var scope=new AllocationScope(token,allocationScope.Value);allocationScope.Value=scope;return scope;}
    private sealed class AllocationScope(CancellationToken token,AllocationScope? prior):IDisposable{public CancellationToken Token=token;public AllocationScope? Prior=prior;public volatile bool Active=true;public void Dispose(){Active=false;if(ReferenceEquals(allocationScope.Value,this))allocationScope.Value=Prior;}}
    private static int connections;
    private static bool unownedAllocation;
    private static long finalizerFailures;
    public static long FinalizerFailures=>Interlocked.Read(ref finalizerFailures);
    private static readonly object installationGate=new();
    private static readonly ConditionalWeakTable<Array,BufferLease> allocations=new();
    internal static void MarkDefaultAllocation(){lock(installationGate){if(current!=null)throw new InvalidOperationException("NATS.BUDGET.INSTALL_RACED_ALLOCATION");unownedAllocation=true;}}
    public static bool Active=>Volatile.Read(ref current)!=null;
    public static void Install(INatsBufferBudget owner)
    {
        ArgumentNullException.ThrowIfNull(owner);
        lock(installationGate){if(connections!=0||unownedAllocation)throw new InvalidOperationException("NATS.BUDGET.INSTALL_AFTER_CONNECTION");
        if(current!=null)throw new InvalidOperationException("NATS.BUDGET.ALREADY_INSTALLED");current=owner;}
    }
    internal static void ReleaseFinalizer(IDisposable? lease)
    {
        try{lease?.Dispose();}catch{Interlocked.Increment(ref finalizerFailures);try{current?.OnReleaseFailure();}catch{}}
    }
    public static IDisposable? Enter(string kind)
    {
        // A prepaid metadata slot must commit even if the caller cancels after pipe Advance.
        if(constructorLease.Value is {} scope&&scope.TryTake(kind,out var lease))return lease;
        CurrentAllocationCancellation.ThrowIfCancellationRequested();
        return Volatile.Read(ref current)?.Enter(kind);
    }
    public static async ValueTask<IDisposable?> EnterAsync(string kind,CancellationToken cancellationToken=default)
    {
        cancellationToken.ThrowIfCancellationRequested();var owner=Volatile.Read(ref current);
        return owner==null?null:await owner.EnterAsync(kind,cancellationToken).ConfigureAwait(false);
    }
    public static IDisposable? BindConstructorLease(string kind,IDisposable? lease)
    {
        if(lease==null)return null;
        var scope=new ConstructorLeaseScope(kind,lease,constructorLease.Value);constructorLease.Value=scope;return scope;
    }
    private sealed class ConstructorLeaseScope(string kind,IDisposable lease,ConstructorLeaseScope? prior):IDisposable
    {
        private IDisposable? pending=lease;private int active=1;
        public bool TryTake(string requested,out IDisposable? result)
        {
            result=null;if(requested!=kind||Volatile.Read(ref active)==0)return false;
            result=Interlocked.Exchange(ref pending,null);return result!=null;
        }
        public void Dispose(){Interlocked.Exchange(ref active,0);if(ReferenceEquals(constructorLease.Value,this))constructorLease.Value=prior;Interlocked.Exchange(ref pending,null)?.Dispose();}
    }
    internal static IDisposable? ConnectionCreated(){INatsBufferBudget? owner;lock(installationGate){connections++;owner=current;}return Hold(Enter("connection"));}
    internal static NatsOpts Normalize(NatsOpts opts)=>current is {} owner?opts with {SubPendingChannelCapacity=Math.Min(opts.SubPendingChannelCapacity,owner.QueueCapacity),SubPendingChannelFullMode=BoundedChannelFullMode.Wait,MaxPayloadHardCap=Math.Min(opts.MaxPayloadHardCap,owner.MaxPayloadBytes)}:opts;
    internal static int QueueCapacity=>current?.QueueCapacity??throw new InvalidOperationException("NATS.BUDGET.NOT_INSTALLED");
    internal static IDisposable? Hold(IDisposable? lease)=>lease==null?null:new BufferLease(lease);
    internal static void ValidateChannel(int capacity,BoundedChannelFullMode fullMode)=>Volatile.Read(ref current)?.ValidateChannel(capacity,fullMode);
    internal static T[] Allocate<T>(int length,string purpose)
    {
        if(length<0)throw new ArgumentOutOfRangeException(nameof(length));
        var owner=Volatile.Read(ref current);
        if(owner==null){MarkDefaultAllocation();return new T[length];}
        var amount=checked((long)length*Unsafe.SizeOf<T>()+32);
        CurrentAllocationCancellation.ThrowIfCancellationRequested();var reservation=owner.Reserve(amount,purpose);
        try{CurrentAllocationCancellation.ThrowIfCancellationRequested();var array=new T[length];allocations.Add(array,new BufferLease(reservation,amount));return array;}catch{reservation.Dispose();throw;}
    }
    public static byte[] EncodeUtf8(string value)
    {
        if(!Active){MarkDefaultAllocation();return System.Text.Encoding.UTF8.GetBytes(value);}
        var array=Allocate<byte>(System.Text.Encoding.UTF8.GetByteCount(value),"utf8-protocol-copy");System.Text.Encoding.UTF8.GetBytes(value.AsSpan(),array.AsSpan());return array;
    }
    internal static void ValidateConcurrentGrowth(Array prior,long nextBytes){var owner=Volatile.Read(ref current);if(owner==null)return;owner.ValidateConcurrentGrowth(allocations.TryGetValue(prior,out var lease)?lease.AllocatedBytes:-1,nextBytes);}
    internal static void Return(Array array){if(allocations.TryGetValue(array,out var lease)){allocations.Remove(array);lease.Dispose();}else throw new InvalidOperationException("NATS.BUDGET.UNOWNED_ARRAY_RETURN");}
    public static byte[] Copy(in ReadOnlySequence<byte> source)
    {
        if(!Active){MarkDefaultAllocation();return source.ToArray();}
        var array=Allocate<byte>(checked((int)source.Length),"retained-payload-copy");source.CopyTo(array);return array;
    }
    // A copied raw delivery can escape a struct message. Its byte lease therefore survives dequeue
    // and is released only after the actual array becomes unreachable, never at next MoveNext.
    private sealed class BufferLease(IDisposable lease,long allocatedBytes=0):IDisposable
    {
        public long AllocatedBytes {get;}=allocatedBytes;
        private IDisposable? held=lease;
        public void Dispose(){Interlocked.Exchange(ref held,null)?.Dispose();GC.SuppressFinalize(this);}
        ~BufferLease(){ReleaseFinalizer(Interlocked.Exchange(ref held,null));}
    }
}
internal sealed class NatsOwnedArrayPool<T>:ArrayPool<T>
{
    public new static ArrayPool<T> Shared {get;}=new NatsOwnedArrayPool<T>();
    public override T[] Rent(int minimumLength)
    {
        if(minimumLength<0)throw new ArgumentOutOfRangeException(nameof(minimumLength));
        if(NatsBufferOwnership.Active)
        {
            // Preserve amortized IBufferWriter growth and charge all rounded spare capacity.
            var capacity=Capacity(minimumLength);
            return NatsBufferOwnership.Allocate<T>(capacity,"sdk-owned-array");
        }
        NatsBufferOwnership.MarkDefaultAllocation();return ArrayPool<T>.Shared.Rent(minimumLength);
    }
    private static int Capacity(int minimumLength){var rounded=minimumLength==0?0u:System.Numerics.BitOperations.RoundUpToPowerOf2(checked((uint)Math.Max(16,minimumLength)));return rounded>0&&rounded<=Array.MaxLength?checked((int)rounded):minimumLength;}
    internal static void ValidateGrowth(T[] prior,int minimumLength){if(NatsBufferOwnership.Active)NatsBufferOwnership.ValidateConcurrentGrowth(prior,checked((long)Capacity(minimumLength)*Unsafe.SizeOf<T>()+32));}
    public override void Return(T[] array,bool clearArray=false)
    {
        if(!NatsBufferOwnership.Active){ArrayPool<T>.Shared.Return(array,clearArray);return;}
        if(clearArray)array.AsSpan().Clear();NatsBufferOwnership.Return(array);
    }
    public static ArrayPool<T> Validate(ArrayPool<T> pool)
    {
        if(!NatsBufferOwnership.Active){NatsBufferOwnership.MarkDefaultAllocation();return pool;}
        if(!ReferenceEquals(pool,Shared)&&!ReferenceEquals(pool,ArrayPool<T>.Shared))throw new InvalidOperationException("NATS.BUDGET.CUSTOM_ARRAY_POOL_UNSUPPORTED");
        return Shared;
    }
}
