using TomasAI.IFM.Application.Backtesting.CaseResources;
public sealed class ProfileResourceSelectionTests
{
 const string H="aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
 [Theory][InlineData("SnapshotDecision",false)][InlineData("StatefulSnapshotSequence",false)][InlineData("SnapshotWorkflowResearchComparison",false)][InlineData("FeedIntegration",true)][InlineData("ApplicationLifecycle",true)]
 public void ExactNamedSelectionIsRequired(string profile,bool nats)
 {
  var selected=new CaseBackendResourceSelection(1,profile+".Runtime.v1",H,nats);CaseOwnedResourceBackend.ValidateSelection(selected);
  Assert.Throws<InvalidDataException>(()=>CaseOwnedResourceBackend.ValidateSelection(selected with{RequiresNats=!nats}));
  Assert.Throws<InvalidDataException>(()=>CaseOwnedResourceBackend.ValidateSelection(selected with{Version=2}));
  Assert.Throws<InvalidDataException>(()=>CaseOwnedResourceBackend.ValidateSelection(selected with{ProfileManifestSha256="unknown"}));
 }
 static (CaseResourceClaim Claim,CaseBackendResourceSelection Selection,CaseNonFinancialEffectProof Proof) Inputs()
 {
  var run=Guid.NewGuid();var selection=new CaseBackendResourceSelection(1,"SnapshotDecision.Runtime.v1",H,false);
  var claim=new CaseResourceClaim(2,run,1,H,H,new string('b',32),H,"scope","ifm_backtest_scope","ifm_bt_rt_scope","reserved_but_unselected",Path.GetTempPath(),"NotSelected",Guid.NewGuid(),1,Guid.NewGuid());
  return(claim,selection,new(1,run,1,H,H,H,false,false,0,0,H,H));
 }
 [Fact]public void NonfinancialRetirementUsesIndependentNoMutationProofWithoutFakeFinancialReceipts()
 {
  var(c,s,p)=Inputs();CaseOwnedResourceBackend.ValidateNonFinancialProof(p,c,s);Assert.True(CaseOwnedResourceBackend.NonFinancial(s));Assert.False(CaseOwnedResourceBackend.NonFinancial(null));
  Assert.Throws<InvalidDataException>(()=>CaseOwnedResourceBackend.ValidateNonFinancialProof(p,c,new(1,"ApplicationLifecycle.Runtime.v1",H,true)));
 }
 [Theory][InlineData("Version")][InlineData("Run")][InlineData("Generation")][InlineData("Request")][InlineData("Targets")][InlineData("Profile")][InlineData("Credentials")][InlineData("Adapter")][InlineData("Attempts")][InlineData("Mutations")][InlineData("StateChange")]
 public void MutatedUnownedOrUnresolvedEffectProofCannotAuthorizeRetirement(string mutation)
 {
  var(c,s,p)=Inputs();p=mutation switch{"Version"=>p with{Version=2},"Run"=>p with{RunId=Guid.NewGuid()},"Generation"=>p with{Generation=2},"Request"=>p with{RequestSha256=new string('c',64)},"Targets"=>p with{TargetRegistrySha256=new string('c',64)},"Profile"=>p with{ProfileManifestSha256=new string('c',64)},"Credentials"=>p with{ExecutableFinancialCredentialsBound=true},"Adapter"=>p with{FinancialAdapterBound=true},"Attempts"=>p with{FinancialEffectAttempts=1},"Mutations"=>p with{FinancialMutationsObserved=1},_=>p with{FinancialStateAfterSha256=new string('c',64)}};
  Assert.Throws<InvalidDataException>(()=>CaseOwnedResourceBackend.ValidateNonFinancialProof(p,c,s));
 }
}
