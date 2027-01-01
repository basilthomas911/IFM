using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
[assembly:CollectionBehavior(DisableTestParallelization=true)]
namespace TomasAI.IFM.Application.Backtesting.RunHostV2.UnitTests;
public sealed class EpochCoordinatorTests
{
 static readonly DateTimeOffset Start=new(2026,11,4,14,25,0,TimeSpan.Zero);
 [Fact] public async Task RealCoordinatorEofPreservesLastAdmittedCutInsteadOfExclusiveEnd()
 {
  var id=new ReplayGeneration(Guid.NewGuid(),1);var clock=new ReplayTimeProvider(Start,id);var barrier=new ReplayCausalBarrier(id);
  var protocol=new Probe(id);using var scope=WorkerEpochProtocolScope.Install(protocol);var dispatcher=new Dispatcher();
  var result=await new ReplayCoordinator<string>(id,clock,barrier,dispatcher,TimeSpan.FromSeconds(2)).RunAsync(Rows(1,2),Start.AddHours(1),CancellationToken.None);
  Assert.Equal(Start.AddSeconds(2),result.EndedAtUtc);Assert.Equal(2,result.InputFrames);Assert.Equal(0,barrier.OutstandingCount);
  Assert.Equal(2,protocol.LastCut!.LastSourceOrdinal);Assert.Equal(2ul,protocol.LastCut.NativeAcknowledgedSequence);Assert.Equal("es",protocol.LastCut.LastSourceId);
  Assert.Equal(2,protocol.LastCut.Sources.Single().Ordinal);Assert.False(protocol.InFrame);
 }
 [Fact] public async Task StopDuringAdmittedFrameWaitsRealChildAndNeverAdvancesNextInput()
 {
  var id=new ReplayGeneration(Guid.NewGuid(),1);var clock=new ReplayTimeProvider(Start,id);var barrier=new ReplayCausalBarrier(id);var protocol=new Probe(id);
  using var scope=WorkerEpochProtocolScope.Install(protocol);var child=new TaskCompletionSource<ReplayCausalBarrier.Work>(TaskCreationOptions.RunContinuationsAsynchronously);
  var dispatcher=new Dispatcher{Action=frame=>child.TrySetResult(frame.RegisterChild(id))};
  var run=new ReplayCoordinator<string>(id,clock,barrier,dispatcher,TimeSpan.FromSeconds(2)).RunAsync(Rows(1,2),Start.AddHours(1),CancellationToken.None);
  var admitted=await child.Task;protocol.Close();Assert.True(protocol.InFrame);Assert.Equal(Start,protocol.LastCut!.BusinessUtc);Assert.False(run.IsCompleted);
  admitted.CompleteAfterDurableEffectsRegistered();var result=await run;Assert.True(result.Stopped);Assert.Equal(1,result.InputFrames);
  Assert.Equal(Start.AddSeconds(1),result.EndedAtUtc);Assert.Equal(1,protocol.LastCut!.LastSourceOrdinal);Assert.False(protocol.InFrame);
 }
 [Fact] public async Task EpochFenceRejectsBeforeAnyClockOrNativeFrameAdmission()
 {
  var id=new ReplayGeneration(Guid.NewGuid(),1);var clock=new ReplayTimeProvider(Start,id);var protocol=new Probe(id){RejectAdmission=true};
  using var scope=WorkerEpochProtocolScope.Install(protocol);var dispatcher=new Dispatcher();
  await Assert.ThrowsAsync<InvalidDataException>(()=>new ReplayCoordinator<string>(id,clock,new(id),dispatcher,TimeSpan.FromSeconds(2)).RunAsync(Rows(1),Start.AddHours(1),CancellationToken.None));
  Assert.Equal(Start,clock.GetUtcNow());Assert.Equal(0ul,dispatcher.LastAcknowledgedSequence);Assert.False(protocol.InFrame);
 }
 static async IAsyncEnumerable<ReplayScheduledInput<string>> Rows(params int[] seconds)
 {foreach(var second in seconds){var at=(Start.AddSeconds(second).UtcTicks-DateTimeOffset.UnixEpoch.UtcTicks)*100;yield return new(at,at-2,at-1,"es",second,ReplayInputPriority.MarketData,"original");await Task.CompletedTask;}}
 sealed class Dispatcher:IReplayFrameDispatcher<string>,IReplayNativeWatermark
 {public Action<ReplayCausalBarrier.Work>? Action;public ulong LastAcknowledgedSequence{get;private set;}
 public ValueTask AcknowledgeNativeClockAsync(ReplayGeneration generation,DateTimeOffset instant,CancellationToken token)=>ValueTask.CompletedTask;
 public ValueTask DispatchInputAsync(ReplayScheduledInput<string> input,ReplayCausalBarrier.Work frame,CancellationToken token){LastAcknowledgedSequence++;Action?.Invoke(frame);return ValueTask.CompletedTask;}
 public ValueTask DispatchDueTimersAsync(ReplayTimeProvider clock,ReplayCausalBarrier.Work frame,CancellationToken token){clock.DispatchDueTimers();return ValueTask.CompletedTask;}}
 sealed class Probe(ReplayGeneration id):IWorkerEpochProtocol
 {readonly CancellationTokenSource stop=new();public bool RejectAdmission,InFrame;public Guid RunId=>id.RunId;public long Generation=>id.Generation;
 public bool AdmissionClosed=>stop.IsCancellationRequested;public bool BusinessAdmissionEstablished=>true;public CancellationToken StopAdmission=>stop.Token;public CancellationToken StartupCancellation=>default;
 public WorkerV2FinalCut? LastCut{get;private set;}public void Close()=>stop.Cancel();public void BeginAdmittedFrame()=>InFrame=true;
 public void ObserveQuiescentBoundary(WorkerV2FinalCut cut){LastCut=cut;InFrame=false;}
 public ValueTask RequireAsync(WorkerEpochEffect effect,CancellationToken cancellation){if(effect==WorkerEpochEffect.AdmitFrame&&RejectAdmission)throw new InvalidDataException("STALE_EPOCH");return ValueTask.CompletedTask;}}
}
