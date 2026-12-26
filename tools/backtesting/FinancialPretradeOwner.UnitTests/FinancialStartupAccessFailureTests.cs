using Ifm.SnapshotFinancialPretradeChild;
using TomasAI.IFM.Application.Backtesting.CaseAccess;

public sealed class FinancialStartupAccessFailureTests
{
 [Fact]public void Genuine_first_deny_survives_later_closed_admission_and_capture_does_not_change_ledger()
 {
  var subject=new CaseAccessSubject(Guid.NewGuid(),1,1,new('a',64),new('b',64));
  using var access=new CaseAccessSession(new(1,subject,[new("nats-application","connect","nats://127.0.0.1:14222/original")]),()=>{});
  Assert.Equal("ACCESS.NATS.UNDECLARED_RESOURCE",Assert.Throws<CaseAccessException>(()=>access.RequireNats("nats://127.0.0.1:14222/original","publish","Command.Foreign.Record.account")).Code);
  Assert.Equal("ACCESS.ADMISSION.CLOSED",Assert.Throws<CaseAccessException>(()=>access.Require("nats-application","nats://127.0.0.1:14222/original","connect")).Code);
  var before=access.Snapshot();var proof=FinancialStartupAccessFailure.Capture(access);var after=access.Snapshot();
  Assert.Equal(subject,proof.Subject);Assert.Equal(before.PolicySha256,proof.PolicySha256);Assert.Equal("ACCESS.NATS.UNDECLARED_RESOURCE",proof.OriginalFaultCode);
  Assert.Equal("ACCESS.NATS.UNDECLARED_RESOURCE",proof.FirstFailureReceipts[0].DiagnosticCode);Assert.Contains(proof.FirstFailureReceipts,r=>r.DiagnosticCode=="ACCESS.ADMISSION.CLOSED");
  Assert.Equal(before.TotalChecks,after.TotalChecks);Assert.Equal(before.OriginalReceipts,after.OriginalReceipts);Assert.False(proof.CompleteNormalEffectCoverageClaimed);Assert.False(proof.FinancialAuthorityInferred);
 }
 [Fact]public void Genuine_failure_receipts_and_counters_are_bounded_without_claiming_complete_coverage()
 {
  using var access=new CaseAccessSession(new(1,new(Guid.NewGuid(),1,1,new('a',64),new('b',64)),[new("nats-application","connect","nats://127.0.0.1:14222/original")]),()=>{});
  for(var i=0;i<40;i++)access.Reject("nats-resource","unknown-"+i,"observe","ACCESS.TEST.DENIED");
  var proof=FinancialStartupAccessFailure.Capture(access);Assert.Equal(40,proof.FailureReceiptCount);Assert.Equal(40,proof.FailureCounterCount);Assert.Equal(32,proof.FirstFailureReceipts.Length);Assert.Equal(32,proof.FailureCounters.Length);Assert.True(proof.FailureReceiptsTruncated);Assert.True(proof.FailureCountersTruncated);Assert.False(proof.CompleteNormalEffectCoverageClaimed);
 }
}
