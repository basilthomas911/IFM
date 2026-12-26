using System.Text.Json;
using System.Collections.Immutable;
using System.Text.Json.Nodes;
using TomasAI.IFM.Application.Backtesting.CaseControl;
using TomasAI.IFM.Application.Backtesting.CaseControl.WorkerBridge;
using TomasAI.IFM.Application.Backtesting.CaseControl.Persistence;
using TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
namespace Ifm.SnapshotControllerProbe;
internal static partial class PrivateControllerRun
{
 public static async Task<int> ExecuteAsync(string admissionPath,string ownerPath,string caseBundle,string evidencePath)
 {
  admissionPath=Path.GetFullPath(admissionPath);caseBundle=Path.GetFullPath(caseBundle);evidencePath=Path.GetFullPath(evidencePath);
  if(File.Exists(evidencePath))throw new IOException("A new controller evidence path is required.");
  var gate=WorkerV2Files.ReadJson<SnapshotBootstrapAdmission>(admissionPath,1048576);
  if(gate.Schema!="IFM.SP11a.BootstrapAdmission.v2"||!gate.BootstrapQualified||gate.FinancialExecutionPermitted)throw new InvalidDataException("SNAPSHOT.CONTROLLER.BOOTSTRAP_ADMISSION_REQUIRED");
  foreach(var pin in new[]{gate.ControllerManifest,gate.WorkerManifest,gate.Profile,gate.EffectPolicy,gate.AdministrativeResources,gate.SupervisionQualification,gate.ControlQualification,gate.SharedSourceQualification})WorkerV2Files.Verify(pin);
  using var packages=ControllerPackages.Open(gate.ControllerManifest.Path,gate.WorkerManifest.Path,true);
  var processPath=Environment.ProcessPath??throw new InvalidDataException("SNAPSHOT.CONTROLLER.APPHOST_REQUIRED");
  if(!packages.Controller.Manifest.Files.Any(p=>Path.GetFullPath(p.Path).Equals(Path.GetFullPath(processPath),StringComparison.OrdinalIgnoreCase)&&Path.GetFileName(p.Path)=="SnapshotControllerProbe.exe"))throw new InvalidDataException("SNAPSHOT.CONTROLLER.APPHOST_NOT_PINNED");
  var casePin=ControllerPackages.Pin(WorkerV2Files.Within(caseBundle,Path.Combine(caseBundle,"case.json")));
  var clockPin=ControllerPackages.Pin(WorkerV2Files.Within(caseBundle,Path.Combine(caseBundle,"clock.json")));
  var authored=JsonSerializer.Deserialize<EsDailySnapshotCase>(WorkerV2Files.Read(casePin.Path,33554432),EsDailySnapshotJson.CreateOptions())??throw new InvalidDataException("SNAPSHOT.CONTROLLER.CASE_NULL");
  if(authored.Profile is not(EsDailyProfile.SnapshotDecision or EsDailyProfile.StatefulSnapshotSequence or EsDailyProfile.SnapshotWorkflowResearchComparison))throw new NotSupportedException("SNAPSHOT.CONTROLLER.DECLARED_NONFINANCIAL_PROFILE_REQUIRED");
  var effect=JsonSerializer.Deserialize<EsDailyEffectPolicy>(WorkerV2Files.Read(gate.EffectPolicy.Path),EsDailySnapshotJson.CreateOptions())??throw new InvalidDataException("SNAPSHOT.CONTROLLER.EFFECT_NULL");
  var declaredProfile=JsonSerializer.Deserialize<SnapshotRuntimeProfileManifest>(WorkerV2Files.Read(gate.Profile.Path,1048576),EsDailySnapshotJson.CreateOptions())??throw new InvalidDataException("SNAPSHOT.CONTROLLER.PROFILE_NULL");
  var limits=ControllerEvidenceGuards.DeclaredTransportLimits(declaredProfile);
  var binding=SnapshotRuntimeProfiles.Resolve(gate.Profile,authored.Profile,effect,limits);
  _=ControllerEvidencePolicy.Load(gate.ControllerEvidencePolicy,binding.Resources);
  if(packages.ProfileId!=binding.Manifest.ProfileId||binding.Capability.AllowFinancialCommit||binding.Manifest.Recipe.RequiresNativeMarketData||binding.Manifest.Recipe.RequiresNats)throw new InvalidDataException("SNAPSHOT.CONTROLLER.PROFILE_NOT_OWNED_NONFINANCIAL");
  var sourceList=Path.Combine(caseBundle,"source-artifacts.json");
  var sources=File.Exists(sourceList)?WorkerV2Files.ReadJson<WorkerPinnedFile[]>(sourceList,1048576).ToImmutableArray():ImmutableArray<WorkerPinnedFile>.Empty;
  foreach(var source in sources)WorkerV2Files.Within(caseBundle,source.Path);
  var artifacts=new SnapshotPreflightArtifacts(casePin,gate.Profile,gate.EffectPolicy,clockPin,gate.WorkerManifest,sources);
  _=SnapshotArtifactAdmission.ValidateAndIdentify(artifacts);
  var observedInputs=authored;
  if(authored.Profile==EsDailyProfile.SnapshotWorkflowResearchComparison){
   var actualInputs=authored.Scenario.SelectMany(item=>SnapshotHistoricalGroupBinding.Resolve(authored,binding,item,reference=>{
    var pin=sources.Single(p=>p.Sha256==reference.ContentSha256);return WorkerV2Files.Read(pin.Path,1048576);
   },limits).Snapshots).ToImmutableArray();
   observedInputs=authored with{Snapshots=actualInputs}; // Observation scope only; the immutable worker case is unchanged.
  }
  return await RunOwnedAsync(gate,ownerPath,evidencePath,binding,observedInputs,limits,artifacts,packages);
 }
}
