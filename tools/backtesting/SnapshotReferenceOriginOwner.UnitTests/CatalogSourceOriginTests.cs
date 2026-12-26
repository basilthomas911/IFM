using System.Security.Cryptography;
using System.Text.Json;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.EventSourcing;
using TomasAI.IFM.Domain.Reference.StrategyCatalog;
using TomasAI.IFM.Domain.Reference.Shared.StrategyCatalog;
using TomasAI.IFM.Shared.EventModelActor;
public sealed class CatalogSourceOriginTests
{
 static StrategyCatalogSourceEvent Original()
 {
  var bytes=File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,"Fixtures/originals.json"));Assert.Equal("ad157b3cc941104cf49b6aba35b76d38a95cd323b361718a093a220bd0a190d3",Convert.ToHexStringLower(SHA256.HashData(bytes)));using var doc=JsonDocument.Parse(bytes);var row=doc.RootElement.GetProperty("Rows").EnumerateArray().Single(r=>r.GetProperty("EventType").GetString()!.StartsWith(typeof(StrategyCatalogSourceEvent).FullName+","));
  return EventLogMessagePackCodec.Shared.DeserializeBounded<StrategyCatalogSourceEvent>(row.GetProperty("EventVersion").GetInt64(),Convert.FromBase64String(row.GetProperty("EncodedBase64").GetString()!),4194304,8388608,64,_=>{});
 }
 static StrategyCatalogSourceEvent Create(StrategyCatalogSourceEvent old,TimeProvider clock)=>StrategyCatalogService.CreateSourceFact(StrategyCatalogJson.Read<CatalogCommandRequest>(old.RequestJson),old.Principal,old.EntityId,new(2,old.RequestJson,old.BeforeVersion,old.AfterVersion!),clock);
 [Fact]public void Actual_source_factory_uses_existing_frame_and_preserves_exact_wire_content()
 {
  var old=Original();var clock=new ReplayTimeProvider(new DateTimeOffset(old.ReceivedOn),new(Guid.NewGuid(),1),64);var barrier=new ReplayCausalBarrier(clock.Identity,64);var registry=new ReplayCausalWorkRegistry(clock,barrier,64,4);registry.RequireFrames();var root=barrier.BeginFrame(clock.Identity,1);
  using(registry.EnterRoot(root))
  {
   var fresh=Create(old,clock);var origin=MessageOrigins.Get(fresh);Assert.NotNull(origin);Assert.Equal(root.FrameId,origin.ReplayFrameId);Assert.Equal(clock.WorkerGenerationId,origin.Generation);Assert.Equal(clock.Identity.RunId,origin.RunId);
   Assert.Equal(EventLogMessagePackCodec.Shared.Serialize(old),EventLogMessagePackCodec.Shared.Serialize(fresh with{EventId=old.EventId}));
   var effect=registry.PrepareEffect(origin,"controlled-catalog-projection",new('a',64));Assert.NotNull(effect);effect.ConfirmRolledBack();root.CompleteAfterDurableEffectsRegistered();Assert.Equal(0,barrier.OutstandingCount);
  }
 }
 [Fact]public void Old_decoded_source_reproduces_actual_missing_origin_rejection()
 {
  var old=Original();var clock=new ReplayTimeProvider(new(old.ReceivedOn),new(Guid.NewGuid(),1),64);var barrier=new ReplayCausalBarrier(clock.Identity,64);var registry=new ReplayCausalWorkRegistry(clock,barrier,64,4);registry.RequireFrames();var root=barrier.BeginFrame(clock.Identity,1);using(registry.EnterRoot(root)){Assert.Null(MessageOrigins.Get(old));var error=Assert.Throws<InvalidDataException>(()=>registry.PrepareEffect(MessageOrigins.Get(old),"controlled",new('a',64)));Assert.Equal("REPLAY.MESSAGE_ORIGIN_FRAME_MISSING",error.Message);root.CompleteAfterDurableEffectsRegistered();}
 }
 [Fact]public void Missing_frame_cannot_borrow_the_trackers_existing_root()
 {
  var old=Original();var clock=new ReplayTimeProvider(new(old.ReceivedOn),new(Guid.NewGuid(),1),64);var foreign=new ReplayTimeProvider(new(old.ReceivedOn),new(Guid.NewGuid(),1),64);var barrier=new ReplayCausalBarrier(clock.Identity,64);var registry=new ReplayCausalWorkRegistry(clock,barrier,64,4);registry.RequireFrames();var root=barrier.BeginFrame(clock.Identity,1);using(registry.EnterRoot(root)){var fresh=Create(old,foreign);Assert.Null(MessageOrigins.Get(fresh)!.ReplayFrameId);Assert.Throws<InvalidDataException>(()=>registry.PrepareEffect(MessageOrigins.Get(fresh),"controlled",new('a',64)));root.CompleteAfterDurableEffectsRegistered();}
 }
 [Fact]public void Normal_physical_source_retains_nonreplay_origin_and_original_timestamp()
 {var old=Original();var fresh=Create(old,new FixedClock(new(old.ReceivedOn)));Assert.Null(MessageOrigins.Get(fresh)!.ReplayFrameId);Assert.Null(MessageOrigins.Get(fresh)!.RunId);Assert.Equal(old.ReceivedOn,fresh.ReceivedOn);}
 sealed class FixedClock(DateTimeOffset utc):TimeProvider{public override DateTimeOffset GetUtcNow()=>utc;}
}
