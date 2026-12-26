using Ifm.SnapshotNormalQualification;
using TomasAI.IFM.Application.Backtesting.CaseSupervision;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Framework.Messaging.NatsJetStream;
using TomasAI.IFM.Framework.Messaging.NatsJetStream.Contracts;
using TomasAI.IFM.Shared.EventModelActor;
namespace Ifm.SnapshotNativeNormalRootTests;
public sealed class SourceTransportClockTests
{
 const long MiB=1048576;
 static SupervisionProfile Profile()=>new(new('a',64),"Source.Transport.Component",600,60,100,300,120,180,30,15,10000,64*MiB,64,4096*MiB,64,10240*MiB,5120*MiB,2048*MiB,1024*MiB,500,4*MiB,100,new(1,1,100,1000,1,1,100,100,100,100),10000,10000);
 [Fact]public async Task Real_transport_binding_captures_logical_frame_and_tracks_work_without_replacing_physical_supervision()
 {
  var id=new ReplayGeneration(Guid.NewGuid(),1);var clock=new ReplayTimeProvider(new(2026,11,4,14,30,0,TimeSpan.Zero),id,64);var barrier=new ReplayCausalBarrier(id,64);var causal=new ReplayCausalWorkRegistry(clock,barrier);
  await using var connection=new NatsConnectionManager();var options=new NormalSourceNatsOptions("nats://127.0.0.1:14222",connection,TimeProvider.System,clock,causal,new(1,4,4,4,4,4),Profile(),"owned-source-component");
  Assert.Same(clock,((INatsRuntimeBinding)options).BusinessClock);Assert.Same(causal,((INatsRuntimeBinding)options).ReplayWork);Assert.Same(TimeProvider.System,options.PhysicalClock);
  var frame=barrier.BeginFrame(id,1);
  using(clock.EnterReplayFrame(id.RunId,clock.WorkerGenerationId,frame.FrameId))
  {var origin=MessageOrigins.ForPublication(new object(),options.BusinessClock);Assert.Equal(frame.FrameId,origin!.ReplayFrameId);Assert.Equal(id.RunId,origin.RunId);Assert.Equal(clock.WorkerGenerationId,origin.Generation);}
  Assert.Equal(CoreNatsTrafficClass.RequiredNonDurable,options.FireAndForgetTraffic[ActorType.Realtime]);frame.CompleteAfterDurableEffectsRegistered();
 }
 [Fact]public async Task Audit_only_physical_message_clock_and_foreign_replay_tracker_are_rejected_before_any_connection()
 {
  var id=new ReplayGeneration(Guid.NewGuid(),1);var clock=new ReplayTimeProvider(new(2026,11,4,14,30,0,TimeSpan.Zero),id,64);var barrier=new ReplayCausalBarrier(id,64);var causal=new ReplayCausalWorkRegistry(clock,barrier);
  await using var connection=new NatsConnectionManager();
  Assert.Throws<InvalidDataException>(()=>new NormalSourceNatsOptions("nats://127.0.0.1:14222",connection,TimeProvider.System,TimeProvider.System,causal,new(1,4,4,4,4,4),Profile(),"owned-source-component"));
  Assert.Throws<InvalidDataException>(()=>new NormalSourceNatsOptions("nats://127.0.0.1:14222",connection,clock,clock,causal,new(1,4,4,4,4,4),Profile(),"owned-source-component"));
 }
}
