using TomasAI.IFM.Shared.EventModelActor.Contracts;

namespace TomasAI.IFM.Application.Backtesting.Replay;

public sealed partial class ResidentReplayRunRouter : IReplayIndependentRunSource
{
    const int MaximumIndependentRuns=32;
    readonly Dictionary<Guid,IndependentRegistration> independentRuns=[];

    /// <summary>Enable background data access only after this exact Run's services are bound.</summary>
    public void EnableIndependentRuns(ResidentReplayRunContext context)
    {
        lock(sync)
        {
            var entry=RequireRegistered(context);
            if(independentRuns.Count>=MaximumIndependentRuns)
                throw new InvalidOperationException("REPLAY.RESIDENT.BACKGROUND_OWNER_CAPACITY");
            if(!independentRuns.TryAdd(context.RunId,new(entry)))
                throw new InvalidOperationException("REPLAY.RESIDENT.BACKGROUND_BIND_IS_ONE_SHOT");
        }
    }

    public IReadOnlyList<IReplayIndependentRunLease> CaptureIndependentRuns(string owner)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(owner);
        lock(sync)
        {
            var leases=new List<IReplayIndependentRunLease>(independentRuns.Count);
            foreach(var registration in independentRuns.Values)
            {
                if(!registration.Enabled)continue;
                registration.Entry.Captured++;
                registration.InFlight++;
                leases.Add(new IndependentLease(this,registration,new(this,registration.Entry)));
            }
            return leases;
        }
    }

    /// <summary>Stop new polling leases and join prior access before private storage is closed.</summary>
    public Task StopIndependentRunsAsync(ResidentReplayRunContext context,CancellationToken token=default)
    {
        Task joined;
        lock(sync)
        {
            _=RequireRegistered(context);
            if(!independentRuns.TryGetValue(context.RunId,out var registration))return Task.CompletedTask;
            registration.Enabled=false;
            joined=registration.InFlight==0?Task.CompletedTask:
                (registration.Joined??=new(TaskCreationOptions.RunContinuationsAsynchronously)).Task;
        }
        return joined.WaitAsync(token);
    }

    void RequireIndependentReleased(ResidentReplayRunContext context)
    {
        if(independentRuns.TryGetValue(context.RunId,out var registration)&&
           (registration.Enabled||registration.InFlight!=0))
            throw new InvalidOperationException("REPLAY.RESIDENT.BACKGROUND_OWNER_STILL_ENABLED");
    }

    sealed class IndependentRegistration(Entry entry)
    {
        public Entry Entry{get;}=entry;
        public bool Enabled=true;
        public int InFlight;
        public TaskCompletionSource? Joined;
    }
    sealed class IndependentLease(ResidentReplayRunRouter owner,IndependentRegistration registration,CapturedRun captured)
        :IReplayIndependentRunLease
    {
        int disposed;
        public Guid RunId=>registration.Entry.Context.RunId;
        public IDisposable Enter()
        {
            ObjectDisposedException.ThrowIf(Volatile.Read(ref disposed)!=0,this);
            return captured.Enter();
        }
        public void Dispose()
        {
            lock(owner.sync)
            {
                if(Interlocked.Exchange(ref disposed,1)!=0)return;
                captured.Dispose();
                if(--registration.InFlight==0)registration.Joined?.TrySetResult();
            }
        }
    }
}
