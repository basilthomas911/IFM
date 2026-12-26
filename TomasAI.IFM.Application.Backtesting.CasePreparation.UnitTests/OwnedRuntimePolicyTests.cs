using System.Security.Cryptography;
using TomasAI.IFM.Application.Backtesting.CaseAccess;
using TomasAI.IFM.Application.Backtesting.CaseBindings;
using TomasAI.IFM.Application.Backtesting.CaseControl;
using TomasAI.IFM.Application.Backtesting.CasePreparation;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
public class OwnedRuntimePolicyTests
{
 [Fact]public void Worker_has_no_administrator_system_account_or_unpinned_input_fallback()
 {
  using var f=new Fixture();using var access=new CaseAccessSession(f.Policy(),()=>{});var t=f.Binding.Validate();
  void Denied(string capability,string path,string mode){using var reject=new CaseAccessSession(f.Policy(),()=>{});Assert.Throws<CaseAccessException>(()=>reject.Require(capability,path,mode));Assert.True(reject.Snapshot().Faulted);}
  Denied("postgres-admin",$"postgres://127.0.0.1:15432/postgres/admin","Write");
  Denied("nats-control","nats://127.0.0.1:14222/IFM_SYS_fixture","Connect");
  Denied("owned-file",Path.Combine(t.InputDirectory,"undeclared.json"),"Read");
  Denied("owned-file",Path.Combine(f.Root,"outside.txt"),"Read");
  access.Require("owned-file",f.Source,"Read");access.Require("owned-file",Path.Combine(t.MutableDirectory,"logs","status.log"),"Write");
 }
 [Fact]public void Worker_cannot_mutate_inputs_protocol_or_normal_generation_metadata()
 {
  using var f=new Fixture();var t=f.Binding.Validate();using var access=new CaseAccessSession(f.Policy(),()=>{});
  foreach(var path in new[]{f.Source,Path.Combine(t.MutableDirectory,"protocol","capability"),Path.Combine(t.MutableDirectory,"target.json"),Path.Combine(t.MutableDirectory,t.NamespaceKey+".json"),Path.Combine(t.MutableDirectory,"normal-invocation.json")}){using var rejection=new CaseAccessSession(f.Policy(),()=>{});Assert.Throws<CaseAccessException>(()=>rejection.Require("owned-file",path,"Write"));Assert.True(rejection.Snapshot().Faulted);}
 }
 [Fact]public void Runtime_exact_read_pin_cannot_be_replaced_by_preparation_admin_tree_rights()
 {
  using var f=new Fixture();var policy=f.Policy();File.WriteAllText(f.Source,"tampered");using var access=new CaseAccessSession(policy,()=>{});
  Assert.Throws<CaseAccessException>(()=>access.Require("owned-file",f.Source,"Read"));
 }
 [Fact]public void Subject_roster_is_required_and_system_wildcard_rejected()
 {
  using var f=new Fixture();Assert.Throws<InvalidDataException>(()=>f.Policy([]));Assert.Throws<InvalidDataException>(()=>f.Policy([new("publish","$SYS.>")]));
 }
 sealed class Fixture:IDisposable
 {
  public string Root{get;}=Path.Combine(Path.GetTempPath(),"ifm-runtime-policy-"+Guid.NewGuid().ToString("N"));
  public RuntimeBindingRequest Binding{get;}public ControlAttemptAddress Address{get;}public string Source{get;}readonly string binary;
  public Fixture(){var h=new string('a',64);var run=Guid.NewGuid();Address=new(run,1,h,new string('b',64),1);Binding=new(run,1,h,new string('c',32),Root,"127.0.0.1",15432,"nats://127.0.0.1:14222","pg-role","nats-role","account");Source=Path.Combine(Binding.Validate().InputDirectory,"source.json");Directory.CreateDirectory(Path.GetDirectoryName(Source)!);File.WriteAllText(Source,"pinned-input");binary=Path.Combine(Root,"package.dll");File.WriteAllText(binary,"pinned-package");}
  public CaseAccessPolicy Policy(OwnedRuntimeNatsContract[]? roster=null)
  {string Hash(string p)=>Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(p)));return OwnedRuntimeAccessPolicyBuilder.BuildFromPins(Address,Binding,[new(Source,new FileInfo(Source).Length,Hash(Source))],[new WorkerPinnedFile(binary,new FileInfo(binary).Length,Hash(binary))],roster??[new("publish","command.fixture.>")]);}
  public void Dispose()=>Directory.Delete(Root,true);
 }
}
