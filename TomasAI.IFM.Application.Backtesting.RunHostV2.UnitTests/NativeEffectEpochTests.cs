using NSubstitute;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
using TomasAI.IFM.Application.MarketData.Rust.Replay;
namespace TomasAI.IFM.Application.Backtesting.RunHostV2.UnitTests;
public sealed class NativeEffectEpochTests
{
 [Fact]public async Task ActualDispatcherRechecksEpochAfterAwaitBeforeTouchingNativeClock()
 {
  var id=new ReplayGeneration(Guid.NewGuid(),1);var clock=new ReplayTimeProvider(DateTimeOffset.UnixEpoch,id);var barrier=new ReplayCausalBarrier(id);var root=barrier.BeginFrame(id,1);var child=root.RegisterChild(id);root.CompleteAfterDurableEffectsRegistered();
  var protocol=new Guard(id);using var binding=WorkerEpochProtocolScope.Install(protocol);var native=Substitute.For<IReplayMarketEpoch>();native.Generation.Returns(clock.WorkerGenerationId);
  var sink=Substitute.For<IReplayPublicationSink>();var dispatcher=new NativeReplayFrameDispatcher(clock,barrier,native,sink,new Dictionary<string,uint>{{"es",1}},(_,_,_)=>ValueTask.CompletedTask);
  var acknowledgment=dispatcher.AcknowledgeNativeClockAsync(id,clock.GetUtcNow(),CancellationToken.None).AsTask();Assert.False(acknowledgment.IsCompleted);protocol.Fenced=true;child.CompleteAfterDurableEffectsRegistered();
  await Assert.ThrowsAsync<InvalidDataException>(()=>acknowledgment);native.DidNotReceive().AdvanceClock(Arg.Any<DateTimeOffset>());Assert.True(protocol.Calls>=2);
 }
 sealed class Guard(ReplayGeneration identity):IWorkerEpochProtocol
 {public bool Fenced;public int Calls;public Guid RunId=>identity.RunId;public long Generation=>identity.Generation;public bool AdmissionClosed=>false;public bool BusinessAdmissionEstablished=>true;public CancellationToken StopAdmission=>default;public CancellationToken StartupCancellation=>default;public WorkerV2FinalCut? LastCut=>null;public void BeginAdmittedFrame(){}public void ObserveQuiescentBoundary(WorkerV2FinalCut cut){}public ValueTask RequireAsync(WorkerEpochEffect effect,CancellationToken token){Calls++;if(Fenced)throw new InvalidDataException("STALE_EPOCH");return ValueTask.CompletedTask;}}
}
