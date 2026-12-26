using Ifm.SnapshotPreparationController;
using TomasAI.IFM.Application.Backtesting.CaseSupervision;
public sealed class PreparationConsoleOwnershipTests
{
 static SupervisionProfile Profile(){var d=new DirectoryInfo(AppContext.BaseDirectory);while(d is not null&&!Directory.Exists(Path.Combine(d.FullName,"tools/backtesting/SnapshotPreparationController")))d=d.Parent;var p=Path.Combine(d!.FullName,".artifacts/sp11c/prepared-normal-owned-v1/20261220T094844772719Z/inputs/resources.json");var b=File.ReadAllBytes(p);return SupervisionProfile.Read(b,TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2.WorkerV2Files.Hash(b));}
 [Fact]public async Task Quiet_console_is_not_an_inactivity_clock_when_real_original_owner_progress_continues()
 {
  var clock=new ManualTime();var p=Profile();using var owner=new AttemptSupervisor(p,AttemptBudgetIdentity.Create(Guid.NewGuid(),new('b',64),clock.GetUtcNow(),p,clock),_=>{},clock);using var input=new QuietStream();using var reader=new StreamReader(input);var path=Path.Combine(Path.GetTempPath(),"ifm-preparation-quiet-"+Guid.NewGuid().ToString("N"));
  try{var capture=PreparationConsoleCapture.DrainAsync(reader,path,owner,default);clock.Advance(TimeSpan.FromSeconds(p.NoProgressSeconds-1));owner.ObserveProgress("ControlledActualMetadataProgress",1);clock.Advance(TimeSpan.FromSeconds(2));await Task.Yield();Assert.False(capture.IsCompleted);Assert.Null(owner.Snapshot().Failure);input.Eof();var actual=await capture;Assert.True(actual.EofObserved);Assert.Equal(0,actual.CapturedBytes);Assert.True(await owner.JoinAsync());Assert.Equal(0,owner.Snapshot().UnjoinedEffects);}finally{File.Delete(path);}
 }
 [Fact]public async Task Actual_original_cancellation_joins_the_read_and_never_fabricates_EOF()
 {
  var p=Profile();using var owner=new AttemptSupervisor(p,AttemptBudgetIdentity.Create(Guid.NewGuid(),new('c',64),DateTimeOffset.UtcNow,p),_=>{});using var input=new QuietStream();using var reader=new StreamReader(input);using var stop=new CancellationTokenSource();var path=Path.Combine(Path.GetTempPath(),"ifm-preparation-cancel-"+Guid.NewGuid().ToString("N"));try{var capture=PreparationConsoleCapture.DrainAsync(reader,path,owner,stop.Token);stop.Cancel();await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>capture);Assert.True(await owner.JoinAsync());Assert.Equal(0,owner.Snapshot().UnjoinedEffects);}finally{File.Delete(path);}
 }
 sealed class QuietStream:Stream
 {
  readonly TaskCompletionSource<int> pending=new(TaskCreationOptions.RunContinuationsAsynchronously);public void Eof()=>pending.TrySetResult(0);
  public override ValueTask<int> ReadAsync(Memory<byte> bytes,CancellationToken token=default){token.Register(()=>pending.TrySetCanceled(token));return new(pending.Task);}
  public override bool CanRead=>true;public override bool CanSeek=>false;public override bool CanWrite=>false;public override long Length=>throw new NotSupportedException();public override long Position{get=>throw new NotSupportedException();set=>throw new NotSupportedException();}public override void Flush(){}public override int Read(byte[] b,int o,int c)=>throw new NotSupportedException();public override long Seek(long o,SeekOrigin s)=>throw new NotSupportedException();public override void SetLength(long v)=>throw new NotSupportedException();public override void Write(byte[] b,int o,int c)=>throw new NotSupportedException();
 }
 sealed class ManualTime:TimeProvider
 {
  readonly List<Timer> timers=[];long ticks;readonly DateTimeOffset origin=DateTimeOffset.UtcNow;public override DateTimeOffset GetUtcNow()=>origin.AddTicks(ticks);public override long GetTimestamp()=>ticks;public override long TimestampFrequency=>TimeSpan.TicksPerSecond;
  public override ITimer CreateTimer(TimerCallback callback,object? state,TimeSpan dueTime,TimeSpan period){var timer=new Timer(this,callback,state);timer.Change(dueTime,period);timers.Add(timer);return timer;}
  public void Advance(TimeSpan delta){ticks+=delta.Ticks;foreach(var t in timers.ToArray())t.Fire();}
  sealed class Timer(ManualTime clock,TimerCallback callback,object? state):ITimer
  {long due=long.MaxValue,period;bool disposed;public bool Change(TimeSpan d,TimeSpan p){due=d==Timeout.InfiniteTimeSpan?long.MaxValue:clock.ticks+d.Ticks;period=p==Timeout.InfiniteTimeSpan?0:p.Ticks;return true;}public void Fire(){if(!disposed&&due<=clock.ticks){due=period>0?clock.ticks+period:long.MaxValue;callback(state);}}public void Dispose()=>disposed=true;public ValueTask DisposeAsync(){Dispose();return ValueTask.CompletedTask;}}
 }
}
