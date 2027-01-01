using TomasAI.IFM.Application.Backtesting.CaseResources;
public sealed class NamedNormalResourceSelectionTests
{
 const string H="aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
 [Theory][InlineData("NormalPreparedHistoryComponent.v1")][InlineData("NormalPresentationComponent.v1")]
 public void Exact_new_nonfinancial_role_requires_nats_without_changing_classification(string role)
 {var selected=new CaseBackendResourceSelection(1,role,H,true);CaseOwnedResourceBackend.ValidateSelection(selected);Assert.True(CaseOwnedResourceBackend.NonFinancial(selected));Assert.Throws<InvalidDataException>(()=>CaseOwnedResourceBackend.ValidateSelection(selected with{RequiresNats=false}));Assert.Throws<InvalidDataException>(()=>CaseOwnedResourceBackend.ValidateSelection(selected with{Version=2}));Assert.Throws<InvalidDataException>(()=>CaseOwnedResourceBackend.ValidateSelection(selected with{ProfileManifestSha256="Unknown"}));}
 [Theory][InlineData("NormalPreparedHistoryComponent.Runtime.v1")][InlineData("NormalPreparedHistoryComponent.v2")][InlineData("normalPreparedHistoryComponent.v1")][InlineData("NormalPreparedHistoryComponent.v1.Financial")][InlineData("NormalPresentationComponent.Runtime.v1")][InlineData("NormalPresentationComponent.v2")][InlineData("normalPresentationComponent.v1")][InlineData("Unknown")]
 public void Unqualified_alias_or_financial_lookalike_never_becomes_a_selected_role(string role)=>Assert.Throws<InvalidDataException>(()=>CaseOwnedResourceBackend.ValidateSelection(new(1,role,H,true)));
 [Theory][InlineData("NormalPreparedHistoryComponent.v1",false)][InlineData("NormalPresentationComponent.v1",false)][InlineData("NormalPreparedHistoryComponent.v1",true)][InlineData("NormalPresentationComponent.v1",true)]
 public void Actual_unchanged_proof_is_required_and_financial_credentials_are_forbidden(string role,bool financial)
 {
  var run=Guid.NewGuid();var selected=new CaseBackendResourceSelection(1,role,H,true);var claim=new CaseResourceClaim(2,run,1,H,H,new string('b',32),H,"scope","ifm_backtest_scope","ifm_bt_rt_scope","owned_nats",Path.GetTempPath(),"NotSelected",Guid.NewGuid(),1,Guid.NewGuid());
  var proof=new CaseNonFinancialEffectProof(1,run,1,H,H,H,financial,false,0,0,H,H);
  if(financial)Assert.Throws<InvalidDataException>(()=>CaseOwnedResourceBackend.ValidateNonFinancialProof(proof,claim,selected));else CaseOwnedResourceBackend.ValidateNonFinancialProof(proof,claim,selected);
  foreach(var changed in new[]{proof with{ExecutableFinancialCredentialsBound=true},proof with{FinancialAdapterBound=true},proof with{FinancialEffectAttempts=1},proof with{FinancialMutationsObserved=1},proof with{FinancialStateAfterSha256=new string('c',64)},proof with{RunId=Guid.NewGuid()},proof with{ProfileManifestSha256=new string('c',64)}})Assert.Throws<InvalidDataException>(()=>CaseOwnedResourceBackend.ValidateNonFinancialProof(changed,claim,selected));
 }
}
