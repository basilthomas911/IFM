using System.Security.Cryptography;
using System.Text.Json;
using Ifm.SnapshotNativeFeedOwner;
using Ifm.SnapshotNativeFeedDriver;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
namespace Ifm.SnapshotNativeMappingProbe;
public static class NativeMappingRecipeAuthor
{
 public static string Write(string directory)
 {
  directory=Path.GetFullPath(directory);if(Directory.Exists(directory))throw new IOException("Fresh recipe directory required");Directory.CreateDirectory(directory);var closure=Path.Combine(directory,"controller");Directory.CreateDirectory(closure);
  foreach(var binaryPath in Directory.EnumerateFiles(AppContext.BaseDirectory))File.Copy(binaryPath,Path.Combine(closure,Path.GetFileName(binaryPath)),false);
  var repo=Environment.CurrentDirectory;var mutable=Path.Combine(directory,"owned-mutable");Directory.CreateDirectory(mutable);
  var run=Guid.NewGuid();var initial=new DateTimeOffset(2026,11,3,23,0,0,TimeSpan.Zero);var clock=new ReplayTimeProvider(initial,new(run,1),64);
  var input=Path.Combine(repo,".artifacts/sp16/owned-native-composition-v1-20261220T013610470824Z");
  var archive=Pin(Path.Combine(input,"inputs/source.dbn"));var native=Pin(Path.Combine(input,"native/ifm-backtesting-market-data-sessions.exe"));var definitions=Pin(Path.Combine(input,"inputs/es-definitions.zst"));var prepared=Pin(Path.Combine(input,"inputs/es-definitions.prepared.jsonl"));
  var sourceId=Hash(JsonSerializer.SerializeToUtf8Bytes(new{Scope="ActualNativeMappingOnly_NoStrategyCase",Run=run,Archive=archive,Definitions=definitions,Native=native}));
  var request=new NativeFeedOwnedRequest(run,1,1,clock.WorkerGenerationId,sourceId,sourceId,new(native.Path,native.Bytes,native.Sha256),new(archive.Path,archive.Bytes,archive.Sha256),"GLBX.MDP3",mutable,new("ES.MBP10",1,10252,1,"ES20261218",new(2026,11,4),250000000,4096,128,10000),initial,new DateTimeOffset(2026,11,4,14,25,0,TimeSpan.Zero).AddMilliseconds(100),new(2026,11,4,14,38,0,TimeSpan.Zero),1048576,4096,4096,"ESZ6",new(definitions.Path,definitions.Bytes,definitions.Sha256),new("GLBX.MDP3",definitions.Sha256,prepared.Path,prepared.Bytes,prepared.Sha256),TimeSpan.FromSeconds(5).Ticks);
  var profilePath=WriteProfile(directory);
  var pins=Directory.EnumerateFiles(closure).Select(Pin).Concat(new[]{archive,native,definitions,prepared}).ToList();
  foreach(var framework in new[]{@"C:\Program Files\dotnet\shared\Microsoft.NETCore.App\11.0.1",@"C:\Program Files\dotnet\shared\Microsoft.AspNetCore.App\11.0.1"})pins.AddRange(Directory.EnumerateFiles(framework).Select(Pin));
  var packet=new NativeMappingInvocation("IFM.SP16.NativeMappingInvocation.v1",request,Pin(profilePath),pins.ToArray(),SnapshotProfileEffects.Create(EsDailyProfile.FeedIntegration,new(128,1048576,100000)),false,false,OwnedNativeMappingSession.EmptyHistoryMode);
  var json=new JsonSerializerOptions{WriteIndented=true};var path=Path.Combine(directory,"invocation.json");File.WriteAllBytes(path,JsonSerializer.SerializeToUtf8Bytes(packet,json));
  var admission=new NativeMappingAdmission("IFM.SP16.NativeMappingAdmission.v2",false,true,"NativeMappingOnly",OwnedNativeMappingSession.RequestSha256(request),false,OwnedNativeMappingSession.EmptyHistoryMode);File.WriteAllBytes(Path.Combine(directory,"root-admission-DRAFT.json"),JsonSerializer.SerializeToUtf8Bytes(admission,json));
  File.WriteAllBytes(Path.Combine(directory,"recipe.json"),JsonSerializer.SerializeToUtf8Bytes(new{Schema="IFM.SP16.NativeMappingOnlyRecipe.v1",RootAdmitted=false,Invocation=Pin(path),Admission=Pin(Path.Combine(directory,"root-admission-DRAFT.json")),Executable=Pin(Path.Combine(closure,"SnapshotNativeMappingProbe.exe")),Output=Path.Combine(mutable,"actual-native-mapping-result.json"),NativeHistoryInitialization=OwnedNativeMappingSession.EmptyHistoryMode,IndicatorHistoryReadiness="NotQualified.NoModel",RequiredRawCheckpoints=new ulong[]{1407,1469,1471},NoActors=true,NoDatabase=true,NoStrategy=true,NoBroker=true,NoFinancialLifecycle=true,ActualNativeInvocations=0},json));return path;
 }
 static string WriteProfile(string directory)
 {
  object Seconds(int n)=>new{value=n,unit="Seconds"};
  var bytes=JsonSerializer.SerializeToUtf8Bytes(new{schemaVersion=1,profileId="SP16.NativeMappingOnly.v1",totalAttemptPhysicalSeconds=240,cleanupReservePhysicalSeconds=60,fixturePreparationBudget=Seconds(60),limits=new{phaseTimeout=Seconds(120),ioTimeout=Seconds(60),noProgressTimeout=Seconds(120),cleanupTimeout=Seconds(40),joinTimeout=Seconds(15),queueItems=4096,queueBytes=67108864L,inFlight=4,processMemoryBytes=4294967296L,databasePoolConnections=4,diskBytes=1073741824L,originalRetentionBytes=536870912L,temporaryBytes=134217728L,freeSpaceReserveBytes=134217728L,pageItems=128,responseBytes=16777216L,consoleLines=100,startupCausalReceiptLimit=10000,defaultCausalReceiptLimit=10000},chart=new{inFlight=1,databaseConnections=1,pagePoints=100,pollPhysicalMilliseconds=1000,maximumCharts=1,maximumSeries=1,pointsPerSeries=100,totalPoints=100,plotBytes=100000L,metadataBytes=10000L}});
  var p=Path.Combine(directory,"physical-profile.json");File.WriteAllBytes(p,bytes);return p;
 }
 static WorkerPinnedFile Pin(string p){p=Path.GetFullPath(p);return new(p,new FileInfo(p).Length,Hash(File.ReadAllBytes(p)));}
 static string Hash(byte[] b)=>Convert.ToHexStringLower(SHA256.HashData(b));
}

