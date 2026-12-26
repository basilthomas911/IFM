using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.Time;

public sealed partial class NativeFactsTests
{
 sealed class FrameClock:TimeProvider,IMessageFrameClockIdentity
 {
  public Guid? RunId{get;}=Guid.NewGuid();public Guid? Generation{get;}=Guid.NewGuid();
  public Guid? ReplayFrameId{get;}=Guid.NewGuid();public string ClockDomainId=>"ControlledNativeFrame";
  public override DateTimeOffset GetUtcNow()=>new(At);
  public IDisposable EnterReplayFrame(Guid runId,Guid generation,Guid frameId)=>throw new NotSupportedException();
 }
 [Theory][InlineData("matching")][InlineData("run")][InlineData("generation")][InlineData("frame")][InlineData("clock")][InlineData("time")]
 public void Fact_journal_requires_original_source_to_match_current_owned_clock_frame(string change)
 {
  var clock=new FrameClock();var source=Source();
  var origin=new MessageOrigin(change=="time"?clock.GetUtcNow().AddTicks(-1):clock.GetUtcNow(),change=="clock"?"ForeignClock":clock.ClockDomainId,
   change=="run"?Guid.NewGuid():clock.RunId,change=="generation"?Guid.NewGuid():clock.Generation,Guid.NewGuid(),change=="frame"?Guid.NewGuid():clock.ReplayFrameId,source.CommandId);
  MessageOrigins.Restore(source,origin);
  if(change=="matching")Assert.Same(origin,EsDailyFactsOnlyOrigin.Require(clock,[source]));
  else Assert.Throws<InvalidDataException>(()=>EsDailyFactsOnlyOrigin.Require(clock,[source]));
 }
 [Fact] public void Missing_origin_or_physical_clock_cannot_enter_fact_journal()
 {
  Assert.Throws<InvalidDataException>(()=>EsDailyFactsOnlyOrigin.Require(new FrameClock(),[Source()]));
  Assert.Throws<InvalidDataException>(()=>EsDailyFactsOnlyOrigin.Require(TimeProvider.System,[Source()]));
 }
}
