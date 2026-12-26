using System.Text.Json.Nodes;
using TomasAI.IFM.Application.Backtesting.CaseControl;
using TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
namespace Ifm.SnapshotControllerProbe;
internal static partial class PrivateControllerRun
{
 static async Task<int> RunOwnedAsync(SnapshotBootstrapAdmission gate,string ownerPath,string evidencePath,SnapshotRuntimeProfileBinding binding,EsDailySnapshotCase authored,EsDailyCanonicalLimits limits,SnapshotPreflightArtifacts artifacts,ControllerPackages packages)
 {
  await using var environment=new PrivateControllerEnvironment(ownerPath,evidencePath,binding,authored,limits,artifacts,gate.ControllerEvidencePolicy);
  using var budgets=new SnapshotControlSupervision(environment.ControlRoot,[new(artifacts.Case.Sha256,binding.Manifest.Resources)],gate.AdministrativeResources,()=>environment.Store.RequireCurrent(environment.Lease));
  environment.BudgetOwner=a=>ControllerBudgetOwners.Resolve(budgets,a);
  var apphost=packages.Worker.Manifest.Files.Single(p=>Path.GetFileName(p.Path)=="SnapshotWorker.exe");
  var materializer=new SnapshotWorkerLaunchFactory(environment.ControlRoot,environment.Store,environment.Lease,environment.Inventory,budgets,limits,_=>new(artifacts,apphost),environment.PrepareAsync,environment.ResetAsync);
  var boundary=new SnapshotProcessWorkerBoundary(environment.Store,environment.Lease,materializer,limits,a=>budgets.Find(a.RunId,a.Generation)?.Owner??throw new InvalidDataException("Missing original controller budget"),environment.Credentials,environment.VerifyFinalizationAsync);
  var capability=Guid.NewGuid().ToString("N");
  var controller=new CaseController(environment.Store,environment.Lease,new SnapshotCasePreflight((_,_)=>Task.FromResult(artifacts),limits),boundary,new LocalAuthorization(capability),new(TimeSpan.FromSeconds(binding.Resources.TotalSeconds),TimeSpan.FromSeconds(binding.Resources.CleanupSeconds)),supervision:budgets);
  using var physical=new CancellationTokenSource(TimeSpan.FromSeconds(binding.Resources.TotalSeconds+binding.Resources.CleanupSeconds));
  try{return await DriveAsync(controller,materializer,budgets,environment,gate,artifacts,capability,physical.Token);}finally{environment.StopResourceMonitoring();}
 }
 sealed class LocalAuthorization(string capability):ICaseControlAuthorization
 {
  public ValueTask AuthorizeAsync(string supplied,ControlPermission permission,CancellationToken token){token.ThrowIfCancellationRequested();if(supplied!=capability||!Enum.IsDefined(permission))throw new UnauthorizedAccessException("Controller capability mismatch");return ValueTask.CompletedTask;}
 }
}
