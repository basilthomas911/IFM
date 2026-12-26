using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using TomasAI.IFM.Application.Backtesting.CaseControl.WorkerBridge;
namespace TomasAI.IFM.Application.Backtesting.CaseResources;
public sealed partial class CaseOwnedResourceBackend
{
 string SystemAccount=>"IFM_SYS_"+authority.Profile.InfrastructureInstance;
 string SystemUser=>"ifm_sys_"+authority.Profile.InfrastructureInstance;
 async Task SystemReloadAsync(Action fence,CancellationToken token)
 {
  RequireOwnedNatsProcess();var destination="nats://127.0.0.1:14222/"+SystemAccount;var secret=await ReadRequiredSecretAsync(Path.Combine(InfrastructureRoot,"system.secret"),fence,token);
  Access("nats-control",destination,"Connect",fence);using var tcp=new TcpClient();await tcp.ConnectAsync(IPAddress.Loopback,14222,token);fence();var stream=tcp.GetStream();var info=await ReadProtocolLineAsync(stream,token);fence();if(!info.StartsWith("INFO ",StringComparison.Ordinal)||JsonNode.Parse(info[5..])!["server_id"]?.GetValue<string>()!=infrastructureIdentity!.ServerId)throw new InvalidDataException("RESOURCE.NATS.CONTROL_SERVER_CHANGED");
  var inbox="_INBOX.IFM."+Guid.NewGuid().ToString("N");var subject="$SYS.REQ.SERVER."+infrastructureIdentity.ServerId+".RELOAD";
  Access("nats-control",destination,"Subscribe",fence);Access("nats-control",destination,"Publish",fence);var commands="CONNECT "+JsonSerializer.Serialize(new{user=SystemUser,pass=secret,verbose=false,pedantic=true})+"\r\nSUB "+inbox+" 1\r\nUNSUB 1 1\r\nPUB "+subject+" "+inbox+" 2\r\n{}\r\nPING\r\n";await stream.WriteAsync(Encoding.UTF8.GetBytes(commands),token);fence();
  for(var count=0;count<8;count++)
  {
   var line=await ReadProtocolLineAsync(stream,token);fence();if(line=="PING"){await stream.WriteAsync("PONG\r\n"u8.ToArray(),token);fence();continue;}if(line=="PONG"||line=="+OK")continue;if(line.StartsWith("INFO ",StringComparison.Ordinal)){if(JsonNode.Parse(line[5..])!["server_id"]?.GetValue<string>()!=infrastructureIdentity.ServerId)throw new InvalidDataException("RESOURCE.NATS.CONTROL_SERVER_CHANGED");continue;}if(line.StartsWith("-ERR",StringComparison.Ordinal))throw new UnauthorizedAccessException("RESOURCE.NATS.CONTROL_AUTHORIZATION");var size=ControlMessageBytes(line,inbox);var bytes=new byte[size+2];await stream.ReadExactlyAsync(bytes,token);fence();if(bytes[^2]!=13||bytes[^1]!=10)throw new InvalidDataException("RESOURCE.NATS.CONTROL_REPLY_END");var body=JsonNode.Parse(bytes.AsSpan(0,size))!;if(body["error"] is not null||body["server"]?["id"]?.GetValue<string>()!=infrastructureIdentity.ServerId)throw new InvalidDataException("RESOURCE.NATS.RELOAD_NOT_CONFIRMED");return;
  }
  throw new InvalidDataException("RESOURCE.NATS.CONTROL_REPLY_MISSING");
 }
 internal static int ControlMessageBytes(string line,string inbox)
 {
  var parts=line.Split(' ');if(parts.Length is not(4 or 5)||parts[0]!="MSG"||parts[1]!=inbox||parts[2]!="1"||!int.TryParse(parts[^1],out var size)||size is <2 or >65536)throw new InvalidDataException("RESOURCE.NATS.CONTROL_REPLY_FRAME");return size;
 }
 static async Task<string> ReadProtocolLineAsync(NetworkStream input,CancellationToken token)
 {
  var one=new byte[1];using var buffer=new MemoryStream();while(buffer.Length<65536){var count=await input.ReadAsync(one,token);if(count==0)throw new EndOfStreamException("RESOURCE.NATS.PROTOCOL_EOF");if(one[0]==10){var bytes=buffer.ToArray();if(bytes.Length==0||bytes[^1]!=13)throw new InvalidDataException("RESOURCE.NATS.PROTOCOL_LINE");return Encoding.UTF8.GetString(bytes,0,bytes.Length-1);}buffer.WriteByte(one[0]);}throw new InvalidDataException("RESOURCE.NATS.PROTOCOL_BOUND");
 }
 async Task StopWindowsConsoleAsync()
 {
  RequireOwnedNatsProcess();using var deadline=new CancellationTokenSource(options.PhysicalTimeout);var token=deadline.Token;
  var executable=Path.GetFullPath(options.ConsoleSignalExecutable);var name=Path.GetFileNameWithoutExtension(executable);var directory=Path.GetDirectoryName(executable)!;
  if(options.ConsoleSignalClosedDependencies.Length!=3||!WorkerBridgeFiles.IsHash(options.ConsoleSignalExecutableSha256))throw new InvalidDataException("RESOURCE.NATS.CONSOLE_HELPER_CLOSED_PACKAGE");
  var names=new[]{name+".dll",name+".runtimeconfig.json",name+".deps.json"};
  foreach(var expected in names)
  {
   var pin=options.ConsoleSignalClosedDependencies.SingleOrDefault(p=>Path.GetFullPath(p.Path)==Path.Combine(directory,expected))??throw new InvalidDataException("RESOURCE.NATS.CONSOLE_HELPER_DEPENDENCY");WorkerBridgeFiles.RequireNoLinks(pin.Path);options.AuthorizeInfrastructureCleanupAccess("nats-process",pin.Path,"Read");await using var file=new FileStream(pin.Path,FileMode.Open,FileAccess.Read,FileShare.Read,65536,FileOptions.Asynchronous);if(pin.Bytes is <1 or >16777216||file.Length!=pin.Bytes||Convert.ToHexStringLower(await SHA256.HashDataAsync(file,token))!=pin.Sha256)throw new InvalidDataException("RESOURCE.NATS.CONSOLE_HELPER_DEPENDENCY_PIN");
  }
  WorkerBridgeFiles.RequireNoLinks(executable);options.AuthorizeInfrastructureCleanupAccess("nats-process",executable,"Read");if(Hash(await File.ReadAllBytesAsync(executable,token))!=options.ConsoleSignalExecutableSha256)throw new InvalidDataException("RESOURCE.NATS.CONSOLE_HELPER_EXECUTABLE_PIN");RequireOwnedNatsProcess();
  options.AuthorizeInfrastructureCleanupAccess("nats-process",executable,"Provision");var start=new ProcessStartInfo(executable){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true,WorkingDirectory=directory};start.Environment.Clear();foreach(var key in new[]{"SystemRoot","WINDIR"})if(Environment.GetEnvironmentVariable(key) is{} value)start.Environment[key]=value;start.Environment["PATH"]=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"System32");start.Environment["TEMP"]=Path.Combine(InfrastructureRoot,"runtime-temp");start.Environment["TMP"]=start.Environment["TEMP"];
  foreach(var arg in new[]{infrastructureIdentity!.ProcessId.ToString(),infrastructureIdentity.StartedUtcTicks.ToString(),infrastructureIdentity.ExecutablePath,infrastructureIdentity.ExecutableSha256})start.ArgumentList.Add(arg);
  using var helper=Process.Start(start)??throw new IOException("RESOURCE.NATS.CONSOLE_HELPER_START");var started=helper.StartTime.ToUniversalTime().Ticks;var stdout=helper.StandardOutput.ReadToEndAsync();var stderr=helper.StandardError.ReadToEndAsync();try{await helper.WaitForExitAsync(token);}catch{if(!helper.HasExited){helper.Kill();await helper.WaitForExitAsync(CancellationToken.None);}await Task.WhenAll(stdout,stderr);throw;}await Task.WhenAll(stdout,stderr);if(helper.ExitCode!=0)throw new IOException("RESOURCE.NATS.GRACEFUL_CONSOLE_JOIN_FAILED:"+helper.ExitCode);await natsProcess!.WaitForExitAsync(token);
  var path=Path.Combine(InfrastructureRoot,"console-join-"+infrastructureIdentity.ProcessId+"-"+infrastructureIdentity.StartedUtcTicks+".json");WorkerBridgeFiles.RequireNoLinks(path);options.AuthorizeInfrastructureCleanupAccess("owned-file",path,"Write");await WorkerBridgeFiles.WriteImmutableAsync(path,new{Version=2,InfrastructureInstance=authority.Profile.InfrastructureInstance,NatsProcessId=infrastructureIdentity.ProcessId,NatsStartedUtcTicks=infrastructureIdentity.StartedUtcTicks,NatsServerId=infrastructureIdentity.ServerId,HelperProcessId=helper.Id,HelperStartedUtcTicks=started,HelperExecutableSha256=options.ConsoleSignalExecutableSha256,HelperJoined=true,NatsJoined=true,Graceful=true,Forced=false},CancellationToken.None);
 }
}
