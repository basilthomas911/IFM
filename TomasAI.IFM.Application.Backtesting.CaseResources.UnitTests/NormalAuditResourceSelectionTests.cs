using TomasAI.IFM.Application.Backtesting.CaseResources;
public sealed class NormalAuditResourceSelectionTests
{
 const string H="aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
 [Fact]public void NamedNormalAuditComponentRequiresNatsAndRemainsNonfinancial()
 {
  var selected=new CaseBackendResourceSelection(1,"NormalAuditComponent.v1",H,true);CaseOwnedResourceBackend.ValidateSelection(selected);Assert.True(CaseOwnedResourceBackend.NonFinancial(selected));
  Assert.Throws<InvalidDataException>(()=>CaseOwnedResourceBackend.ValidateSelection(selected with{RequiresNats=false}));
 }
 [Theory][InlineData("NormalAuditComponent.Runtime.v1")][InlineData("NormalAuditComponent.v2")][InlineData("normalAuditComponent.v1")][InlineData("Unknown")]
 public void UnqualifiedRoleAliasesReject(string profile)=>Assert.Throws<InvalidDataException>(()=>CaseOwnedResourceBackend.ValidateSelection(new(1,profile,H,true)));
 [Theory][InlineData("Clean")][InlineData("Credentials")][InlineData("Adapter")][InlineData("Attempts")][InlineData("Mutations")][InlineData("StateChange")][InlineData("Run")][InlineData("Generation")][InlineData("Profile")]
 public void NormalAuditRetirementRequiresActualUnchangedFinancialProof(string change)
 {
  var run=Guid.NewGuid();var selected=new CaseBackendResourceSelection(1,"NormalAuditComponent.v1",H,true);
  var claim=new CaseResourceClaim(2,run,1,H,H,new string('b',32),H,"scope","ifm_backtest_scope","ifm_bt_rt_scope","owned_nats",Path.GetTempPath(),"NotSelected",Guid.NewGuid(),1,Guid.NewGuid());
  var p=new CaseNonFinancialEffectProof(1,run,1,H,H,H,false,false,0,0,H,H);
  p=change switch{"Credentials"=>p with{ExecutableFinancialCredentialsBound=true},"Adapter"=>p with{FinancialAdapterBound=true},"Attempts"=>p with{FinancialEffectAttempts=1},"Mutations"=>p with{FinancialMutationsObserved=1},"StateChange"=>p with{FinancialStateAfterSha256=new string('c',64)},"Run"=>p with{RunId=Guid.NewGuid()},"Generation"=>p with{Generation=2},"Profile"=>p with{ProfileManifestSha256=new string('c',64)},_=>p};
  if(change=="Clean")CaseOwnedResourceBackend.ValidateNonFinancialProof(p,claim,selected);
  else Assert.Throws<InvalidDataException>(()=>CaseOwnedResourceBackend.ValidateNonFinancialProof(p,claim,selected));
 }
}
