using MessagePack;
using NSubstitute;
using Ifm.SnapshotNativeJournalProducer;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Commands;
namespace NativeJournalProducerTests;
public sealed partial class ProducerTests
{
 [Fact]public async Task Exact_already_frozen_command_bytes_survive_consumer_and_decode_without_reconstruction()
 {
  var f=new Fixture();using var frame=f.Clock.EnterReplayFrame(f.Run,f.Clock.WorkerGenerationId,Guid.NewGuid());byte[]? received=null;
  f.Consumer.ConsumeAsync(Arg.Any<IReadOnlyList<GenerateFuturesItiSignalCommand>>(),Arg.Any<CancellationToken>()).Returns(c=>{received=MessagePackSerializer.Serialize(c.Arg<IReadOnlyList<GenerateFuturesItiSignalCommand>>()[0]);return ValueTask.CompletedTask;});
  await f.Producer.ConsumeOriginalPublicationAsync(f.Source,default);var receipt=Assert.Single(f.Producer.Receipts);var material=Assert.IsType<NativeOriginalCommandMaterial>(receipt.OriginalCommand);var actual=Convert.FromBase64String(material.Base64);
  Assert.Equal(received,actual);Assert.Equal(actual.Length,material.Bytes);Assert.Equal(receipt.FrozenCommandSha256,material.Sha256);Assert.Equal("IFM.SP16.OriginalFrozenSourceCommand.v1",material.Schema);Assert.Equal("GenerateFuturesItiSignalCommand.MessagePack.Standard.v1",material.Encoding);
  var command=MessagePackSerializer.Deserialize<GenerateFuturesItiSignalCommand>(actual);Assert.Equal(receipt.OriginalCommandId,command.CommandId);Assert.Equal(receipt.NativeTradeOrdinal,command.SourceCursor!.Ordinal);Assert.Equal(receipt.OriginalEventNs,command.MorningObservation!.EventTimestampNanoseconds);Assert.Equal(actual,MessagePackSerializer.Serialize(command));
 }
 [Fact]public void Original_receipt_constructor_ABI_remains_eight_parameters(){Assert.Single(typeof(NativeOriginalCommandReceipt).GetConstructors(),c=>c.GetParameters().Length==8);}
 [Fact]public void Command_byte_cap_and_aggregate_cap_accept_exact_boundary_and_reject_one_extra_byte()
 {
  var bytes=new byte[NativeOriginalCommandRetention.MaximumCommandBytes];var material=NativeOriginalCommandRetention.Prepare(bytes,NativeOriginalCommandRetention.MaximumAggregateBytes-bytes.Length);Assert.Equal(bytes.Length,material.Bytes);
  Assert.Throws<InvalidDataException>(()=>NativeOriginalCommandRetention.Prepare(new byte[bytes.Length+1],0));Assert.Throws<InvalidDataException>(()=>NativeOriginalCommandRetention.Prepare(bytes,NativeOriginalCommandRetention.MaximumAggregateBytes-bytes.Length+1));Assert.Throws<InvalidDataException>(()=>NativeOriginalCommandRetention.Prepare([],0));
 }
 [Fact]public void Material_owns_original_bytes_instead_of_aliasing_a_mutable_buffer(){var bytes=new byte[]{1,2,3};var material=NativeOriginalCommandRetention.Prepare(bytes,0);bytes[0]=9;Assert.Equal(new byte[]{1,2,3},Convert.FromBase64String(material.Base64));}
}

