using Ifm.SnapshotNativeJournalRoot;
using MessagePack;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.TickAggregation;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.FuturesMarketPrice.Events;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.TickAggregation.Events;
using TomasAI.IFM.Framework.MarketData.TickAggregation;
namespace NativeJournalRootTests;
public sealed class MaterialTests
{
 [Fact]public async Task Original_normal_event_has_exact_typed_bytes_and_owned_frame_origin()
 {
  var run=Guid.NewGuid();var clock=new ReplayTimeProvider(new(2026,11,4,14,30,0,TimeSpan.Zero),new(run,1),64);var p=new NativeJournalMaterialPublisher(clock,2,1048576);await p.StartAsync();using var frame=clock.EnterReplayFrame(run,clock.WorkerGenerationId,Guid.NewGuid());var e=new FuturesMarketPriceUpdatedRealtimeEvent{Id=Guid.NewGuid(),EntityId=new("ES20261218",new(2026,11,4),AssetTypeId.Futures),Price=new("ES20261218",1,10252,AssetTypeId.Futures,new(2026,11,4),null,null)};
  await p.PublishAsync(e);var receipt=Assert.Single(p.OriginalMaterials);Assert.Equal(MessagePackSerializer.Serialize(e),Convert.FromBase64String(receipt.OriginalMessagePackBase64));Assert.Equal(run,receipt.Origin.RunId);Assert.Equal(clock.ReplayFrameId,receipt.Origin.ReplayFrameId);Assert.Equal(receipt.OriginalBytes,p.OriginalBytes);
 }
 [Fact]public async Task Actual_transient_live_struct_is_retained_with_explicit_codec_instead_of_dropped()
 {
  var run=Guid.NewGuid();var clock=new ReplayTimeProvider(new(2026,11,4,14,30,0,TimeSpan.Zero),new(run,1),64);var p=new NativeJournalMaterialPublisher(clock,2,1048576);await p.StartAsync();using var frame=clock.EnterReplayFrame(run,clock.WorkerGenerationId,Guid.NewGuid());var e=new LiveTickTradeServiceEvent(Guid.NewGuid(),"ES20261218",new(2026,11,4),AssetTypeId.Futures,"GLBX.MDP3",new(2026,11,4),1,10252,new(1467,1000000037,1000000099,0,6000250000000,6000.25m,2,(byte)'T',(byte)'B',0));
  await p.PublishAsync(e);var receipt=Assert.Single(p.OriginalMaterials);Assert.Equal("TypedMessagePack.ContractlessStandard.v1",receipt.Encoding);var decoded=MessagePackSerializer.Deserialize<LiveTickTradeServiceEvent>(Convert.FromBase64String(receipt.OriginalMessagePackBase64),MessagePackSerializerOptions.Standard.WithResolver(MessagePack.Resolvers.ContractlessStandardResolver.Instance));Assert.Equal(e,decoded);
 }
 [Fact]public async Task Oversized_source_text_cannot_allocate_an_unbounded_encoded_material_or_append_a_receipt()
 {
  var run=Guid.NewGuid();var clock=new ReplayTimeProvider(new(2026,11,4,14,30,0,TimeSpan.Zero),new(run,1),64);var p=new NativeJournalMaterialPublisher(clock,2,1048576);await p.StartAsync();using var frame=clock.EnterReplayFrame(run,clock.WorkerGenerationId,Guid.NewGuid());var e=new FuturesMarketPriceUpdatedRealtimeEvent{Id=Guid.NewGuid(),SourceDataset=new string('x',2097152)};
  var failure=await Assert.ThrowsAsync<InvalidDataException>(async()=>await p.PublishAsync(e));Assert.Contains("MATERIAL_SOURCE_HEADER_BOUND",failure.ToString());Assert.Empty(p.OriginalMaterials);Assert.Equal(0,p.OriginalBytes);
 }
 [Fact]public async Task Missing_frame_or_exhausted_material_capacity_never_returns_false_success()
 {
  var run=Guid.NewGuid();var clock=new ReplayTimeProvider(new(2026,11,4,14,30,0,TimeSpan.Zero),new(run,1),64);var p=new NativeJournalMaterialPublisher(clock,1,1048576);await p.StartAsync();var e=new FuturesMarketPriceUpdatedRealtimeEvent{Id=Guid.NewGuid()};await Assert.ThrowsAsync<InvalidOperationException>(async()=>await p.PublishAsync(e));Assert.Empty(p.OriginalMaterials);
  using var frame=clock.EnterReplayFrame(run,clock.WorkerGenerationId,Guid.NewGuid());await p.PublishAsync(e);await Assert.ThrowsAsync<InvalidDataException>(async()=>await p.PublishAsync(e));Assert.Single(p.OriginalMaterials);
 }
}


