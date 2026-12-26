using Ifm.SnapshotNormalQualification;
using System.Text.Json;
using System.Text.Json.Nodes;
using TomasAI.IFM.Application.Backtesting.CaseControl;
using TomasAI.IFM.Application.Backtesting.CaseControl.Persistence;
using TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
namespace Ifm.SnapshotPresentationStreamOwner;
public static partial class PresentationOwnerRunner
{
 public static async Task<int> ExecuteAsync(WorkerPinnedFile admissionPin,WorkerPinnedFile ownerConfiguration,string evidencePath,CancellationToken token,bool qualifyExecutePrefixOnly=false)
 {
  var a=PresentationComponentValidation.ReadAdmission(admissionPin,!qualifyExecutePrefixOnly);
  using var ownerPackage=new SnapshotConsumedPackage(a.OwnerPackage,PresentationComponentProfile.ProfileId);using var childPackage=new SnapshotConsumedPackage(a.ChildPackage,PresentationComponentProfile.ProfileId);
  foreach(var assembly in new[]{typeof(PresentationOwnerRunner).Assembly,typeof(CaseController).Assembly,typeof(VersionedControlStore).Assembly,typeof(TomasAI.IFM.Application.Backtesting.CaseResources.CaseOwnedResourceBackend).Assembly,typeof(SnapshotControlSupervision).Assembly})ownerPackage.RequireLoadedOwner(assembly);
  ownerPackage.RequireLoadedOwner(System.Reflection.Assembly.GetEntryAssembly()!);
  var profile=PresentationComponentProfile.Read(a.ComponentProfile);var sources=NormalAuditSourceArtifactReader.Read(a.SourceArtifact,a.InputRoot,profile.SourceProfile);
  profile.ValidateNativeSubject(sources.ExpectedCase);
  if(qualifyExecutePrefixOnly){Console.WriteLine(JsonSerializer.Serialize(new{Contract="NormalPresentationActualExecutePrefixQualification.v1",ActualExecuteBranch=true,StoppedBeforeControlStoreAndResources=true,a.RootAdmitted,OwnerFiles=ownerPackage.Manifest.Files.Length,ChildFiles=childPackage.Manifest.Files.Length,ProfileId=profile.Binding.Manifest.ProfileId,Sources=sources.Sources.Length,InfrastructureStarted=false,StrategyEvaluated=false}));return 0;}
  WorkerV2Files.Verify(ownerConfiguration);var configuration=WorkerV2Files.ReadJson<JsonObject>(ownerConfiguration.Path,65536);var root=configuration["ComponentRoot"]!.GetValue<string>();WorkerV2Files.Within(root,evidencePath);
  if(File.Exists(evidencePath))throw new IOException("NORMAL.OWNER.NEW_EVIDENCE_REQUIRED");var controlRoot=Path.Combine(root,"normal-controller");if(Directory.Exists(controlRoot))throw new IOException("NORMAL.OWNER.NEW_NAMESPACE_REQUIRED");
  var h=WorkerV2Files.Hash(System.Text.Encoding.UTF8.GetBytes("Explicit empty inventory for newly created normal audit component namespace only"));
  var inventory=LegacyControlInventory.Parse(JsonSerializer.SerializeToUtf8Bytes(new{schema="IFM.Backtesting.LegacyControlInventory.v1",version=1,scope="NewNormalAuditComponent_NoHistoricalInventoryClaim",coverage="Complete",exportRevision="NormalPresentationOwner.v1",sourceSchemaSha256=h,sourceSnapshotSha256=h,writerAdmissionClosed=true,operations=Array.Empty<object>()}));
  var store=VersionedControlStore.Open(controlRoot,inventory);using var lease=store.AcquireOwner(Guid.NewGuid(),0);
  await using var resources=new PresentationW04Resources(ownerConfiguration,store,lease,profile,a.Infrastructure);
  using var budgets=new SnapshotControlSupervision(controlRoot,[new(sources.Artifact.ExpectedCase.Sha256,profile.Manifest.Resources)],a.AdministrativeResources,()=>store.RequireCurrent(lease));
  resources.BindAdministrativeMonitoring(budgets);
  await using var boundary=new PresentationOwnedProcessBoundary(controlRoot,store,lease,inventory,budgets,resources,a,profile);
  var capability=Guid.NewGuid().ToString("N");var controller=new CaseController(store,lease,new PresentationOwnedPreflight(a,profile),boundary,new LocalAuthorization(capability),new(TimeSpan.FromSeconds(profile.Binding.Resources.TotalSeconds),TimeSpan.FromSeconds(profile.Binding.Resources.CleanupSeconds)),supervision:budgets);
  using var requestedStop=CancellationTokenSource.CreateLinkedTokenSource(token);
  await using var stopWatch=TimeProvider.System.CreateTimer(_=>{if(File.Exists(Path.Combine(root,"normal-owner-stop.request")))requestedStop.Cancel();},null,TimeSpan.Zero,TimeSpan.FromMilliseconds(100));
  return await DriveAsync(controller,boundary,budgets,resources,a,profile,sources,ownerPackage,childPackage,capability,evidencePath,requestedStop.Token);
 }
 sealed class LocalAuthorization(string token):ICaseControlAuthorization
 {public ValueTask AuthorizeAsync(string supplied,ControlPermission permission,CancellationToken cancellation){cancellation.ThrowIfCancellationRequested();if(supplied!=token||!Enum.IsDefined(permission))throw new UnauthorizedAccessException();return ValueTask.CompletedTask;}}
}
