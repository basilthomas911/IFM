using System.Security.Cryptography;
using System.Text.Json.Nodes;
using TomasAI.IFM.Application.Backtesting.CaseSupervision;
using TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;

public sealed class OriginalBudgetTests
{
 static SnapshotControlSupervision Provider(string root)
 {
  var repo=new DirectoryInfo(AppContext.BaseDirectory);
  while(repo is not null&&!Directory.Exists(Path.Combine(repo.FullName,"TomasAI.IFM.Application.Backtesting.CaseSupervision")))repo=repo.Parent;
  var path=Path.Combine(repo!.FullName,".artifacts/sp16/native-mapping-owned-recipe-v9/physical-profile.json");
  var bytes=File.ReadAllBytes(path);var pin=new WorkerPinnedFile(path,bytes.Length,Convert.ToHexStringLower(SHA256.HashData(bytes)));
  return new(root,[new(new('a',64),pin)],pin,()=>{});
 }
 [Fact] public async Task Bound_source_and_retirement_share_original_anchor_without_replacing_source_owner()
 {
  var root=Path.Combine(Path.GetTempPath(),"ifm-source-budget-"+Guid.NewGuid().ToString("N"));
  using var provider=Provider(root);var hash=new string('a',64);var run=Guid.NewGuid();
  var source=provider.BeginValidation(Guid.NewGuid(),hash,new JsonObject{{"schemaVersion",2},{"caseSha256",hash}},DateTimeOffset.UtcNow);
  provider.BindRun(source,run,1);var original=source.Identity;
  Assert.Same(source,provider.Find(run,1));source.Owner.SealAdmission("SOURCE.JOURNAL.COMPONENT_END");Assert.True(await source.Owner.JoinAsync(CancellationToken.None));
  var op=Guid.NewGuid();var reset=provider.BeginAdministrativeReset(op,hash,run,1);
  Assert.Equal(original,source.Identity);Assert.Same(source,provider.Find(run,1));Assert.NotSame(source.Owner,reset.Owner);
  Assert.Equal(original.ProfileSha256,reset.Identity.ProfileSha256);Assert.Equal(run,reset.Identity.RunId);Assert.Equal(1,reset.Identity.Generation);
  Assert.Same(reset,provider.BeginAdministrativeReset(op,hash,run,1));Assert.True(await reset.Owner.JoinAsync(CancellationToken.None));
 }
 [Fact] public void Unbound_retirement_remains_rejected()
 {
  using var provider=Provider(Path.Combine(Path.GetTempPath(),"ifm-unbound-budget-"+Guid.NewGuid().ToString("N")));
  var failure=Assert.Throws<SupervisionException>(()=>provider.BeginAdministrativeReset(Guid.NewGuid(),new('a',64),Guid.NewGuid(),1));
  Assert.Contains("SUPERVISION.RUN_NOT_BOUND",failure.Message);
 }
}
