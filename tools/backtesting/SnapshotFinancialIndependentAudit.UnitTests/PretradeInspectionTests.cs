using System.Text.Json;
using Ifm.SnapshotFinancialOwnedInvocation;
using Ifm.SnapshotFinancialNormalRoot;
public sealed class PretradeInspectionTests
{
 static FinancialPretradeInspection Valid(){var s=new FinancialOwnedSubject(Guid.NewGuid(),1,Guid.NewGuid(),Guid.NewGuid(),"stream","1","2","OwnedEmulator","ES");return new(s,100,Guid.NewGuid(),1,0,0,0,0,0,0,true,true,100000,JsonSerializer.SerializeToElement(new{Controlled=true}));}
 [Fact]public void Only_unchanged_subject_and_observed_untraded_balanced_state_pass(){var v=Valid();FinancialPretradeInspectionRules.RequireFlat(v,v.Subject);Assert.Throws<InvalidOperationException>(()=>FinancialPretradeInspectionRules.RequireFlat(v,v.Subject with{AccountId="foreign"}));}
 [Fact]public void Any_observed_financial_activity_or_uncertainty_rejects_stop_proof(){var v=Valid();foreach(var changed in new[]{v with{Orders=1},v with{Fills=1},v with{OpenPositions=1},v with{PendingOrders=1},v with{UnconfirmedWrites=1},v with{UnsettledCallbacks=1},v with{AccountComplete=false},v with{TrialBalanceBalanced=false},v with{GrantId=Guid.Empty},v with{FinancialRevision=0}})Assert.Throws<InvalidOperationException>(()=>FinancialPretradeInspectionRules.RequireFlat(changed,v.Subject));}
}
