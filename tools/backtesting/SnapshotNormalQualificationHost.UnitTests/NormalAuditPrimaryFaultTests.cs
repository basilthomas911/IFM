using System.Collections.Immutable;
using Ifm.SnapshotNormalQualification;
using Microsoft.Extensions.Logging;
using TomasAI.IFM.Application.Backtesting.CaseSupervision;
using TomasAI.IFM.Application.Storage.EventSourceDb;
public sealed class NormalAuditPrimaryFaultTests
{
 sealed class Faulting(Exception error):IPostgresEventTransaction
 {
  public int Calls;public Task<T> ExecuteAsync<T>(Func<EnlistedEventTransaction,CancellationToken,Task<T>> f,CancellationToken t=default){Calls++;return Task.FromException<T>(error);}
  public Task<T> ExecuteOnceAsync<T>(Func<EnlistedEventTransaction,CancellationToken,Task<T>> f,CancellationToken t=default)=>ExecuteAsync(f,t);
  public Task<T> ExecuteReadOnlySnapshotAsync<T>(Func<EnlistedEventTransaction,CancellationToken,Task<T>> f,CancellationToken t=default)=>ExecuteAsync(f,t);
 }
 static AttemptSupervisor Owner(){var p=NormalTransportGuardTests.Resources();var t=TimeProvider.System;return new(p,AttemptBudgetIdentity.Create(Guid.NewGuid(),new('b',64),t.GetUtcNow(),p,t).BindRun(Guid.NewGuid(),1),_=>{},t);}
 [Fact]public async Task Actual_physical_failure_is_retained_before_supervisor_masks_later_admission()
 {
  using var owner=Owner();var diagnostic=new NormalAuditOperationDiagnostics();var expected=new InvalidDataException("CONTROLLED_FIRST_DATABASE_FAULT");var raw=new Faulting(expected);var tx=new NormalAuditDiagnosticPostgres(raw,diagnostic);
  await Assert.ThrowsAnyAsync<Exception>(()=>owner.RunIoAsync(ct=>tx.ExecuteOnceAsync((_,_)=>Task.FromResult(1),ct)));
  Assert.Throws<SupervisionException>(()=>owner.RequireAdmission());Assert.True(await owner.JoinAsync());Assert.True(owner.Snapshot().CompletedFaultedEffects>0);
  var first=Assert.Single(diagnostic.Snapshot().Faults);Assert.Equal("Postgres.ExecuteOnce",first.Operation);Assert.Equal(expected.Message,first.Message);Assert.Equal(1,raw.Calls);
 }
 [Theory][InlineData(0,"Postgres.Execute")][InlineData(1,"Postgres.ExecuteOnce")][InlineData(2,"Postgres.ReadOnly")]
 public async Task Raw_owner_exception_is_not_retried_or_replaced(int kind,string operation)
 {
  var error=new IOException("CONTROLLED_RAW_FAILURE");var raw=new Faulting(error);var diagnostics=new NormalAuditOperationDiagnostics();var tx=new NormalAuditDiagnosticPostgres(raw,diagnostics);
  Task<int> Call()=>kind switch{0=>tx.ExecuteAsync((_,_)=>Task.FromResult(1)),1=>tx.ExecuteOnceAsync((_,_)=>Task.FromResult(1)),_=>tx.ExecuteReadOnlySnapshotAsync((_,_)=>Task.FromResult(1))};
  var actual=await Assert.ThrowsAsync<IOException>(Call);Assert.Same(error,actual);Assert.Equal(1,raw.Calls);Assert.Equal(operation,Assert.Single(diagnostics.Snapshot().Faults).Operation);
 }
 [Fact]public void Diagnostic_is_bounded_preserves_first_cause_and_redacts_secret_assignments()
 {
  var d=new NormalAuditOperationDiagnostics();for(var i=0;i<20;i++)d.Record("Controlled."+i,new IOException("password=never_record; "+new string('x',3000)));
  var s=d.Snapshot();Assert.Equal(16,s.Faults.Length);Assert.Equal(4,s.Overflow);Assert.Equal("Controlled.0",s.Faults[0].Operation);Assert.All(s.Faults,v=>{Assert.DoesNotContain("never_record",v.Message);Assert.True(v.Message.Length<=2048);});
 }
 [Fact]public void Actual_root_logger_retains_exception_without_invoking_unbounded_state_formatter()
 {
  var d=new NormalAuditOperationDiagnostics();var log=d.Logger("Controlled");log.Log(LogLevel.Error,new EventId(7),new object(),new IOException("original"),(_,_)=>throw new Exception("formatter must not execute"));Assert.Equal("original",Assert.Single(d.Snapshot().Faults).Message);
 }
 [Fact]public async Task First_source_diagnostic_can_never_be_classified_as_full_audit_success()
 {
  using var owner=Owner();var joined=await owner.JoinAsync();var audit=new NormalAuditOwningEvidence(ImmutableArray<NormalAuditSourceEvidence>.Empty,true,true,0,"Diagnostic.FirstSourceOnly.NotAcceptance",null,null);
  var evidence=new NormalAuditInvocationEvidence("NormalAuditInvocationEvidence.v1","DiagnosticFirstSourceFinished_NotAcceptance",audit,owner.Snapshot(),joined,null,false,false,"test-only");Assert.False(NormalAuditInvocationRunner.Successful(evidence));
 }
}
