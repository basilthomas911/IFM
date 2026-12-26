using System.Reflection;
using System.Text.Json;
using Ifm.SnapshotNativeFeedOwner;
using Ifm.SnapshotNativeJournalOwner;
using Ifm.SnapshotNativeJournalProjectionAccess;
using NATS.Client.Core;
using NATS.Client.JetStream.Models;
using NATS.Net;
using TomasAI.IFM.Application.Backtesting.CaseAccess;
using TomasAI.IFM.Application.Backtesting.CaseBindings;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
using TomasAI.IFM.Framework.Messaging.Nats;
using TomasAI.IFM.Framework.Messaging.NatsJetStream;
[assembly:CollectionBehavior(DisableTestParallelization=true)]
namespace SourceProjectionAccessTests;
public sealed class AccessTests
{
 static (CaseAccessPolicy Policy,RuntimeBindingRequest Owned) Fixture()
 {
  var root=new DirectoryInfo(AppContext.BaseDirectory);while(root is not null&&!File.Exists(Path.Combine(root.FullName,".artifacts/sp16/native-mapping-owned-recipe-v9/invocation.json")))root=root.Parent;
  using var doc=JsonDocument.Parse(File.ReadAllBytes(Path.Combine(root!.FullName,".artifacts/sp16/native-mapping-owned-recipe-v9/invocation.json")));var source=doc.RootElement.GetProperty("Request").Deserialize<NativeFeedOwnedRequest>()!;
  source=source with{RunId=Guid.NewGuid(),Generation=1,ControllerEpoch=1,SubmittedRequestSha256=new('a',64),CaseSha256=new('b',64)};
  var owned=new RuntimeBindingRequest(source.RunId,1,source.SubmittedRequestSha256,Guid.NewGuid().ToString("N"),Path.GetFullPath(Path.Combine(Path.GetTempPath(),"ifm-source-policy-component")),"127.0.0.1",15432,"nats://127.0.0.1:14222","pg-source","nats-source","component-only");var pin=new WorkerPinnedFile(Path.Combine(source.MutableDirectory,"declared-source-input.json"),64,new('c',64));return(NativeJournalAccess.Policy(source,pin,pin,owned),owned);
 }
 static string Route(RuntimeBindingRequest owned)=>owned.NatsUrl+"/"+owned.Validate().RuntimePrincipal;
 static object ActualNames(){var method=typeof(NatsJSDurableReplayQueue).GetMethod("CreateSettings",BindingFlags.NonPublic|BindingFlags.Static)!;var settings=method.Invoke(null,[NativeJournalProjectionAccess.Projector,TimeSpan.FromSeconds(1),3])!;return settings.GetType().GetProperty("Names")!.GetValue(settings)!;}
 static string Name(object names,string property)=>(string)names.GetType().GetProperty(property)!.GetValue(names)!;
 [Fact]public void Policy_uses_the_actual_selected_normal_queue_names_and_every_actual_guard_operation()
 {
  var(p,o)=Fixture();var extended=NativeJournalProjectionAccess.Extend(p,o);using var access=new CaseAccessSession(extended,()=>{});var names=ActualNames();
  foreach(var lane in new[]{"Process","Replay"}){var stream=Name(names,lane+"Stream");var subject=Name(names,lane+"Subject");var consumer=stream+"."+Name(names,lane+"Consumer");foreach(var op in new[]{"stream-write","stream-read"})access.RequireNats(Route(o),op,stream);access.RequireNats(Route(o),"stream-subject",subject);foreach(var op in new[]{"consumer-write","consumer-read","consume","ack"})access.RequireNats(Route(o),op,consumer);foreach(var op in new[]{"subscribe","publish","deliver"})access.RequireNats(Route(o),op,subject);}
  Assert.Equal(20,extended.NatsRules!.Length-p.NatsRules!.Length);Assert.Equal(p.Rules,extended.Rules);Assert.False(NativeJournalProjectionAccess.StrategyEvaluationPermitted);Assert.False(NativeJournalProjectionAccess.StrategyReplayPermitted);Assert.False(NativeJournalProjectionAccess.FinancialExecutionPermitted);
 }
 [Fact]public void Existing_base_has_no_JetStream_permission_and_extension_is_idempotent_and_defensive()
 {
  var(p,o)=Fixture();using var initial=new CaseAccessSession(p,()=>{});Assert.Throws<CaseAccessException>(()=>initial.RequireNats(Route(o),"stream-write","IFM_EsDailySessionEventProjector_PROCESS"));var e=NativeJournalProjectionAccess.Extend(p,o);var again=NativeJournalProjectionAccess.Extend(e,o);Assert.Equal(e.NatsRules,again.NatsRules);Assert.NotSame(p.Rules,e.Rules);Assert.NotSame(p.NatsRules,e.NatsRules);
 }
 [Theory][InlineData("stream-write","IFM_PortfolioFinancialEventProjector_PROCESS")][InlineData("consumer-write","IFM_EsDailySessionEventProjector_PROCESS.foreign")][InlineData("consume","IFM_EsDailySessionEventProjector_REPLAY.other-worker")][InlineData("ack","IFM_PortfolioFinancialEventProjector_PROCESS.owner")][InlineData("stream-list","account")][InlineData("consumer-list","IFM_EsDailySessionEventProjector_PROCESS")][InlineData("publish","$JS.API.>")][InlineData("publish","$JS.ACK.>")][InlineData("publish","Command.EsDailyPortfolioExecution.SubmitOpening.1")][InlineData("stream-subject","ifm.projector.Other.process")]
 public void Unrelated_resource_or_generic_JS_is_rejected_before_effect(string op,string resource){var(p,o)=Fixture();using var access=new CaseAccessSession(NativeJournalProjectionAccess.Extend(p,o),()=>{});var effect=0;Assert.Throws<CaseAccessException>(()=>{access.RequireNats(Route(o),op,resource);effect++;});Assert.Equal(0,effect);}
 [Theory][InlineData("Run")][InlineData("Generation")][InlineData("Request")][InlineData("Endpoint")][InlineData("Role")][InlineData("ForeignRule")][InlineData("FinancialRule")][InlineData("ForeignCapability")]
 public void Foreign_or_pre_widened_authority_fails_before_policy_admission(string part)
 {var(p,o)=Fixture();switch(part){case "Run":o=o with{RunId=Guid.NewGuid()};break;case "Generation":o=o with{Generation=2};break;case "Request":o=o with{RequestSha256=new('d',64)};break;case "Endpoint":o=o with{NatsUrl="nats://127.0.0.1:14223"};break;case "Role":o=o with{AccountRole="financial"};break;case "ForeignRule":p=p with{NatsRules=[..p.NatsRules!,new("nats://foreign/user","publish","x")]};break;case "FinancialRule":p=p with{NatsRules=[..p.NatsRules!,new(Route(o),"publish","Command.PortfolioExecution.>")]};break;default:p=p with{Rules=[..p.Rules,new("broker-order","write","broker://foreign")]};break;}Assert.Throws<InvalidDataException>(()=>NativeJournalProjectionAccess.Extend(p,o));}
 [Fact]public async Task Actual_selected_SDK_guard_calls_admit_owned_queue_but_reject_foreign_before_delegate()
 {
  var(p,o)=Fixture();using var access=new CaseAccessSession(NativeJournalProjectionAccess.Extend(p,o),()=>{});NormalEffectAccess.Install(access);await using var client=new NatsClient(new NatsOpts{Url=o.NatsUrl,AuthOpts=new(){Username=o.Validate().RuntimePrincipal}});var js=client.CreateJetStreamContext();var calls=0;
  var accepted=await NatsWireResourceAccess.StreamAsync(js,new StreamConfig("IFM_EsDailySessionEventProjector_PROCESS",["ifm.projector.EsDailySessionEventProjector.process"]),c=>{calls++;return ValueTask.FromResult(c.Name);});Assert.Equal("IFM_EsDailySessionEventProjector_PROCESS",accepted);Assert.Equal(1,calls);
  var stream="IFM_EsDailySessionEventProjector_REPLAY";var consumer=new ConsumerConfig("EsDailySessionEventProjector-replay-worker"){FilterSubject="ifm.projector.EsDailySessionEventProjector.replay"};await NatsWireResourceAccess.ConsumerAsync(js,stream,consumer,(s,c)=>{calls++;return ValueTask.FromResult(c.Name);});Assert.Equal(2,calls);
  await Assert.ThrowsAsync<CaseAccessException>(async()=>await NatsWireResourceAccess.StreamAsync(js,new StreamConfig("IFM_Portfolio_PROCESS",["ifm.projector.Portfolio.process"]),c=>{calls++;return ValueTask.FromResult(c.Name);}));Assert.Equal(2,calls);
  await Assert.ThrowsAsync<CaseAccessException>(async()=>await NatsWireResourceAccess.ConsumerAsync(js,stream,consumer with{Name="other-worker"},(s,c)=>{calls++;return ValueTask.FromResult(c.Name);}));Assert.Equal(2,calls);
 }
}
