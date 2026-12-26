using System.Diagnostics;
using System.Reflection;
using System.Security.Cryptography;
using Ifm.SnapshotNormalQualification;
using TomasAI.IFM.Application.Backtesting.CaseResources;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
public sealed class FastExitHelperIdentityTests
{
 static string Image=>@"C:\Users\basil\.codex\worktrees\ifm-snapshot-sp02\ifm\.artifacts\blocker-resolution\tools\postgresql-18.7-1\server\pgsql\bin\pg_dump.exe";
 static WorkerPinnedFile Pin()=>new(Image,new FileInfo(Image).Length,Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(Image))));
 static CaseResourceBackendOptions Options(Action<CaseOwnedProcessIdentity> receive)=>new(){PostgresAdministratorConnectionString="",ExpectedPostgresSystemIdentifier="",PrivateInfrastructureRoot="",ExpectedPostgresDataDirectory="",InfrastructureMarkerPath="",InfrastructureMarkerSha256="",PostgresHbaFile="",InitialPostgresHbaSha256="",PostgresDumpExecutable=Image,PostgresDumpExecutableSha256=Pin().Sha256,PostgresRestoreExecutable="",PostgresRestoreExecutableSha256="",NatsExecutable="",NatsExecutableSha256="",ConsoleSignalExecutable="",ConsoleSignalExecutableSha256="",ConsoleSignalClosedDependencies=[],AuthorizeAccess=(_,_,_)=>{},AuthorizeInfrastructureCleanupAccess=(_,_,_)=>{},SuperviseInfrastructureProcess=_=>throw new Exception("Not admitted"),SuperviseOwnedHelperIdentity=receive};
 [Fact] public async Task ActualFastExitedHelperRetainsExactBackendLaunchIdentityWithoutMainModuleRead()
 {
  var pin=Pin();using var process=Process.Start(new ProcessStartInfo(Image,"--version"){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true})!;var started=process.StartTime.ToUniversalTime().Ticks;
  using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(5));await process.WaitForExitAsync(timeout.Token);Assert.Equal(0,process.ExitCode);
  CaseOwnedProcessIdentity? received=null;await using var backend=new CaseOwnedResourceBackend(null!,null!,Options(i=>{NormalAuditHelperObservation.Validate(i,[pin]);received=i;}));
  using var lease=(IDisposable)typeof(CaseOwnedResourceBackend).GetMethod("TrackHelper",BindingFlags.Instance|BindingFlags.NonPublic)!.Invoke(backend,[process,Image,pin.Sha256])!;
  Assert.NotNull(received);Assert.Equal(process.Id,received.ProcessId);Assert.Equal(started,received.StartedUtcTicks);Assert.Equal(pin.Sha256,received.ExecutableSha256);Assert.False(received.RequiredAlive);Assert.True(process.HasExited);
 }
 [Fact] public void AlteredHelperImageCannotUseOptionalExitToBypassExactPin()
 {var p=Pin();Assert.Throws<InvalidDataException>(()=>NormalAuditHelperObservation.Validate(new(1,1,p.Path,new('a',64),false),[p]));}
 [Fact] public void OptionalHelperContractCannotClaimAnInventedRequiredLiveProcess()
 {var p=Pin();Assert.Throws<InvalidDataException>(()=>NormalAuditHelperObservation.Validate(new(1,1,p.Path,p.Sha256,true),[p]));}
}

