using System.Collections.Concurrent;
using System.Threading.Channels;
using TomasAI.IFM.Application.TradeBroker.Contracts;
using TomasAI.IFM.Domain.BrokerAccount.Contracts;

namespace TomasAI.IFM.Domain.BrokerAccount.Realtime;

public interface IBrokerAccountObservationRunAccessor
{
    BrokerAccountObservationBridge.RunState RequireCurrent();
    IBrokerAccountObservationRunLease CaptureCurrent();
}

public interface IBrokerAccountObservationRunLease : IDisposable
{
    BrokerAccountObservationBridge.RunState State { get; }
    IDisposable Enter();
}

public sealed partial class BrokerAccountObservationBridge
{
    /// <summary>Account reader/publication state for one explicit Run; construction performs no broker call.</summary>
    public sealed class RunState
    {
        public RunState(Guid runId,ITradeBroker broker):this(broker)
        {if(runId==Guid.Empty)throw new ArgumentException("An explicit Run identity is required.",nameof(runId));RunId=runId;}
        internal RunState(ITradeBroker broker)=>Broker=broker??throw new ArgumentNullException(nameof(broker));
        public Guid RunId{get;}
        public ITradeBroker Broker{get;}
        internal readonly SemaphoreSlim Lifecycle=new(1,1);
        internal CancellationTokenSource? Stop;
        internal Task? Reader;
        internal readonly SemaphoreSlim SnapshotPublication=new(1,1);
        internal BrokerAccountSnapshotEvidence? PendingAccount,LastConfirmedAccount;
        internal readonly Channel<bool> Wakeups=Channel.CreateBounded<bool>(new BoundedChannelOptions(1)
            {SingleReader=true,FullMode=BoundedChannelFullMode.DropWrite,AllowSynchronousContinuations=false});
        internal int Converged,ReaderActive;
        internal string? ReaderError,PublicationError;
        internal long Confirmed;
    }

    readonly RunState defaultState;
    readonly IBrokerAccountObservationRunAccessor? runContexts;
    readonly ConcurrentDictionary<RunState,byte> knownStates=new();
    readonly SemaphoreSlim applicationLifecycle=new(1,1);
    bool applicationStopping;
    int disposed;
    RunState CurrentState=>runContexts is null?defaultState:runContexts.RequireCurrent();
    ITradeBroker broker=>CurrentState.Broker;
    SemaphoreSlim snapshotPublication=>CurrentState.SnapshotPublication;
    ref BrokerAccountSnapshotEvidence? pendingAccount=>ref CurrentState.PendingAccount;
    ref BrokerAccountSnapshotEvidence? lastConfirmedAccount=>ref CurrentState.LastConfirmedAccount;
    Channel<bool> wakeups=>CurrentState.Wakeups;
    ref int converged=>ref CurrentState.Converged;
    ref int readerActive=>ref CurrentState.ReaderActive;
    ref string? readerError=>ref CurrentState.ReaderError;
    ref string? publicationError=>ref CurrentState.PublicationError;
    ref long confirmed=>ref CurrentState.Confirmed;
    Task? _run=>CurrentState.Reader;

    /// <summary>Attach the original Run's reader and publication task to the already resident bridge.</summary>
    public ValueTask AttachRunAsync()
    {
        if(runContexts is null)throw new InvalidOperationException("BrokerAccount.RESIDENT_RUN_ACCESSOR_REQUIRED");
        return StartStateAsync(runContexts.RequireCurrent(),runContexts);
    }
    public ValueTask StopRunAsync()
    {
        if(runContexts is null)throw new InvalidOperationException("BrokerAccount.RESIDENT_RUN_ACCESSOR_REQUIRED");
        return StopStateAsync(runContexts.RequireCurrent());
    }

    async ValueTask StartStateAsync(RunState state,IBrokerAccountObservationRunAccessor? accessor)
    {
        await applicationLifecycle.WaitAsync().ConfigureAwait(false);
        try
        {
            ObjectDisposedException.ThrowIf(Volatile.Read(ref disposed)!=0,this);
            if(applicationStopping)throw new InvalidOperationException("BrokerAccount.OBSERVATION_APPLICATION_STOPPING");
            await state.Lifecycle.WaitAsync().ConfigureAwait(false);
            try
            {
                if(state.Reader is not null)return;
                IBrokerAccountObservationRunLease? captured=accessor?.CaptureCurrent();
                if(captured is not null&&!ReferenceEquals(captured.State,state))
                {captured.Dispose();throw new InvalidOperationException("BrokerAccount.OBSERVATION_RUN_STATE_MISMATCH");}
                state.Stop=new();knownStates.TryAdd(state,0);
                try
                {
                    if(captured is null)state.Reader=RunAsync(state.Stop.Token);
                    else
                    {
                        var token=state.Stop.Token;
                        Task Start()=>Task.Run(async()=>
                        {
                            using(captured)
                            using(captured.Enter())await RunAsync(token).ConfigureAwait(false);
                        });
                        if(ExecutionContext.IsFlowSuppressed())state.Reader=Start();
                        else {using var flow=ExecutionContext.SuppressFlow();state.Reader=Start();}
                    }
                }
                catch{captured?.Dispose();state.Stop.Dispose();state.Stop=null;knownStates.TryRemove(state,out _);throw;}
            }
            finally{state.Lifecycle.Release();}
        }
        finally{applicationLifecycle.Release();}
    }

    async ValueTask StopStateAsync(RunState state)
    {
        await state.Lifecycle.WaitAsync().ConfigureAwait(false);
        try
        {
            if(state.Stop is not{}stop||state.Reader is not{}reader)return;
            await stop.CancelAsync().ConfigureAwait(false);
            try{await reader.ConfigureAwait(false);}
            catch(OperationCanceledException)when(stop.IsCancellationRequested){}
            finally
            {
                stop.Dispose();state.Stop=null;state.Reader=null;
                Volatile.Write(ref state.Converged,0);Volatile.Write(ref state.ReaderActive,0);
                knownStates.TryRemove(state,out _);
            }
        }
        finally{state.Lifecycle.Release();}
    }
}
