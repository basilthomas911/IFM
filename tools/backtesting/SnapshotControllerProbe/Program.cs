using System.Text.Json;
using TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;

namespace Ifm.SnapshotControllerProbe;

internal static class Program
{
 public static async Task<int> Main(string[] args)
 {
  if(args.Length==3&&args[0]=="--qualify-native-sampler")
  {
   var output=Path.GetFullPath(args[2]);if(File.Exists(output))throw new IOException("A new sampler evidence path is required");
   var result=await PrivateControllerEnvironment.QualifyNativeSamplerAsync(args[1]);WorkerV2Files.WriteImmutable(output,result);
   Console.WriteLine(JsonSerializer.Serialize(new{Scope="ActualPrivatePostgresProcessOwnership",Evidence=output,StrategyInvoked=false,FinancialLifecycleExecuted=false}));return 0;
  }
  if(args.Length==3&&args[0]=="--verify-packages")
  {
   using var packages=ControllerPackages.Open(args[1],args[2],false);
   Console.WriteLine(JsonSerializer.Serialize(new{Scope="ActualControllerWorkerPackageContracts",Status="Passed",Profile=packages.ProfileId,ControllerFiles=packages.Controller.Manifest.Files.Length,WorkerFiles=packages.Worker.Manifest.Files.Length,StrategyInvoked=false,FinancialLifecycleExecuted=false}));
   return 0;
  }
  if(args.Length!=5||args[0]!="--run")throw new ArgumentException("--verify-packages <controller-manifest> <worker-manifest> OR --run <bootstrap-admission> <private-owner.json> <case-bundle> <new-evidence.json>");
  return await PrivateControllerRun.ExecuteAsync(args[1],args[2],args[3],args[4]);
 }
}

public sealed record SnapshotBootstrapAdmission(string Schema,WorkerPinnedFile ControllerManifest,WorkerPinnedFile WorkerManifest,
 WorkerPinnedFile Profile,WorkerPinnedFile EffectPolicy,WorkerPinnedFile AdministrativeResources,
 WorkerPinnedFile SupervisionQualification,WorkerPinnedFile ControlQualification,WorkerPinnedFile SharedSourceQualification,
 bool BootstrapQualified,bool FinancialExecutionPermitted=false,WorkerPinnedFile? ControllerEvidencePolicy=null);

public sealed class ControllerPackages:IDisposable
{
 public SnapshotConsumedPackage Controller{get;}public SnapshotConsumedPackage Worker{get;}public string ProfileId=>Worker.Manifest.ProfileId;
 ControllerPackages(WorkerPinnedFile controller,WorkerPinnedFile worker,bool bootstrap)
 {
  var selected=WorkerV2Files.ReadJson<SnapshotConsumedPackageManifest>(worker.Path,16*1024*1024);
  if(selected.ProfileId is not("SnapshotDecision.Runtime.v1" or "StatefulSnapshotSequence.Runtime.v1" or "SnapshotWorkflowResearchComparison.Runtime.v1"))throw new InvalidDataException("SNAPSHOT.CONTROLLER.NONFINANCIAL_PROFILE_REQUIRED");
  var qualification=bootstrap?"BootstrapReady":selected.Qualification;
  if(qualification is not("ComponentOnly" or "BootstrapReady"))throw new InvalidDataException("SNAPSHOT.CONTROLLER.PACKAGE_QUALIFICATION");
  Controller=new(controller,selected.ProfileId,qualification);
  try{
   Worker=new(worker,selected.ProfileId,qualification);
   if(Path.GetFileName(Controller.Manifest.EntryAssembly.Path)!="SnapshotControllerProbe.dll"||Path.GetFileName(Worker.Manifest.EntryAssembly.Path)!="SnapshotWorker.dll")throw new InvalidDataException("SNAPSHOT.CONTROLLER.ROLE_ENTRY");
   Controller.RequireLoadedOwner(typeof(Program).Assembly);
   Controller.RequireLoadedOwner(typeof(SnapshotRuntimeProfiles).Assembly);
   Controller.RequireLoadedOwner(typeof(EsDailySnapshotCase).Assembly);
   Controller.RequireLoadedOwner(typeof(TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Evaluation.EsDailySnapshotWorkflow).Assembly);
   Controller.RequireLoadedOwner(typeof(TomasAI.IFM.Application.Backtesting.CaseControl.CaseController).Assembly);
   Controller.RequireLoadedOwner(typeof(TomasAI.IFM.Application.Backtesting.CaseResources.CaseOwnedResourceBackend).Assembly);
   foreach(var name in new[]{typeof(SnapshotRuntimeProfiles).Assembly.GetName().Name!,typeof(EsDailySnapshotCase).Assembly.GetName().Name!,typeof(TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Evaluation.EsDailySnapshotWorkflow).Assembly.GetName().Name!}){
    if(!Controller.Manifest.AssemblySelection.TryGetValue(name,out var a)||!Worker.Manifest.AssemblySelection.TryGetValue(name,out var b)||WorkerV2Files.Hash(File.ReadAllBytes(a))!=WorkerV2Files.Hash(File.ReadAllBytes(b)))throw new InvalidDataException("SNAPSHOT.CONTROLLER.SHARED_OWNER_MISMATCH:"+name);
   }
  }catch{Worker?.Dispose();Controller.Dispose();throw;}
 }
 public static WorkerPinnedFile Pin(string path)=>new(Path.GetFullPath(path),new FileInfo(path).Length,WorkerV2Files.Hash(File.ReadAllBytes(path)));
 public static ControllerPackages Open(string controller,string worker,bool bootstrap)=>new(Pin(controller),Pin(worker),bootstrap);
 public void Dispose(){Worker.Dispose();Controller.Dispose();}
}
