using TomasAI.IFM.Application.Backtesting.CaseAccess;
using TomasAI.IFM.Framework.TradeBroker.InteractiveBrokers.Emulator.Engine;
public sealed class EmulatorGuardTests
{
 [Fact] public void Actual_checkpoint_flush_atomic_replace_read_and_foreign_denial_are_audited()
 {
  var root=Path.Combine(Path.GetTempPath(),"ifm-w04-emulator-guard-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(root);
  var foreign=Path.Combine(Path.GetTempPath(),"ifm-w04-emulator-foreign-"+Guid.NewGuid().ToString("N"),"ledger.json");var h=new string('a',64);
  using var session=new CaseAccessSession(new(1,new(Guid.NewGuid(),1,1,h,h),[new("owned-file","read",root,true),new("owned-file","write",root,true),new("owned-file","provision",root,true)]),()=>{});
  NormalEffectAccess.Install(session);
  try{
   var path=Path.Combine(root,"ledger.json");
   using(var store=new FileEmulatorLedgerStore(path)){
    Assert.Null(store.Load());session.RequireNoViolations();
    Assert.Contains(session.Snapshot().Counters,c=>c.Mode=="read"&&c.Observed>0&&c.Failed==0);
    store.Save(new(50000m,0,1,[],[],[],[],[]));var loaded=store.Load();Assert.NotNull(loaded);Assert.Equal(50000m,loaded.Cash);
    store.Save(loaded with{Cash=50001m});Assert.Equal(50001m,store.Load()!.Cash);
   }
   Assert.False(File.Exists(path+".new"));Assert.Contains(session.Snapshot().Counters,c=>c.Mode=="write"&&c.Observed>0);
   Assert.Throws<CaseAccessException>(()=>new FileEmulatorLedgerStore(foreign));Assert.False(File.Exists(foreign));
  }finally{Directory.Delete(root,true);}
 }
}
