using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.Time;
namespace TomasAI.IFM.Application.Backtesting.SnapshotRuntime;

public sealed record SnapshotFinancialTimerLimits(int MaximumRegistrations,int MaximumCallbacksPerAdvance);
/// <summary>Explicit logical timer owner. Every callback is followed by the caller's actual effect-join barrier; physical deadlines are external.</summary>
public sealed partial class SnapshotFinancialClock:TimeProvider,IReplayBusinessScheduler,IMessageFrameClockIdentity,IAsyncDisposable
{
    readonly object gate=new();readonly SnapshotScenarioClock clock;readonly SnapshotFinancialTimerLimits limits;
    readonly Func<CancellationToken,ValueTask> joinEffects;readonly SemaphoreSlim serial=new(1,1);
    readonly HashSet<Registration> timers=[];readonly AsyncLocal<FrameScope?> frame=new();readonly CancellationTokenSource lifetime=new();long sequence,lastRequested,tie;bool disposed,advancing,observed;Exception? failure;
    public SnapshotFinancialClock(EsDailyClockMapping mapping,Guid runId,Guid generation,SnapshotFinancialTimerLimits limits,Func<CancellationToken,ValueTask> joinEffects)
    {
        if(runId==Guid.Empty||generation==Guid.Empty||limits.MaximumRegistrations<=0||limits.MaximumCallbacksPerAdvance<=0)throw new ArgumentException("SNAPSHOT.FINANCIAL_CLOCK.OWNER_OR_LIMITS");
        clock=new(mapping);clock.RequireFinancialIdentity();this.limits=limits;this.joinEffects=joinEffects??throw new ArgumentNullException(nameof(joinEffects));RunId=runId;Generation=generation;
    }
    public SnapshotFinancialClock(EsDailyClockMapping mapping,Guid runId,Guid generation,SnapshotFinancialTimerLimits limits,Func<CancellationToken,ValueTask> joinEffects,long initialOriginalNs):this(mapping,runId,generation,limits,joinEffects)
    {clock.Advance(initialOriginalNs,0);}
    public string ClockDomainId=>clock.Mapping.ScenarioDomain;public Guid? RunId{get;}public Guid? Generation{get;}
    public Guid? ReplayFrameId=>frame.Value?.Read();public TimeProvider BusinessClock=>this;
    // Keep exact source/scenario ns; the DateTime surface uses the existing TIM03 ceiling.
    public override DateTimeOffset GetUtcNow()=>TomasAI.IFM.Application.Backtesting.Replay.ReplayInputMerge.ClockInstant(clock.GetTimestamp());public override long GetTimestamp()=>clock.GetTimestamp();public override long TimestampFrequency=>1_000_000_000;
    public override TimeZoneInfo LocalTimeZone=>TimeZoneInfo.Utc;
    public IDisposable EnterReplayFrame(Guid runId,Guid generation,Guid frameId)
    {
        if(runId!=RunId||generation!=Generation||frameId==Guid.Empty)throw new InvalidOperationException("SNAPSHOT.FINANCIAL_CLOCK.FRAME_FENCED");
        lock(gate)ObjectDisposedException.ThrowIf(disposed||lifetime.IsCancellationRequested,this);var scope=new FrameScope(this,frame.Value,frameId);frame.Value=scope;return scope;
    }
    public IDisposable Schedule(string owner,TimeSpan due,TimeSpan period,Func<CancellationToken,ValueTask> execute)
    {
        if(string.IsNullOrWhiteSpace(owner))throw new ArgumentException("Explicit timer owner required.");ArgumentNullException.ThrowIfNull(execute);
        var timer=new Registration(this,execute);timer.Change(due,period);return timer;
    }
    public override ITimer CreateTimer(TimerCallback callback,object? state,TimeSpan dueTime,TimeSpan period)
    {
        ArgumentNullException.ThrowIfNull(callback);var timer=new Registration(this,_=>{callback(state);return ValueTask.CompletedTask;});timer.Change(dueTime,period);return timer;
    }
    public async ValueTask AdvanceAndDrainAsync(long sourceNs,long tieOrdinal,CancellationToken token)
    {
        if(!await serial.WaitAsync(0,token).ConfigureAwait(false))throw new InvalidOperationException("SNAPSHOT.FINANCIAL_CLOCK.ADVANCE_BUSY");
        using var linked=CancellationTokenSource.CreateLinkedTokenSource(token,lifetime.Token);token=linked.Token;
        try
        {
            if(ReplayFrameId is null)throw new InvalidOperationException("SNAPSHOT.FINANCIAL_CLOCK.CAUSAL_FRAME_REQUIRED");
            lock(gate){ObjectDisposedException.ThrowIf(disposed,this);if(failure is not null)throw new InvalidOperationException("SNAPSHOT.FINANCIAL_CLOCK.PREVIOUS_EFFECT_UNJOINED",failure);if(sourceNs<clock.ScenarioNs||tieOrdinal<0||observed&&(sourceNs<lastRequested||sourceNs==lastRequested&&tieOrdinal<=tie))throw new InvalidDataException("SNAPSHOT.FINANCIAL_CLOCK.ORDER_REGRESSION");if(advancing)throw new InvalidOperationException("Clock advance already in progress.");advancing=true;}
            var callbacks=0;
            while(true)
            {
                Registration? timer;long actualDue=0;
                lock(gate)
                {
                    timer=timers.Where(t=>t.DueNs is {} due&&due<=sourceNs).OrderBy(t=>t.DueNs).ThenBy(t=>t.Sequence).FirstOrDefault();
                    if(timer is not null)
                    {
                        if(++callbacks>limits.MaximumCallbacksPerAdvance)throw new InvalidOperationException("SNAPSHOT.FINANCIAL_CLOCK.CALLBACK_LIMIT");
                        actualDue=timer.DueNs!.Value;

                    }
                }
                if(timer is null)break;
                token.ThrowIfCancellationRequested();
                await AcknowledgeNativeBeforeInstantAsync(actualDue,token).ConfigureAwait(false);
                lock(gate){if(timer.Stopped||timer.DueNs!=actualDue)throw new InvalidOperationException("SNAPSHOT.FINANCIAL_CLOCK.SELECTED_TIMER_CHANGED");if(actualDue>clock.ScenarioNs)clock.Advance(actualDue,0);timer.DueNs=timer.PeriodNs>0?checked(actualDue+timer.PeriodNs):null;timer.Sequence=++sequence;}
                await timer.Execute(token).ConfigureAwait(false);
                await joinEffects(token).ConfigureAwait(false);
                MarkOwnedEffectsJoined();
            }
            token.ThrowIfCancellationRequested();
            await AcknowledgeNativeBeforeInstantAsync(sourceNs,token).ConfigureAwait(false);
            if(sourceNs>clock.ScenarioNs)clock.Advance(sourceNs,tieOrdinal);
            else if(sourceNs<clock.ScenarioNs)throw new InvalidDataException("SNAPSHOT.FINANCIAL_CLOCK.ORDER_REGRESSION");
            await joinEffects(token).ConfigureAwait(false);
            MarkOwnedEffectsJoined();
            lock(gate){lastRequested=sourceNs;tie=tieOrdinal;observed=true;protectionRevision++;}
        }
        catch(Exception error){lock(gate)failure??=error;throw;}
        finally{lock(gate)advancing=false;serial.Release();}
    }
    public async ValueTask DisposeAsync(){lifetime.Cancel();await serial.WaitAsync().ConfigureAwait(false);try{lock(gate){disposed=true;foreach(var timer in timers)timer.Stopped=true;timers.Clear();}}finally{serial.Release();}}
    sealed class Registration(SnapshotFinancialClock owner,Func<CancellationToken,ValueTask> execute):ITimer
    {
        internal long? DueNs;internal long PeriodNs,Sequence;internal bool Stopped;internal Func<CancellationToken,ValueTask> Execute=>execute;
        public bool Change(TimeSpan dueTime,TimeSpan period)
        {
            if(dueTime<TimeSpan.Zero&&dueTime!=Timeout.InfiniteTimeSpan||period<TimeSpan.Zero&&period!=Timeout.InfiniteTimeSpan)throw new ArgumentOutOfRangeException();
            lock(owner.gate){ObjectDisposedException.ThrowIf(owner.disposed||owner.lifetime.IsCancellationRequested,owner);if(Stopped)return false;
                if(!owner.timers.Contains(this)&&owner.timers.Count>=owner.limits.MaximumRegistrations)throw new InvalidOperationException("SNAPSHOT.FINANCIAL_CLOCK.TIMER_LIMIT");
                owner.timers.Add(this);DueNs=dueTime==Timeout.InfiniteTimeSpan?null:checked(owner.clock.ScenarioNs+dueTime.Ticks*100);PeriodNs=period<=TimeSpan.Zero?0:checked(period.Ticks*100);Sequence=++owner.sequence;return true;}
        }
        public void Dispose(){lock(owner.gate){Stopped=true;owner.timers.Remove(this);DueNs=null;}}
        public ValueTask DisposeAsync(){Dispose();return ValueTask.CompletedTask;}
    }
    sealed class FrameScope(SnapshotFinancialClock owner,FrameScope? prior,Guid id):IDisposable
    {
        bool disposed;internal Guid Read()=>!disposed?id:throw new InvalidOperationException("SNAPSHOT.FINANCIAL_CLOCK.FRAME_EXPIRED");
        public void Dispose(){if(disposed)return;if(!ReferenceEquals(owner.frame.Value,this))throw new InvalidOperationException("SNAPSHOT.FINANCIAL_CLOCK.FRAME_SCOPE_ORDER");disposed=true;owner.frame.Value=prior;}
    }
}
