using System.Security.Cryptography;
using System.Text.Json;
using Ifm.SnapshotPreparationController;
using TomasAI.IFM.Application.EventSourcing;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
public sealed class ParameterCreatedOriginalTests
{
 [Fact]public void Genuine_committed_parameter_fact_uses_exact_owning_empty_ID_convention_only()
 {
  var root=new DirectoryInfo(AppContext.BaseDirectory);while(root!=null&&!Directory.Exists(Path.Combine(root.FullName,".artifacts/sp11c/prepb497-retained-readonly-inspection-v1")))root=root.Parent;Assert.NotNull(root);
  var p=Path.Combine(root.FullName,".artifacts/sp11c/prepb497-retained-readonly-inspection-v1/original-parameter-created-source-v1.json");var bytes=File.ReadAllBytes(p);Assert.Equal("14823dd8aca13f7b70e1f0e6e3d30e085d0c8f6176769c001887d44c54fbea8f",Convert.ToHexStringLower(SHA256.HashData(bytes)));using var doc=JsonDocument.Parse(bytes);var row=doc.RootElement.GetProperty("Rows")[0];var raw=Convert.FromBase64String(row.GetProperty("EncodedBase64").GetString()!);var version=row.GetProperty("EventVersion").GetInt64();var revision=row.GetProperty("StreamVersion").GetInt64();var type=row.GetProperty("EventType").GetString()!;var stream=row.GetProperty("EventStream").GetString()!;
  var e=EventLogMessagePackCodec.Shared.DeserializeBounded<ParameterSetCreatedEvent>(version,raw,4194304,8388608,64,_=>{});Assert.Equal(Guid.Empty,e.Id);Assert.NotEqual(Guid.Empty,e.CommandId);Assert.Equal("ParameterSetCommand",e.EventSource);Assert.True(PreparationMetadataPolicy.IsAllowedEvent(version,revision,type,raw,stream),$"ExpectedType={typeof(ParameterSetCreatedEvent).AssemblyQualifiedName}; Actual={type}; Subject={e.Subject}; Aggregate={e.AggregateId}; Version={e.ReadVersion().Reference.SetId}; Entity={e.EntityId}; Id={e.Id}");Assert.False(PreparationMetadataPolicy.IsAllowedEvent(version,revision,type,raw,stream+"foreign"));
  Assert.False(PreparationMetadataPolicy.IsAllowedEvent(version,revision,type,EventLogMessagePackCodec.Shared.Serialize(e with{CommandId=Guid.Empty}),stream));Assert.False(PreparationMetadataPolicy.IsAllowedEvent(version,revision,type,EventLogMessagePackCodec.Shared.Serialize(e with{EntityId=new(Guid.NewGuid())}),stream));Assert.False(PreparationMetadataPolicy.IsAllowedEvent(version,revision,type,EventLogMessagePackCodec.Shared.Serialize(e with{Subject=e.Subject with{EntityId="foreign"}}),stream));
 }
}

