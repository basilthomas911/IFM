using System.Text.Json;
using TomasAI.IFM.Application.Backtesting.Replay;
namespace TomasAI.IFM.Application.Backtesting.Worker.Trading;
public sealed partial class BacktestingResidentFinancialSourceOwner
{
 async ValueTask DispatchTimersAsync(ReplayTimeProvider time,ReplayCausalBarrier.Work frame,CancellationToken token)
 {
  if(!ReferenceEquals(time,resources.Clock)||time.ReplayFrameId!=frame.FrameId)throw new InvalidDataException("BACKTEST.SOURCE.TIMER_OWNER_CHANGED");
  time.DispatchDueTimers(settings.MaximumTimerCallbacks);
  await resources.Paper.ObserveCommittedReplayFramesAsync(resources.Native.Binding.Session,token).ConfigureAwait(false);
 }
 async ValueTask DispatchTimerFrameAsync(DateTimeOffset due,CancellationToken token)
 {
  if(++timerFrames>settings.MaximumTimerFrames)throw new InvalidOperationException("BACKTEST.SOURCE.TIMER_FRAME_LIMIT");
  await dispatcher.AcknowledgeNativeClockAsync(resources.Clock.Identity,resources.Clock.GetUtcNow(),token).ConfigureAwait(false);
  resources.Clock.AdvanceClockTo(due);await dispatcher.AcknowledgeNativeClockAsync(resources.Clock.Identity,due,token).ConfigureAwait(false);
  currentFrame=BeginFrame();
  using(EnterCurrentFrame()){
   await dispatcher.DispatchDueTimersAsync(resources.Clock,currentFrame,token).ConfigureAwait(false);
   await resources.Barrier.WaitForChildrenAsync(currentFrame,token).ConfigureAwait(false);
  }
  if(resources.Clock.NextTimerUtc<=due)throw new InvalidOperationException("BACKTEST.SOURCE.DUE_TIMER_NOT_DISPATCHED");
  currentFrame.CompleteAfterDurableEffectsRegistered();await resources.Barrier.WaitForQuiescenceAsync(token).ConfigureAwait(false);
  await dispatcher.AcknowledgeNativeClockAsync(resources.Clock.Identity,due,token).ConfigureAwait(false);currentFrame=null;
 }
 ReplayCausalBarrier.Work BeginFrame()
 {
  frameSequence=checked(resources.Barrier.QuiescentFrameSequence(resources.Clock.Identity)+1);
  return resources.Barrier.BeginFrame(resources.Clock.Identity,frameSequence);
 }
 public async ValueTask PrepareCompletionAsync(CancellationToken token)
 {
  EnterOperation(token);
  try{
   if(drained)return;
   if(completing){if(currentFrame is null)throw new InvalidOperationException("BACKTEST.SOURCE.RETAINED_COMPLETION_FRAME_MISSING");return;}
   if(fault is not null||currentRow is not null||currentFrame is not null||resources.Native.HasUnconfirmedFrame)throw new InvalidOperationException("BACKTEST.SOURCE.UNCONFIRMED_SOURCE_RETAINED");
   while(resources.Clock.NextTimerUtc is{} due&&due<=resources.Clock.GetUtcNow())await DispatchTimerFrameAsync(due,token).ConfigureAwait(false);
   currentFrame=BeginFrame();completing=true;
   using(EnterCurrentFrame()){
    await dispatcher.FlushProjectionAsync(currentFrame,token).ConfigureAwait(false);
    await resources.Paper.ObserveCommittedReplayFramesAsync(resources.Native.Binding.Session,token).ConfigureAwait(false);
    await resources.Paper.ReconcileReplayFillsAsync(token).ConfigureAwait(false);
    await resources.Barrier.WaitForChildrenAsync(currentFrame,token).ConfigureAwait(false);
   }
  }catch(Exception error){Failed(error);throw;}finally{Volatile.Write(ref operation,0);}
 }
 public async Task JoinAsync(CancellationToken token)
 {
  EnterOperation(token);
  try{
   if(drained)return;
   if(fault is not null||!completing||currentFrame is null||resources.Native.HasUnconfirmedFrame)throw new InvalidOperationException("BACKTEST.SOURCE.ACTUAL_COMPLETION_REQUIRED");
   using(EnterCurrentFrame()){
    await resources.Barrier.WaitForChildrenAsync(currentFrame,token).ConfigureAwait(false);
    var owner=await resources.Broker.ReadSubmissionOwnershipAsync(token).ConfigureAwait(false);
    var account=await resources.Broker.GetAccountSnapshotAsync(token).ConfigureAwait(false);
    if(resources.Paper.ReplayEvidence is not{Retired:true} result||result.Session!=resources.Native.Binding.Session||
       !account.Complete||account.Positions.Any(p=>p.SignedQuantity!=0)||owner.AccountAlias!=account.AccountAlias||owner.ExclusiveOwnerActive||
       resources.Work.CaptureUsage().PendingReceipts!=0)throw new InvalidOperationException("BACKTEST.SOURCE.ACTUAL_FINANCIAL_CLOSURE_PENDING");
   }
   currentFrame.CompleteAfterDurableEffectsRegistered();await resources.Barrier.WaitForQuiescenceAsync(token).ConfigureAwait(false);
   await dispatcher.AcknowledgeNativeClockAsync(resources.Clock.Identity,resources.Clock.GetUtcNow(),token).ConfigureAwait(false);
   resources.Native.StopAdmission();
   using(var file=new FileStream(settings.EvidencePath,FileMode.CreateNew,FileAccess.Write,FileShare.Read)){
    using var bounded=new EvidenceStream(file,settings.MaximumEvidenceBytes);
    JsonSerializer.Serialize(bounded,new{Schema="Backtesting.ActualOriginalSourceJoin.v1",RunId,SourceEpoch,OriginalSourceSha256=resources.OriginalSourceSha256,
     OriginalTapeFrames=frames.Length,AdmittedSourceFrames=nextFrame,TimerFrames=timerFrames,LastManagedFrame=frameSequence,
     ActualNativeAcknowledgements=resources.Native.Acknowledged,FinancialRetired=true,SourceDrained=true,QuotesSynthesized=false,StrategyReplay=false});
    file.Flush(true);
   }
   currentFrame=null;evidence=settings.EvidencePath;drained=true;
  }catch(Exception error){Failed(error);throw;}finally{Volatile.Write(ref operation,0);}
 }
 sealed class EvidenceStream(Stream output,long maximum):Stream
 {
  long count;public override void Write(byte[] b,int o,int c)=>Write(b.AsSpan(o,c));
  public override void Write(ReadOnlySpan<byte> b){if(b.Length>maximum-count)throw new InvalidDataException("BACKTEST.SOURCE.EVIDENCE_BYTE_LIMIT");output.Write(b);count+=b.Length;}
  public override bool CanRead=>false;public override bool CanSeek=>false;public override bool CanWrite=>true;public override long Length=>count;
  public override long Position{get=>count;set=>throw new NotSupportedException();}public override void Flush()=>output.Flush();
  public override int Read(byte[] b,int o,int c)=>throw new NotSupportedException();public override long Seek(long o,SeekOrigin s)=>throw new NotSupportedException();public override void SetLength(long v)=>throw new NotSupportedException();
 }
}
