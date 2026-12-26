using System.Security.Cryptography;
using TomasAI.IFM.Application.Backtesting.CaseAccess;
using TomasAI.IFM.Application.MarketData.Rust.Replay;
public sealed class NativeModuleAccessTests
{
 [Fact] public void Exact_pinned_module_opens_empty_epoch_and_unknown_module_is_denied()
 {
  var repo=Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,"../../../../../"));
  var path=Path.Combine(repo,".artifacts/w13/packages/w03-worker-integration-v3/native/ifm_market_data_native.dll");
  var bytes=File.ReadAllBytes(path);var sha=Convert.ToHexStringLower(SHA256.HashData(bytes));var h=new string('a',64);
  var session=new CaseAccessSession(new(1,new(Guid.NewGuid(),1,1,h,h),[new("native-library","read",path,Bytes:bytes.LongLength,Sha256:sha)]),()=>{});
  NormalEffectAccess.Install(session);AppContext.SetSwitch("IFM.Harness.RequireEffectAudit",true);
  using(var epoch=new NativeReplayEpoch(path,sha,Guid.NewGuid(),new(2026,11,4),new(2026,11,4,14,0,0,TimeSpan.Zero))){Assert.NotEqual(Guid.Empty,epoch.Generation);}
  Assert.Throws<CaseAccessException>(()=>new NativeReplayEpoch(path+".foreign",sha,Guid.NewGuid(),new(2026,11,4),new(2026,11,4,14,0,0,TimeSpan.Zero)));
  Assert.Contains(session.Snapshot().Counters,c=>c.Observed>0&&c.Capability=="native-library");
  Assert.False(session.Snapshot().CompleteNormalEffectCoverage);
 }
}
