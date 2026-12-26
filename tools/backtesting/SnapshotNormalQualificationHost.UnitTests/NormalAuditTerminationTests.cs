using Ifm.SnapshotNormalQualification;
using TomasAI.IFM.Application.Backtesting.CaseSupervision;
public sealed class NormalAuditTerminationTests
{
 static AttemptSupervisor Owner()
 {
  var profile=NormalTransportGuardTests.Resources();var time=TimeProvider.System;var now=time.GetUtcNow();
  return new(profile,new(Guid.NewGuid(),new string('b',64),now,now.AddSeconds(profile.TotalSeconds),profile.Sha256,Guid.NewGuid(),1,time.GetTimestamp(),time.TimestampFrequency),_=>{},time);
 }
 [Fact]public async Task RealSupervisorFailureCannotBeRelabeledSuccessAfterSuccessfulJoin()
 {
  using var owner=Owner();owner.FailResource("CONTROLLED.FAILURE");var joined=await owner.JoinAsync();
  Assert.True(joined);Assert.NotNull(owner.Snapshot().Failure);Assert.False(NormalAuditInvocationRunner.CleanTermination(owner.Snapshot(),joined));
 }
 [Fact]public async Task RealJoinedFaultedEffectCannotBeRelabeledSuccess()
 {
  using var owner=Owner();var fault=Task.FromException(new InvalidOperationException("controlled"));owner.TrackEstablishedEffect(fault);var joined=await owner.JoinAsync();
  Assert.True(joined);Assert.True(owner.Snapshot().CompletedFaultedEffects>0);Assert.False(NormalAuditInvocationRunner.CleanTermination(owner.Snapshot(),joined));
 }
 [Fact]public async Task CleanEmptyComponentOwnerIsDistinguishedFromSuccessfulNormalAudit()
 {
  using var owner=Owner();var joined=await owner.JoinAsync();Assert.True(NormalAuditInvocationRunner.CleanTermination(owner.Snapshot(),joined));
  var evidence=new NormalAuditInvocationEvidence("NormalAuditInvocationEvidence.v1","notrun",null,owner.Snapshot(),joined,null,false,false,"test");Assert.False(NormalAuditInvocationRunner.Successful(evidence));
 }
}
