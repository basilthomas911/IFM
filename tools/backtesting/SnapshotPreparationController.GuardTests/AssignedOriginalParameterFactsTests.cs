using System.Security.Cryptography;
using System.Text.Json;
using Ifm.SnapshotPreparationController;
using TomasAI.IFM.Application.EventSourcing;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Shared.EventSourcing;
public sealed class AssignedOriginalParameterFactsTests
{
 static string Repo(){var p=new DirectoryInfo(AppContext.BaseDirectory);while(p!=null){if(Directory.Exists(Path.Combine(p.FullName,".artifacts/sp11c/prepe20-retained-readonly-inspection-v1")))return p.FullName;p=p.Parent;}throw new Exception("Repo");}
 [Fact]public void Three_genuine_committed_parameter_fact_conventions_require_their_exact_owning_tuple()
 {
  var bytes=File.ReadAllBytes(Path.Combine(Repo(),".artifacts/sp11c/prepe20-retained-readonly-inspection-v1/original-parameter-facts-v1.json"));Assert.Equal("ea46369b57d1cb9758931a062442b2df32b75dd8648556ed856b8e0f5acfdfd8",Convert.ToHexStringLower(SHA256.HashData(bytes)));using var d=JsonDocument.Parse(bytes);var rows=d.RootElement.GetProperty("Rows");Assert.Equal(3,rows.GetArrayLength());foreach(var row in rows.EnumerateArray()){
   var v=row.GetProperty("EventVersion").GetInt64();var r=row.GetProperty("StreamVersion").GetInt64();var type=row.GetProperty("EventType").GetString()!;var stream=row.GetProperty("EventStream").GetString()!;var raw=Convert.FromBase64String(row.GetProperty("EncodedBase64").GetString()!);IEvent fact=type.Contains("ParameterAssignmentCreatedEvent",StringComparison.Ordinal)?Decode<ParameterAssignmentCreatedEvent>(v,raw):type.Contains("ParameterVersionPublishedEvent",StringComparison.Ordinal)?Decode<ParameterSetVersionPublishedEvent>(v,raw):Decode<ParameterSetCreatedEvent>(v,raw);Assert.Equal(Guid.Empty,fact.Id);Assert.Equal(v,fact.EventId);Assert.True(PreparationMetadataPolicy.IsAllowedEvent(v,r,type,raw,stream));Assert.False(PreparationMetadataPolicy.IsAllowedEvent(v,r,type,raw,stream+"foreign"));Assert.False(PreparationMetadataPolicy.IsAllowedEvent(v,r,type[..type.IndexOf(',')]+", Foreign.Assembly, Version=1.0.0.0, Culture=neutral, PublicKeyToken=null",raw,stream));
  }
 }
 [Fact]public void All_ten_actual_names_map_exact_short_wire_name_and_owning_DTO_only(){var b=File.ReadAllBytes(Path.Combine(Repo(),".artifacts/sp11c/prepe20-retained-readonly-inspection-v1/metadata-rows-readonly-v1.json"));Assert.Equal("6e6bb9ab4e4cc7d9685770c74a489094228c38233064503ef8e833c622e082a2",Convert.ToHexStringLower(SHA256.HashData(b)));using var d=JsonDocument.Parse(b);foreach(var row in d.RootElement.GetProperty("Tables").GetProperty("EventNames").EnumerateArray())Assert.True(PreparationMetadataPolicy.IsMetadataRow("public.event_name_id",row,Guid.NewGuid(),1));}
 static IEvent Decode<T>(long v,byte[] b)where T:class,IEvent=>EventLogMessagePackCodec.Shared.DeserializeBounded<T>(v,b,4194304,8388608,64,_=>{});
}

