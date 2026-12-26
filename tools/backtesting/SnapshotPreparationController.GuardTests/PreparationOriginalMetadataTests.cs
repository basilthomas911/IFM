using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using Ifm.SnapshotPreparationController;
using TomasAI.IFM.Application.EventSourcing;
using TomasAI.IFM.Shared.EventSourcing;
using TomasAI.IFM.Shared.EventModelActor;
public sealed class PreparationOriginalMetadataTests
{
 static readonly string Source=Path.Combine(AppContext.BaseDirectory,"Fixtures/original-seven-metadata-sources-v1.json");
 [Fact]public void Seven_actual_committed_metadata_sources_use_their_own_typed_association()
 {
  var bytes=File.ReadAllBytes(Source);Assert.Equal("ad157b3cc941104cf49b6aba35b76d38a95cd323b361718a093a220bd0a190d3",Convert.ToHexStringLower(SHA256.HashData(bytes)));
  using var doc=JsonDocument.Parse(bytes);var rows=doc.RootElement.GetProperty("Rows");Assert.Equal(7,rows.GetArrayLength());
  foreach(var row in rows.EnumerateArray())
  {
   var version=row.GetProperty("EventVersion").GetInt64();var revision=row.GetProperty("StreamVersion").GetInt64();var name=row.GetProperty("EventType").GetString()!;var stream=row.GetProperty("EventStream").GetString()!;var encoded=Convert.FromBase64String(row.GetProperty("EncodedBase64").GetString()!);
   Assert.True(PreparationMetadataPolicy.IsAllowedEvent(version,revision,name,encoded,stream),name);
   Assert.False(PreparationMetadataPolicy.IsAllowedEvent(version,revision,name,encoded,stream+"foreign"));
   var method=typeof(PreparationOriginalMetadataTests).GetMethod(nameof(Corrupt),BindingFlags.Static|BindingFlags.NonPublic)!.MakeGenericMethod(Type.GetType(name,true)!);
   method.Invoke(null,[version,revision,name,encoded,stream]);
  }
 }
 static void Corrupt<T>(long version,long revision,string name,byte[] encoded,string stream) where T:class,IEvent
 {
  var e=EventLogMessagePackCodec.Shared.DeserializeBounded<T>(version,encoded,4194304,8388608,64,_=>{});
  var original=e.Subject;typeof(T).GetProperty(nameof(IEvent.Subject))!.SetValue(e,original with{EntityId=original.EntityId+"foreign"});
  Assert.False(PreparationMetadataPolicy.IsAllowedEvent(version,revision,name,EventLogMessagePackCodec.Shared.Serialize(e),stream));
  typeof(T).GetProperty(nameof(IEvent.Subject))!.SetValue(e,original);
  typeof(T).GetProperty(nameof(IEvent.AggregateId))!.SetValue(e,"foreign");
  Assert.False(PreparationMetadataPolicy.IsAllowedEvent(version,revision,name,EventLogMessagePackCodec.Shared.Serialize(e),stream));
 }
}
