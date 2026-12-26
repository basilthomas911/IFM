using Ifm.FinancialPretradeInfrastructure;
using TomasAI.IFM.Application.Backtesting.CaseSupervision;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
public sealed class FinancialPretradeProcessMembershipTests
{
 static WorkerProcessIdentity Parent()=>new(10,1000,"C:/pg/bin/postgres.exe",new string('a',64));
 [Fact]public void Old_ppid_child_predating_reused_current_parent_is_excluded_with_kernel_diagnostics(){Assert.False(FinancialPretradeOwnedProcessSampler.QualifyDescendant(Parent(),(1000,Parent().ExecutablePath),20,10,"chrome.exe",(900,"C:/chrome/chrome.exe"),out var d));Assert.Equal("ExcludedStalePpid_ChildPredatesCurrentParent",d.Classification);Assert.Equal(1000,d.ObservedParentStartedUtcTicks);Assert.Equal(900,d.ObservedChildStartedUtcTicks);Assert.Equal(Parent().ExecutablePath,d.ObservedParentImage);Assert.Equal("C:/chrome/chrome.exe",d.ObservedChildImage);}
 [Fact]public void New_authentic_postgres_descendant_remains_included()=>Assert.True(FinancialPretradeOwnedProcessSampler.QualifyDescendant(Parent(),(1000,Parent().ExecutablePath),20,10,"postgres.exe",(1100,Parent().ExecutablePath),out _));
 [Theory][InlineData(true)][InlineData(false)]public void New_descendant_wrong_live_image_or_snapshot_name_rejects(bool live){var e=Assert.Throws<SupervisionException>(()=>FinancialPretradeOwnedProcessSampler.QualifyDescendant(Parent(),(1000,Parent().ExecutablePath),20,10,live?"postgres.exe":"chrome.exe",(1100,live?"C:/chrome/chrome.exe":Parent().ExecutablePath),out _));Assert.Contains("SUPERVISION.PG_DESCENDANT_IDENTITY",e.Code);Assert.Contains("ObservedParentStartedUtcTicks",e.Message);Assert.Contains("ObservedChildImage",e.Message);}
 [Fact]public void Reused_same_parent_pid_wrong_kernel_image_is_rejected()=>Assert.Throws<SupervisionException>(()=>FinancialPretradeOwnedProcessSampler.QualifyDescendant(Parent(),(1000,"C:/other.exe"),20,10,"postgres.exe",(1100,Parent().ExecutablePath),out _));
 [Fact]public void Previously_enrolled_same_pid_with_new_start_or_image_still_rejects(){Assert.Throws<SupervisionException>(()=>FinancialPretradeOwnedProcessSampler.RequireExactKernelIdentity(Parent(),(1100,Parent().ExecutablePath)));Assert.Throws<SupervisionException>(()=>FinancialPretradeOwnedProcessSampler.RequireExactKernelIdentity(Parent(),(1000,"C:/other.exe")));}
}
