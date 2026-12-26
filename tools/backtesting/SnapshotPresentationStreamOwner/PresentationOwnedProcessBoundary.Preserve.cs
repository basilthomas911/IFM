using Ifm.SnapshotNormalQualification;
using System.Text.Json;
using Ifm.SnapshotControllerProbe;
using TomasAI.IFM.Application.Backtesting.CaseControl;
using TomasAI.IFM.Application.Backtesting.CaseResources;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
namespace Ifm.SnapshotPresentationStreamOwner;
public sealed partial class PresentationOwnedProcessBoundary
{
 async Task<CaseResourceRetirementEvidence> PreserveAsync(ControlAttemptAddress at,Child child,CancellationToken token)
 {
  var final=WorkerV2Files.ReadJson<PrivateSnapshotObservationResult>(Path.Combine(child.Protocol,"actual-after-join.json"),component.Manifest.MaximumArtifactBytes);
  var initial=WorkerV2Files.ReadJson<PrivateSnapshotObservationResult>(Path.Combine(child.Protocol,"owned-initial-baseline.json"),component.Manifest.MaximumArtifactBytes);
  var directory=Path.Combine(resources.RuntimeRoot,"preserved",at.RunId.ToString("N"));CaseOwnedResourceBackend.EnsurePrivateDirectory(directory);
  var files=new List<CaseResourceOriginalPin>();long total=0;
  void Save(string role,string name,object value){token.ThrowIfCancellationRequested();var bytes=JsonSerializer.SerializeToUtf8Bytes(value,WorkerV2Files.Json);if(bytes.LongLength>component.Manifest.MaximumArtifactBytes||(total+=bytes.LongLength)>component.Binding.Resources.OriginalRetentionBytes)throw new InvalidDataException("NORMAL.OWNER.ORIGINAL_RETENTION_BOUND");var path=Path.Combine(directory,name);WorkerV2Files.WriteImmutableBytes(path,bytes);files.Add(new(role,path,bytes.Length,WorkerV2Files.Hash(bytes)));}
  void Copy(string role,string name,string original){token.ThrowIfCancellationRequested();if(new FileInfo(original).Length==0){Save(role,name+".empty.json",new{OriginalPath=original,OriginalBytes=0,OriginalSha256=WorkerV2Files.Hash([]),ObservedEmpty=true});return;}var bytes=WorkerV2Files.Read(original,component.Manifest.MaximumArtifactBytes);if((total+=bytes.LongLength)>component.Binding.Resources.OriginalRetentionBytes)throw new InvalidDataException("NORMAL.OWNER.ORIGINAL_RETENTION_BOUND");var path=Path.Combine(directory,name);WorkerV2Files.WriteImmutableBytes(path,bytes);files.Add(new(role,path,bytes.Length,WorkerV2Files.Hash(bytes)));}
  var diagnostic=Path.Combine(child.Protocol,"presentation-query-primary-diagnostics.json");if(File.Exists(diagnostic))Copy("WorkerFinalization","presentation-query-primary-diagnostics.json",diagnostic);
  Save("StrategyAuditSource","actual-source.json",new{final.SourceEvents,final.Tables,final.SchemaSha256,final.SequencesSha256,final.Diagnostics});
  Save("StrategyReadModels","actual-readmodels.json",new{final.Evaluations,final.ReadModelsComplete,final.AuditSourceComplete,final.State});
  Save("StrategyAuditSource","actual-database-observation.json",final);Save("StrategyAuditSource","actual-database-baseline.json",initial);
  Save("EffectAudit","actual-effect-proof.json",new CaseNonFinancialEffectProof(1,at.RunId,at.Generation,at.SubmittedRequestSha256,child.Plan.TargetRegistrySha256,component.Binding.ManifestSha256,false,false,0,final.HasFinancialEffects||!final.NoFinancialMutation||final.HasUnclassifiedRows?1:0,initial.FinancialStateSha256,final.FinancialStateSha256));
  if(File.Exists(child.Evidence)){child.Result=WorkerV2Files.ReadJson<NormalAuditInvocationEvidence>(child.Evidence,component.Manifest.MaximumArtifactBytes);Copy("WorkerFinalization","actual-normal-audit-evidence.json",child.Evidence);}
  else Save("WorkerFinalization","actual-no-child-result.json",new{Contract="NormalPresentationNoResult.v1",ChildCreated=child.Process is not null,Joined=child.Process?.HasExited??true,Accepted=false});
  foreach(var name in new[]{"actual-launch.json","query-child-kernel-identity.json","presentation-query-os-exit.json","audit-ready.json","stdout.log","stderr.log","seal.json"})if(File.Exists(Path.Combine(child.Protocol,name)))Copy("WorkerFinalization",name,Path.Combine(child.Protocol,name));
  foreach(var name in new[]{"actual-source-import-restore.json","source-import-launch-intent.json","source-import-actual-launch.json","actual-imported-source-before-query.json","import-restore-stdout.log","import-restore-stderr.log","native-launch-intent.json","native-actual-spawn.json","native-kernel-identity.json","native-actual-launch.json","native-actual-exit.json","native-stdout.log","native-stderr.log","normal-query-network-readiness.json","actual-recorded-metadata-import.json","actual-projection-lag-original.json","actual-projection-original-restored.json"})if(File.Exists(Path.Combine(child.Protocol,name)))Copy("WorkerFinalization",name,Path.Combine(child.Protocol,name));
  var native=Path.Combine(child.Protocol,"native-output");
  if(Directory.Exists(native))
  {
   WorkerV2Files.RequireSafePath(native);var nativeFiles=Directory.GetFiles(native);long nativeBytes=0;
   if(nativeFiles.Length>18||Directory.GetDirectories(native).Length!=0)throw new InvalidDataException("PRESENTATION.NATIVE.PRESERVATION_ROSTER_BOUND");
   foreach(var file in nativeFiles.Order(StringComparer.Ordinal)){WorkerV2Files.RequireSafePath(file);var name=Path.GetFileName(file);if(name!="native-stream-receipt.json"&&name!="native-stream-receipt.json.tmp"&&!System.Text.RegularExpressions.Regex.IsMatch(name,"^actual-normal-stream-(0[1-9]|1[0-6])\\.json(\\.tmp)?$"))throw new InvalidDataException("PRESENTATION.NATIVE.UNKNOWN_ORIGINAL");if(new FileInfo(file).Length>1048576||(nativeBytes+=new FileInfo(file).Length)>8388608)throw new InvalidDataException("PRESENTATION.NATIVE.ORIGINAL_BYTE_BOUND");Copy("WorkerFinalization","native-"+name,file);}
  }
  var uiLogs=Path.Combine(child.Protocol,"native-localappdata","TomasAI","IFM","UI.Rust.eGui","Logs");
  if(Directory.Exists(uiLogs)){WorkerV2Files.RequireSafePath(uiLogs);var logs=Directory.GetFiles(uiLogs);if(logs.Length>5||Directory.GetDirectories(uiLogs).Length!=0)throw new InvalidDataException("PRESENTATION.NATIVE.UI_LOG_ROSTER_BOUND");long logBytes=0;foreach(var file in logs.Order(StringComparer.Ordinal)){WorkerV2Files.RequireSafePath(file);var name=Path.GetFileName(file);if(!System.Text.RegularExpressions.Regex.IsMatch(name,"^ui-errors\\.jsonl(\\.[1-4])?$"))throw new InvalidDataException("PRESENTATION.NATIVE.UNKNOWN_UI_LOG");var size=new FileInfo(file).Length;if(size>5242880||(logBytes+=size)>26214400)throw new InvalidDataException("PRESENTATION.NATIVE.UI_LOG_BYTE_BOUND");Copy("WorkerFinalization","native-"+name,file);}}
  Save("WorkerFinalization","actual-admission-closed-and-joined.json",new{Contract="NormalPresentationFinalCut.v1",at.RunId,at.Generation,Closed=child.Closed,Joined=child.Process?.HasExited??true,StrategyEvaluated=false,FinancialLifecycleExecuted=false,SqlStatementCount=(long?)null,SqlStatementCountStatus="NotInstrumented"});
  var manifest=new CaseResourcePreservationManifest(2,at.RunId,at.Generation,at.SubmittedRequestSha256,child.Plan.TargetRegistrySha256,true,child.Process?.HasExited??true,false,[],files.ToArray());
  var path=Path.Combine(directory,"preservation-manifest.json");WorkerV2Files.WriteImmutable(path,manifest);await Task.CompletedTask;return new(path,Pin(path).Sha256);
 }
}

