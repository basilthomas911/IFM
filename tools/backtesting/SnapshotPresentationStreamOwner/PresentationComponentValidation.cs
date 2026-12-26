using Ifm.SnapshotNormalQualification;
using TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
namespace Ifm.SnapshotPresentationStreamOwner;
public static class PresentationComponentValidation
{
 public static object Validate(WorkerPinnedFile pin)
 {
  var a=ReadAdmission(pin,false);
  foreach(var p in new[]{a.OwnerPackage,a.ChildPackage,a.ComponentProfile,a.SourceArtifact,a.AdministrativeResources,a.PostgresInitializer,a.Infrastructure.Nats,a.Infrastructure.PostgresDump,a.Infrastructure.PostgresRestore,a.Infrastructure.ConsoleSignal}.Concat(a.Infrastructure.ConsoleDependencies))WorkerV2Files.Verify(p);
  using var owner=new SnapshotConsumedPackage(a.OwnerPackage,PresentationComponentProfile.ProfileId);using var child=new SnapshotConsumedPackage(a.ChildPackage,PresentationComponentProfile.ProfileId);
  owner.RequireLoadedOwner(typeof(PresentationComponentValidation).Assembly);owner.RequireLoadedOwner(System.Reflection.Assembly.GetEntryAssembly()!);
  var profile=PresentationComponentProfile.Read(a.ComponentProfile);var source=NormalAuditSourceArtifactReader.Read(a.SourceArtifact,a.InputRoot,profile.SourceProfile);profile.ValidateNativeSubject(source.ExpectedCase);
  return new{Contract="NormalPresentationStaticValidation.v1",ValidatedOnly=true,a.RootAdmitted,OwnerFiles=owner.Manifest.Files.Length,ChildFiles=child.Manifest.Files.Length,SourceEvents=source.Sources.Length,SnapshotInputs=source.ExpectedCase.Snapshots.Length,InfrastructureStarted=false,DatabaseAccessed=false,StrategyEvaluated=false,FinancialPermission=false};
 }
 public static PresentationOwnerAdmission ReadAdmission(WorkerPinnedFile pin,bool requireRootAdmission)
 {
  WorkerV2Files.Verify(pin);var a=WorkerV2Files.ReadJson<PresentationOwnerAdmission>(pin.Path,1048576);RequireAdmission(a,requireRootAdmission);return a;
 }
 public static void RequireAdmission(PresentationOwnerAdmission a,bool requireRootAdmission)
 {
  if(a.Version!=1||a.Contract!="NormalPresentationStreamOwnerAdmission.v1"||a.NormalEnvironment!="Backtesting"||requireRootAdmission&&!a.RootAdmitted)throw new InvalidDataException("PRESENTATION.OWNER.EXACT_ROOT_ADMISSION_REQUIRED");
 }
}
