using TomasAI.IFM.Application.Backtesting.CaseAccess;
using TomasAI.IFM.Application.Backtesting.CaseControl;
using TomasAI.IFM.Application.Backtesting.CaseControl.Persistence;
public sealed partial class SingleAdmissionFenceTests
{
 [Fact]public void One_fresh_begin_check_preserves_both_actuator_fences()
 {using var f=new Fixture();using var access=f.Access();using var lease=access.Begin("owned-file",Path.Combine(f.Root,"output.txt"),"write");Assert.Equal(1,f.Calls);lease.Fence();Assert.Equal(2,f.Calls);lease.Complete();Assert.Equal(3,f.Calls);Assert.Equal(3,ControllerEffectFence.Observe(f.Store).Calls);}
 [Fact]public void Nats_single_policy_fence_does_not_cache_positive_owner_state()
 {using var f=new Fixture();using var access=f.Access();access.RequireNats("nats://127.0.0.1:14222/owned","publish","CASE.owned");Assert.Equal(1,f.Calls);f.Stop();Assert.Throws<CaseControlException>(()=>access.RequireNats("nats://127.0.0.1:14222/owned","publish","CASE.owned"));Assert.Equal(2,f.Calls);}
 [Fact]public void Stop_after_authorization_before_actuator_prevents_real_write()
 {using var f=new Fixture();using var access=f.Access();var path=Path.Combine(f.Root,"output.txt");using var lease=access.Begin("owned-file",path,"write");f.Stop();Assert.Throws<CaseControlException>(()=>{lease.Fence();File.WriteAllText(path,"forbidden");});Assert.False(File.Exists(path));}
 [Fact]public async Task Stop_during_awaited_effect_prevents_positive_completion()
 {
  using var f=new Fixture();using var access=f.Access();var path=Path.Combine(f.Root,"actual.txt");var entered=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);var release=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
  var actual=access.ObserveAsync("owned-file",path,"write",async(_,ct)=>{await File.WriteAllTextAsync(path,"actual",ct);entered.SetResult();await release.Task.WaitAsync(ct);});await entered.Task;f.Stop();release.SetResult();await Assert.ThrowsAsync<CaseControlException>(()=>actual);Assert.Equal("actual",File.ReadAllText(path));Assert.True(access.Snapshot().Faulted);Assert.Contains(access.Snapshot().Counters,c=>c.Failed>0);
 }
 [Fact]public void Lost_owner_keeps_precedence_over_undeclared_destination()
 {using var f=new Fixture();using var access=f.Access();f.Owner.Dispose();Assert.Equal("CONTROL.OWNER.FENCED",Assert.Throws<ControlStoreException>(()=>access.Begin("foreign","postgres://127.0.0.1:15432/foreign","connect")).Code);Assert.Equal("ACCESS.OWNER_FENCED",access.Snapshot().FaultCode);}
 [Fact]public void Pinned_file_keeps_separate_post_hash_owner_check()
 {
  using var f=new Fixture();var path=Path.Combine(f.Root,"pinned.txt");var bytes=System.Text.Encoding.UTF8.GetBytes("original");File.WriteAllBytes(path,bytes);var calls=0;
  using var access=new CaseAccessSession(new(1,new(f.Address.RunId,1,f.Owner.Epoch,f.Address.SubmittedRequestSha256,f.Address.ResolvedCaseSha256),[new("owned-file","read",path,false,bytes.Length,Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(bytes)))]),()=>{calls++;f.Fence.Require(f.Address,"Prepare");});using var lease=access.Begin("owned-file",path,"read");Assert.Equal(2,calls);Assert.Throws<IOException>(()=>File.WriteAllText(path,"tamper"));lease.Fence();Assert.Equal(3,calls);
 }
}
