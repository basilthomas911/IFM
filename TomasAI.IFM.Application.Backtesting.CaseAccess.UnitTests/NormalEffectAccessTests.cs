using TomasAI.IFM.Application.Backtesting.CaseAccess;
public sealed class NormalEffectAccessTests
{
 [Fact] public void Process_subject_default_parity_fail_closed_and_owned_cleanup_have_distinct_outcomes()
 {
  var calls=0;Assert.Equal(7,NormalEffectAccess.Run("fixture","postgres://unused","write",()=>{calls++;return 7;}));Assert.Equal(1,calls);
  AppContext.SetSwitch("IFM.Harness.RequireEffectAudit",true);
  Assert.Throws<CaseAccessException>(()=>NormalEffectAccess.Run("fixture","postgres://unused","write",()=>calls++));Assert.Equal(1,calls);
  AppContext.SetSwitch("IFM.Harness.RequireEffectAudit",false);
  var route="postgres://127.0.0.1:15432/owned/runtime";var subject=new CaseAccessSubject(Guid.NewGuid(),1,1,new string('a',64),new string('b',64));
  var session=new CaseAccessSession(new(1,subject,[new("postgres-application","connect",route),new("postgres-application","write",route)]),()=>{});
  NormalEffectAccess.Install(session);NormalEffectAccess.Run("postgres-application",route,"connect",()=>calls++);session.Seal();
  Assert.Throws<CaseAccessException>(()=>NormalEffectAccess.Run("postgres-application",route,"write",()=>calls++));Assert.Equal(2,calls);
  NormalEffectAccess.Cleanup("Rollback",route,()=>calls++);Assert.Equal(3,calls);
  Assert.Throws<CaseAccessException>(()=>NormalEffectAccess.Cleanup("Commit",route,()=>calls++));
  Assert.Throws<CaseAccessException>(()=>NormalEffectAccess.Cleanup("Rollback",route+"-foreign",()=>calls++));Assert.Equal(3,calls);
  Assert.Contains(session.Snapshot().OriginalReceipts,r=>r.Kind=="CleanupObserved");Assert.False(session.Snapshot().CompleteNormalEffectCoverage);
  Assert.Throws<CaseAccessException>(()=>NormalEffectAccess.Install(new(new(1,subject,[new("fixture","read",route)]),()=>{})));
 }
}
