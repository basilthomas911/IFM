using System.Text.Json;
using System.Text.Json.Nodes;
using System.Security.Cryptography;
using Ifm.NativeJournalCommandDecode;
using TomasAI.IFM.Shared.Identity;
using MessagePack;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Commands;
namespace CommandDecodeTests;
public sealed class DecoderTests
{
 static JsonObject Receipt()
 {
  var id=Guid.NewGuid();var epoch=Guid.NewGuid();var publication=Guid.NewGuid();var at=new DateTime(2026,11,4,14,33,0,DateTimeKind.Utc);const long ns=1793802780000000000;
  var command=new GenerateFuturesItiSignalCommand("ES20261218",new(2026,11,4),TimeFrameType.Daily,at,6002.25,0) with{CommandId=id,InputsFrozen=true,RequireDailyAtr=true,SourceCursor=new("GLBX.MDP3",1,10252,epoch,1407,1407,at,at),MorningObservation=new(){SourceId=publication,EventTimestampNanoseconds=ns,Size=1,ContractVerified=true,TradeUsable=true}};
  var raw=MessagePackSerializer.Serialize(command);var sha=Convert.ToHexStringLower(SHA256.HashData(raw));
  return JsonSerializer.SerializeToNode(new{OriginalPublicationId=publication,OriginalCommandId=id,NativeTradeEpoch=epoch,NativeTradeOrdinal=1407,OriginalEventNs=ns,FrozenCommandSha256=sha,OriginalCommand=new{Schema="IFM.SP16.OriginalFrozenSourceCommand.v1",Encoding="GenerateFuturesItiSignalCommand.MessagePack.Standard.v1",Bytes=raw.Length,Sha256=sha,Base64=Convert.ToBase64String(raw)}})!.AsObject();
 }
 [Fact]public void Genuine_typed_bytes_roundtrip_and_preserve_exact_native_identity_and_absence()
 {
  var r=Receipt();var decoded=JsonSerializer.SerializeToElement(CommandDecoder.Decode(JsonSerializer.SerializeToElement(r)));
  Assert.Equal("6002.25",decoded.GetProperty("FuturesPrice").GetString());Assert.Equal(1407,decoded.GetProperty("SourceCursor").GetProperty("Ordinal").GetInt64());Assert.False(decoded.GetProperty("DailyAtrPresent").GetBoolean());Assert.Equal(JsonValueKind.Null,decoded.GetProperty("Observation").GetProperty("Ema20").ValueKind);
 }
 [Theory][InlineData("OriginalCommandId")][InlineData("NativeTradeEpoch")][InlineData("NativeTradeOrdinal")][InlineData("OriginalEventNs")][InlineData("OriginalPublicationId")][InlineData("FrozenCommandSha256")]
 public void Altered_receipt_cannot_relabel_original_frozen_command(string key)
 {
  var r=Receipt();r[key]=key.Contains("Ordinal")||key.Contains("EventNs")?JsonValue.Create(1L):JsonValue.Create(key.Contains("Sha256")?new string('a',64):Guid.NewGuid().ToString());
  Assert.Throws<InvalidDataException>(()=>CommandDecoder.Decode(JsonSerializer.SerializeToElement(r)));
 }
 [Theory][InlineData("Schema")][InlineData("Encoding")][InlineData("Sha256")][InlineData("Bytes")][InlineData("Base64")]
 public void Missing_or_modified_intermediate_bytes_fail_closed(string key)
 {
  var r=Receipt();var m=r["OriginalCommand"]!.AsObject();m[key]=key=="Bytes"?JsonValue.Create(1048577):JsonValue.Create("invalid");
  Assert.ThrowsAny<Exception>(()=>CommandDecoder.Decode(JsonSerializer.SerializeToElement(r)));
 }
 [Fact]public void Unknown_or_trailing_command_fields_cannot_roundtrip_as_original()
 {
  Assert.ThrowsAny<Exception>(()=>CommandDecoder.Validate(new byte[]{0xdc,0,24}));
  var raw=Convert.FromBase64String(Receipt()["OriginalCommand"]!["Base64"]!.GetValue<string>());Assert.Throws<InvalidDataException>(()=>CommandDecoder.Validate(raw.Concat(new byte[]{0xc0}).ToArray()));
 }
}
