using System.Reflection;
using System.Text.Json;
using MessagePack;
using TomasAI.IFM.Framework.Serialization;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.UI.Net.ViewModels.Reference.ParameterSets;
using TomasAI.IFM.UI.Rust.Bridge.Net;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.RegimeDiscovery;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.Configuration.RegimeDiscovery;
/// <summary>Read/apply oracle for every concrete parameter union; no domain actors or persistence.</summary>
internal static class ParameterFixtures {
 public static ParameterSetValue[] Values()=>typeof(ParameterSetValue).GetCustomAttributes<UnionAttribute>().OrderBy(v=>v.Key).Select(union=>{
  var type=union.SubType.GetProperty("Value")!.PropertyType;
  var value=Activator.CreateInstance(type)!;
  type.GetProperty("ParameterSetId")!.SetValue(value,Guid.Parse("f256f7a9-b41c-4fb9-9ec3-eab3497bc86a"));
  ParameterVersionRef Ref(int index,string component)=>new(new Guid(index,0,0,new byte[8]),1,component,new('a',64));
  value=value switch {
   EsDailyPortfolioParameterSet p=>p with{Version=1,Enabled=true,AccountAlias="Isolated-ES-Parameter-Fixture",FundId=101,PortfolioId=7,
    Strategies=[Ref(1,ParameterSchemaRegistry.EsDailyStrategyComponent),Ref(2,ParameterSchemaRegistry.EsDailyStrategyComponent),Ref(3,ParameterSchemaRegistry.EsDailyStrategyComponent)],
    Filter=Ref(4,ParameterSchemaRegistry.EsDailyFailureFilterComponent),Guard=Ref(5,ParameterSchemaRegistry.EsDailyMorningGuardComponent)},
   EsDailyStrategyParameterSet p=>p with{Version=1,Workflow=new(Guid.Parse("00000006-0000-0000-0000-000000000000"),1,new('b',64),
    new(TomasAI.IFM.Domain.Reference.Shared.StrategyCatalog.StrategyCatalogKind.Deployment,Guid.Parse("00000007-0000-0000-0000-000000000000"),1))},
   _=>value
  };
  return (ParameterSetValue)Activator.CreateInstance(union.SubType,value)!;
 }).ToArray();
 public static void Export(string output){
  var templates=typeof(ParameterSetValue).Assembly.GetTypes().Where(t=>t.Namespace==typeof(ParameterSetValue).Namespace&&!t.IsAbstract&&t.GetConstructor(Type.EmptyTypes) is not null&&(t.Name.EndsWith("Query",StringComparison.Ordinal)||t.Name.EndsWith("Command",StringComparison.Ordinal)))
    .ToDictionary(t=>t.Name,t=>MessagePackSerializer.Serialize(t,Activator.CreateInstance(t),MessagePackBinarySerializer.ContentOptions).Select(v=>(int)v).ToArray());
  FixtureFiles.WriteAllText(Path.Combine(output,"parameter-request-defaults.json"),JsonSerializer.Serialize(templates));
  var cases=new List<object>();var index=0;
  foreach(var original in Values()){
   var value=ParameterValueCodec.Snapshot(original);var name="parameter-values-"+index++;
   FixtureFiles.WriteAllBytes(Path.Combine(output,name+".msgpack"),MessagePackSerializer.Serialize(value,MessagePackBinarySerializer.Options));
   FixtureFiles.WriteAllText(Path.Combine(output,name+"-fields.json"),JsonSerializer.Serialize(BridgeDocument.Project(ParameterFieldEditorModel.Read(value))));
   FixtureFiles.WriteAllText(Path.Combine(output,name+"-all-fields.json"),JsonSerializer.Serialize(BridgeDocument.Project(ParameterFieldEditorModel.Read(value,true))));
   FixtureFiles.WriteAllText(Path.Combine(output,name+"-display.json"),JsonSerializer.Serialize(ParameterFieldEditorModel.Display(value)));
   var field=ParameterFieldEditorModel.Read(value).FirstOrDefault(v=>v.Kind is JsonValueKind.True or JsonValueKind.False);
   if(field is not null){var change=field with{Value=field.Value=="true"?"false":"true"};FixtureFiles.WriteAllText(Path.Combine(output,name+"-change.json"),JsonSerializer.Serialize(change));FixtureFiles.WriteAllBytes(Path.Combine(output,name+"-changed.msgpack"),MessagePackSerializer.Serialize(ParameterFieldEditorModel.Apply(value,[change]),MessagePackBinarySerializer.Options));}
   cases.Add(new{name,hasChange=field is not null});
  }
  FixtureFiles.WriteAllText(Path.Combine(output,"parameter-fields-cases.json"),JsonSerializer.Serialize(cases));
  var entry=new TomasAI.IFM.Domain.Trade.Shared.DailyFuturesEntryState{DcTriggerId=Guid.Parse("00000008-0000-0000-0000-000000000000"),
   ContractId="ES20261218",ValueDate=new(2026,12,1),DcAtUtc=new(2026,12,1,14,30,0,DateTimeKind.Utc),DcPrice=6000,Threshold=10};
  foreach(var(length,sample)in new[]{(9,entry),(12,entry with{LifecycleVersion=1}),(13,entry with{LifecycleVersion=1,Morning=new()})}) {
   var bytes=MessagePackSerializer.Serialize(sample,MessagePackBinarySerializer.Options);
   if(length==9){
    // The original pre-lifecycle payload had nine slots. Preserve their exact wire
    // values and verify that the current C# compatibility reader accepts that prefix.
    var raw=MessagePackSerializer.Serialize(sample,MessagePackBinarySerializer.ContentOptions);
    var reader=new MessagePackReader(new System.Buffers.ReadOnlySequence<byte>(raw));reader.ReadArrayHeader();
    var buffer=new System.Buffers.ArrayBufferWriter<byte>();var writer=new MessagePackWriter(buffer);writer.WriteArrayHeader(9);
    for(var slot=0;slot<9;slot++)writer.WriteRaw(reader.ReadRaw());writer.Flush();bytes=buffer.WrittenSpan.ToArray();
    var restored=MessagePackSerializer.Deserialize<TomasAI.IFM.Domain.Trade.Shared.DailyFuturesEntryState>(bytes,MessagePackBinarySerializer.ContentOptions);
    if(restored.DcTriggerId!=sample.DcTriggerId||restored.Threshold!=sample.Threshold||restored.EsDaily is not null||restored.LifecycleVersion!=0)throw new InvalidDataException("Legacy Daily entry prefix changed.");
   }
   FixtureFiles.WriteAllBytes(Path.Combine(output,$"es-daily-legacy-entry-{length}.msgpack"),bytes);
  }
  var set=Guid.Parse("f256f7a9-b41c-4fb9-9ec3-eab3497bc86a");
  var legacy=Enum.GetValues<RegimeDiscoverySignalMetric>().Select((metric,index)=>new RegimeDiscoverySignalConfiguration{Metric=metric,TimeFrame=index%2==0?TimeFrameType.OneHour:TimeFrameType.Daily,Enabled=index%3!=0,IsRequired=true,MaximumAgeSeconds=100+index,PrepareAtStartup=index%4!=0,Monitor=index%5!=0}).ToArray();
  var signals=RegimeDiscoveryMetricConfigurationProjection.FromLegacySignals(set,legacy);var observations=RegimeDiscoveryMetricConfigurationProjection.FromLegacyObservations(set,legacy);
  var horizon=new RegimeDiscoveryHorizonConfiguration{TargetHorizon=TimeFrameType.Daily,TimeFrames=[new(){TimeFrame=TimeFrameType.OneHour,IsRequired=true,Weight=.5m,MaximumAgeSeconds=600},new(){TimeFrame=TimeFrameType.Daily,IsRequired=true,Weight=.5m,MaximumAgeSeconds=600}]};
  foreach(var(name,value)in new (string,object)[]{("legacy",legacy),("signals",signals),("observations",observations),("horizon",horizon),("converted",RegimeDiscoveryMetricConfigurationProjection.ToLegacyRequirements(set,signals,observations,horizon))})FixtureFiles.WriteAllText(Path.Combine(output,$"parameter-metrics-{name}.json"),JsonSerializer.Serialize(BridgeDocument.Project(value,enumNames:true)));
 }
}
