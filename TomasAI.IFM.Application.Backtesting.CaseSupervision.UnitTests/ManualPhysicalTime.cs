public sealed class ManualPhysicalTime:TimeProvider
{
 DateTimeOffset utc=new(2026,12,18,0,0,0,TimeSpan.Zero);long ticks;readonly List<Timer> timers=[];
 public override DateTimeOffset GetUtcNow()=>utc;public override long GetTimestamp()=>ticks;public override long TimestampFrequency=>TimeSpan.TicksPerSecond;
 public override ITimer CreateTimer(TimerCallback callback,object? state,TimeSpan due,TimeSpan period){var timer=new Timer(this,callback,state,due,period);timers.Add(timer);return timer;}
 public void ShiftUtc(TimeSpan delta)=>utc+=delta;
 public void Advance(TimeSpan elapsed){utc+=elapsed;ticks+=elapsed.Ticks;foreach(var timer in timers.ToArray())timer.Fire(ticks);}
 sealed class Timer(ManualPhysicalTime owner,TimerCallback callback,object? state,TimeSpan due,TimeSpan period):ITimer
 {long at=owner.ticks+due.Ticks;TimeSpan period=period;bool disposed;public bool Change(TimeSpan dueTime,TimeSpan period){this.period=period;at=owner.ticks+dueTime.Ticks;return !disposed;}public void Fire(long ticks){if(disposed||ticks<at)return;at=period>TimeSpan.Zero?ticks+period.Ticks:long.MaxValue;callback(state);}public void Dispose()=>disposed=true;public ValueTask DisposeAsync(){Dispose();return ValueTask.CompletedTask;}}
}
