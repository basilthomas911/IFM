using Ifm.SnapshotNormalQualification;
using TomasAI.IFM.Application.Backtesting.CaseSupervision;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
using System.Text.Json;

public sealed class FinancialChildProcessMembershipTests
{
 static WorkerProcessIdentity Parent()=>new(10,1000,"C:/pg/bin/postgres.exe",new('a',64));
 [Fact] public void Stale_ppid_child_cannot_belong_to_the_new_parent_incarnation()
 {
  Assert.False(NormalAuditOwnedProcessSampler.QualifyDescendant(Parent(),(1000,Parent().ExecutablePath),20,10,"chrome.exe",(900,"C:/chrome/chrome.exe"),out var d));
  Assert.Equal("ExcludedStalePpid_ChildPredatesCurrentParent",d.Classification);Assert.Equal(1000,d.ObservedParentStartedUtcTicks);Assert.Equal(900,d.ObservedChildStartedUtcTicks);Assert.Equal("C:/chrome/chrome.exe",d.ObservedChildImage);
 }
 [Fact] public void Actual_postgres_descendant_still_requires_and_passes_exact_images()
 {Assert.True(NormalAuditOwnedProcessSampler.QualifyDescendant(Parent(),(1000,Parent().ExecutablePath),20,10,"postgres.exe",(1100,Parent().ExecutablePath),out var d));Assert.Equal("ObservedPgDescendant",d.Classification);}
 [Theory][InlineData(true)][InlineData(false)]public void Nonpredating_wrong_kernel_image_or_snapshot_name_remains_a_hard_failure(bool kernel)
 {
  var e=Assert.Throws<SupervisionException>(()=>NormalAuditOwnedProcessSampler.QualifyDescendant(Parent(),(1000,Parent().ExecutablePath),20,10,kernel?"postgres.exe":"chrome.exe",(1100,kernel?"C:/chrome/chrome.exe":Parent().ExecutablePath),out _));
  Assert.StartsWith("SUPERVISION.PG_DESCENDANT_IDENTITY:",e.Code);var d=JsonSerializer.Deserialize<NormalAuditProcessMembershipDiagnostic>(e.Code[e.Code.IndexOf('{')..])!;Assert.Equal(20,d.ObservedChildPid);Assert.Equal(1100,d.ObservedChildStartedUtcTicks);
 }
 [Theory][InlineData(999,"C:/pg/bin/postgres.exe",10)][InlineData(1000,"C:/foreign.exe",10)][InlineData(1000,"C:/pg/bin/postgres.exe",11)]
 public void Parent_start_image_and_link_are_authenticated_before_any_stale_exclusion(long start,string image,int snapshotParent)
 {var e=Assert.Throws<SupervisionException>(()=>NormalAuditOwnedProcessSampler.QualifyDescendant(Parent(),(start,image),20,snapshotParent,"chrome.exe",(900,"C:/chrome/chrome.exe"),out _));Assert.StartsWith("SUPERVISION.PG_PARENT_IDENTITY:",e.Code);}
 [Fact]public void Already_enrolled_pid_reuse_remains_rejected_even_when_new_membership_would_be_excluded()
 {
  var enrolled=new WorkerProcessIdentity(20,500,"C:/pg/bin/postgres.exe",new('a',64));
  Assert.False(NormalAuditOwnedProcessSampler.QualifyDescendant(Parent(),(1000,Parent().ExecutablePath),20,10,"chrome.exe",(900,"C:/chrome/chrome.exe"),out _));
  Assert.Throws<SupervisionException>(()=>NormalAuditOwnedProcessSampler.RequireExactKernelIdentity(enrolled,(900,"C:/chrome/chrome.exe")));
 }
 [Fact]public void First_actual_predicate_diagnostic_survives_original_watchdog_and_admission_rethrow()
 {
  var bytes=File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,"resources.json"));var profile=SupervisionProfile.Read(bytes,WorkerV2Files.Hash(bytes));var time=new ManualPhysicalTime();using var owner=new AttemptSupervisor(profile,AttemptBudgetIdentity.Create(Guid.NewGuid(),new('a',64),time.GetUtcNow(),profile,time),_=>{},time);var watchdog=new ResourceWatchdog(owner);
  var expected=Assert.Throws<SupervisionException>(()=>NormalAuditOwnedProcessSampler.QualifyDescendant(Parent(),(1000,Parent().ExecutablePath),20,10,"postgres.exe",(1100,"C:/foreign.exe"),out _));
  using var monitor=watchdog.BeginMonitoringResources(()=>throw expected,time);time.Advance(TimeSpan.Zero);
  Assert.Equal(expected.Code,owner.Snapshot().Failure!.Code);Assert.Equal(expected.Code,Assert.Throws<SupervisionException>(()=>owner.RequireAdmission()).Code);Assert.Contains("ObservedChildImage",owner.Snapshot().Failure!.Code);Assert.Equal(1,watchdog.SampleFailures);
 }
}
