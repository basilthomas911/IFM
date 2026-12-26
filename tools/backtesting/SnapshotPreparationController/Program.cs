using Ifm.SnapshotPreparationController;
using Ifm.SnapshotNormalQualification;
using System.Security.Cryptography;
using Ifm.SnapshotNormalQualification;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
if(args.Length==3&&args[0]=="--verify-component")
{
 var bytes=WorkerV2Files.Read(Path.GetFullPath(args[1]),1048576);if(WorkerV2Files.Hash(bytes)!=args[2])throw new InvalidDataException("PREPARATION.COMPONENT.ADMISSION_PIN");var a=System.Text.Json.JsonSerializer.Deserialize<PreparationOwnerAdmission>(bytes,WorkerV2Files.Json)!;
 var routes=Ifm.SnapshotPreparedHistoryNormalRoot.PreparedHistoryRequestRoutes.Inspect(new());
 var profile=PreparationComponentProfile.Read(a.ComponentProfile);var input=PreparationInputs.Read(a.SourceArtifact,a.InputRoot,profile);
 using var ownerRole=new TomasAI.IFM.Application.Backtesting.SnapshotRuntime.SnapshotConsumedPackage(a.OwnerPackage,PreparationComponentProfile.ProfileId);using var childRole=new TomasAI.IFM.Application.Backtesting.SnapshotRuntime.SnapshotConsumedPackage(a.ChildPackage,PreparationComponentProfile.ProfileId);ownerRole.RequireLoadedOwner(typeof(PreparationOwnerRunner).Assembly);
 System.Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(new{Contract="PreparationPackageComponent.v1",Passed=true,RootAdmitted=a.RootAdmitted,Profile=profile.Binding.Manifest.ProfileId,Pool=profile.Binding.Resources.DatabaseConnections,SourceRows=input.Recipe.Rows.Length,SelectedMetadataActors=new Ifm.SnapshotPreparedHistoryNormalRoot.PreparedHistoryActorRegistry().ImplementationTypes.Length,VerifiedNormalRequestRoutes=routes.Length,ActualExecution=false,InfrastructureStarted=false,FinancialReady=false}));return 0;
}
if(args.Length!=5||args[0]!="--run"||File.Exists(args[4]))throw new ArgumentException("--run Root-admission.json exactSHA private-PG-owner.json NEW-evidence.json");
WorkerPinnedFile Pin(string p,long max){p=Path.GetFullPath(p);var b=WorkerV2Files.Read(p,max);return new(p,b.Length,Convert.ToHexStringLower(SHA256.HashData(b)));}
var admission=Pin(args[1],1048576);if(admission.Sha256!=args[2])throw new InvalidDataException("NORMAL.OWNER.ADMISSION_PIN");
return await PreparationOwnerRunner.ExecuteAsync(admission,Pin(args[3],65536),Path.GetFullPath(args[4]),CancellationToken.None);
