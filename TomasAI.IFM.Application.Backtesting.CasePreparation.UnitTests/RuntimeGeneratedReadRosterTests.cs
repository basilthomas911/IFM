using TomasAI.IFM.Application.Backtesting.CaseAccess;
using TomasAI.IFM.Application.Backtesting.CaseBindings;
using TomasAI.IFM.Application.Backtesting.CaseControl;
using TomasAI.IFM.Application.Backtesting.CasePreparation;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
public sealed class RuntimeGeneratedReadRosterTests
{
 [Fact]public void Normal_file_owners_can_read_their_current_generated_artifacts_without_previous_case_or_source_write_rights()
 {
  var root=Path.Combine(Path.GetTempPath(),"ifm-roster-noio-"+Guid.NewGuid().ToString("N"));var h=new string('a',64);var run=Guid.NewGuid();
  var binding=new RuntimeBindingRequest(run,1,h,new string('c',32),root,"127.0.0.1",15432,"nats://127.0.0.1:14222","pg","nats","account");var targets=binding.Validate();
  var source=Path.Combine(targets.InputDirectory,"source.json");
  var policy=OwnedRuntimeAccessPolicyBuilder.BuildFromPins(new(run,1,h,h,1),binding,[new(source,1,h)],[new WorkerPinnedFile(Path.Combine(root,"worker.dll"),1,h)],[new("publish","KnownActor.Execute.*")]);
  using var access=new CaseAccessSession(policy,()=>{});
  foreach(var relative in new[]{"emulator-ledger.json.owner","emulator-ledger.json.checkpoints/01234567890123456789012345678901.request","es-native-inputs/quote.source","readonly-results/snapshot.msgpack","readonly-charts/es.json","single-actor-original-evidence.json","financial-authority-maintenance.json","normal-invocation.json","ordering-clock-evidence.json","ordering-final-evidence.json",targets.NamespaceKey+".json"})
   access.Require("owned-file",Path.Combine(targets.MutableDirectory,relative.Replace('/',Path.DirectorySeparatorChar)),"Read");
  Assert.Throws<CaseAccessException>(()=>access.Require("owned-file",source,"Write"));
  Assert.Throws<CaseAccessException>(()=>access.Require("owned-file",Path.Combine(targets.MutableDirectory,"unregistered-private-state.json"),"Read"));
  var previous=(binding with{RunId=Guid.NewGuid()}).Validate();Assert.Throws<CaseAccessException>(()=>access.Require("owned-file",Path.Combine(previous.MutableDirectory,"emulator-ledger.json"),"Read"));
  Assert.False(Directory.Exists(root));
 }
}
