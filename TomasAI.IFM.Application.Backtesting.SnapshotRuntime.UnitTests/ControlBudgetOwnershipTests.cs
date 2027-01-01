using System.Text.Json.Nodes;
using TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
using TomasAI.IFM.Application.Backtesting.CaseSupervision;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
public sealed class ControlBudgetOwnershipTests
{
 static readonly string CaseHash=new('a',64),RequestHash=new('b',64);
 static JsonObject Input()=>new(){["schemaVersion"]=2,["caseSha256"]=CaseHash};
 [Fact]public void RetryAndRecoveryRetainOriginalPhysicalOriginAndRunBinding()
 {
  using var f=new ProfileBindingTests.Fixture();var operation=Guid.NewGuid();var run=Guid.NewGuid();AttemptBudgetIdentity original;
  using(var budgets=new SnapshotControlSupervision(f.Root,[new(CaseHash,f.Manifest.Resources)],f.Manifest.Resources,()=>{})){
   var first=budgets.BeginValidation(operation,RequestHash,Input(),DateTimeOffset.UtcNow);original=first.Identity;
   var retry=budgets.BeginValidation(operation,RequestHash,Input(),DateTimeOffset.UtcNow.AddMinutes(10));Assert.Same(first,retry);Assert.Equal(original,retry.Identity);
   budgets.BindRun(first,run,1);original=first.Identity;var pins=budgets.WriteWorkerPins(run,1);Assert.Equal(original,WorkerV2Files.ReadJson<AttemptBudgetIdentity>(pins.Identity.Path));
   Assert.Throws<SupervisionException>(()=>budgets.BeginValidation(operation,new string('c',64),Input(),DateTimeOffset.UtcNow));
  }
  using var recovered=new SnapshotControlSupervision(f.Root,[new(CaseHash,f.Manifest.Resources)],f.Manifest.Resources,()=>{});var actual=recovered.Find(run,1)!;Assert.Equal(original,actual.Identity);Assert.Equal(original.HardDeadlineUtc,actual.Identity.HardDeadlineUtc);
 }
 [Fact]public void AdministrativeResetUsesExplicitBackendProfileWithoutRenewingApplicationDeadline()
 {
  using var f=new ProfileBindingTests.Fixture();var run=Guid.NewGuid();using var budgets=new SnapshotControlSupervision(f.Root,[new(CaseHash,f.Manifest.Resources)],f.Manifest.Resources,()=>{});
  var application=budgets.BeginValidation(Guid.NewGuid(),RequestHash,Input(),DateTimeOffset.UtcNow);budgets.BindRun(application,run,1);var original=application.Identity;var resetOperation=Guid.NewGuid();
  var reset=budgets.BeginAdministrativeReset(resetOperation,new string('c',64),run,1);Assert.Equal(f.Manifest.Resources.Sha256,reset.Owner.Profile.Sha256);Assert.Equal(original,application.Identity);Assert.Equal(run,reset.Identity.RunId);Assert.Same(reset,budgets.BeginAdministrativeReset(resetOperation,new string('c',64),run,1));
 }
 [Fact]public void UnselectedCaseAndChangedResourcePinCannotCreateBudget()
 {
  using var f=new ProfileBindingTests.Fixture();using var budgets=new SnapshotControlSupervision(f.Root,[new(CaseHash,f.Manifest.Resources)],f.Manifest.Resources,()=>{});var wrong=Input();wrong["caseSha256"]=new string('d',64);Assert.Throws<SupervisionException>(()=>budgets.BeginValidation(Guid.NewGuid(),RequestHash,wrong,DateTimeOffset.UtcNow));
  Assert.Throws<SupervisionException>(()=>new SnapshotControlSupervision(f.Root,[new(CaseHash,f.Manifest.Resources with{Sha256=new string('f',64)})],f.Manifest.Resources,()=>{}));
 }
}
