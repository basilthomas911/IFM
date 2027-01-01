using System.Reflection;
using System.Text.Json;
using MessagePack;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Presentation;
namespace TomasAI.IFM.Application.Backtesting.SnapshotPresentation.UnitTests;
public sealed class CompiledWireExportTests
{
 [Fact] public async Task Export_actual_compiled_wire_and_real_persisted_read_model_payloads()
 {
  var f=new PresentationFixture();var root=Path.GetFullPath("../../../../.artifacts/sp17/normal-presentation-v2/wire",AppContext.BaseDirectory);Directory.CreateDirectory(root);
  var types=new[]{typeof(GetEsDailyPresentationQuery),typeof(EsDailyPresentationEnvelope),typeof(EsDailyPresentationKind)};
  var schemas=types.Select(t=>new{type=t.FullName,isEnum=t.IsEnum,errorId=t==typeof(GetEsDailyPresentationQuery)?(int?)GetEsDailyPresentationQuery.ErrorId:null,mapByName=false,genericParameters=Array.Empty<string>(),unions=Array.Empty<object>(),enumValues=t.IsEnum?Enum.GetNames(t).Select(n=>new{name=n,value=Convert.ToInt64(Enum.Parse(t,n))}).ToArray():null,
   members=t.GetProperties().Select(p=>(Property:p,Key:p.GetCustomAttribute<KeyAttribute>())).Where(x=>x.Key is not null).OrderBy(x=>x.Key!.IntKey).Select(x=>new{name=x.Property.Name,index=x.Key!.IntKey,mapKey=(string?)null,type=x.Property.PropertyType.FullName}).ToArray(),
   actor=t==typeof(GetEsDailyPresentationQuery)?GetEsDailyPresentationQuery.Actor:null,verb=t==typeof(GetEsDailyPresentationQuery)?GetEsDailyPresentationQuery.Verb:null}).ToArray();
  File.WriteAllText(Path.Combine(root,"compiled-wire-contracts.json"),JsonSerializer.Serialize(schemas,new JsonSerializerOptions{WriteIndented=true}));
  foreach(var kind in new[]{EsDailyPresentationKind.Session,EsDailyPresentationKind.Evaluation,EsDailyPresentationKind.Snapshot})
  {
   var envelope=await f.Reader.ReadProjectionAsync(f.Transaction,f.Query(kind),default);var name=kind switch{EsDailyPresentationKind.Session=>"summary",EsDailyPresentationKind.Evaluation=>"detail",_=>"source"};
   File.WriteAllBytes(Path.Combine(root,name+".json"),envelope.BodyUtf8);File.WriteAllBytes(Path.Combine(root,name+".envelope.msgpack"),MessagePackSerializer.Serialize(envelope));
   File.WriteAllBytes(Path.Combine(root,name+".query.msgpack"),MessagePackSerializer.Serialize(f.Query(kind)));
   Assert.True(envelope.BodyUtf8.Length<EsDailyPresentationContract.MaximumDetailBytes);
  }
 }
}
