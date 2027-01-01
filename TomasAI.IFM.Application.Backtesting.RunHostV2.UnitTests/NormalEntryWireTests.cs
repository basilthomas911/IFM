using System.Diagnostics;
using System.Text.Json;
using TomasAI.IFM.Application.Backtesting.RunHost;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
namespace TomasAI.IFM.Application.Backtesting.RunHostV2.UnitTests;
public sealed class NormalEntryWireTests
{
 [Fact] public async Task SameNormalExecutableRunsGenuineV2KernelWireWithoutStartingApplicationOrNativeReplay()
 {
  using var f=new WorkerKernelTests.Fixture();var assembly=typeof(ReplayWorkerRun).Assembly.Location;var bytes=File.ReadAllBytes(assembly);
  f.Invocation=f.Invocation with{WorkerAssembly=new(assembly,bytes.LongLength,WorkerV2Files.Hash(bytes))};f.SaveInvocation();
  var dotnet=Environment.GetEnvironmentVariable("DOTNET_HOST_PATH")??"dotnet";
  var start=new ProcessStartInfo(dotnet){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};start.ArgumentList.Add(assembly);start.ArgumentList.Add("--backtesting-worker-v2");start.ArgumentList.Add(f.InvocationPath);
  using var process=Process.Start(start)??throw new InvalidOperationException("Fixture launch failed");
  var stdout=process.StandardOutput.ReadToEndAsync();var stderr=process.StandardError.ReadToEndAsync();
  try
  {
   var readyPath=Path.Combine(f.Invocation.ProtocolDirectory,"startup-ready.json");using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(15));
   while(!File.Exists(readyPath)){if(process.HasExited)throw new InvalidOperationException("Protocol entry failed: "+await stderr);await Task.Delay(20,timeout.Token);}
   var ready=WorkerV2Files.ReadJson<WorkerV2Reply>(readyPath);Assert.Equal("ProtocolReady",ready.Status);Assert.False(ready.NormalApplicationStarted);Assert.False(ready.NormalApplicationJoined);Assert.NotNull(ready.ReadinessEvidenceSha256);
   Assert.Equal(WorkerV2Files.Hash(WorkerV2Files.Read(Path.Combine(f.Invocation.ProtocolDirectory,"protocol-readiness.json"))),ready.ReadinessEvidenceSha256);
   var operation=Guid.NewGuid();var command=new WorkerV2Command(2,f.Attempt.RunId,1,f.Lease.ControllerId,f.Lease.Epoch,operation,WorkerV2CommandKind.Shutdown,f.Attempt.SubmittedRequestSha256,f.Attempt.ResolvedCaseSha256,WorkerV2Files.Hash(WorkerV2Files.Read(f.Invocation.CapabilityFile)));
   WorkerV2Files.WriteImmutable(Path.Combine(f.Invocation.ProtocolDirectory,"commands",operation.ToString("N")+".json"),command);
   await process.WaitForExitAsync(timeout.Token);Assert.Equal(0,process.ExitCode);var exited=WorkerV2Files.ReadJson<WorkerV2Reply>(Path.Combine(f.Invocation.ProtocolDirectory,"worker-exit.json"));
   Assert.Equal("Joined",exited.Status);Assert.False(exited.NormalApplicationStarted);Assert.False(exited.NormalApplicationJoined);Assert.Null(exited.FinancialEvidenceSha256);Assert.False(exited.BusinessAdmissionEstablished);
  }
  finally{if(!process.HasExited){process.Kill(true);await process.WaitForExitAsync();}await stdout;await stderr;}
 }
}
