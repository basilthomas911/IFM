using System.Diagnostics;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text.Json;
using System.Net.Sockets;
using System.Text;
using Npgsql;
using NATS.Client.Core;

internal sealed partial class BacktestingResidentFinancialResources
{
 async Task RequireOwnedInfrastructureAsync(CancellationToken token)
 {
  if(Hash(profile.DockerExecutablePath)!=profile.DockerExecutableSha256||Hash(profile.NatsConfigurationPath)!=expectedNatsHash)throw new InvalidDataException("BACKTEST.RESOURCES.INFRASTRUCTURE_PIN_CHANGED");
  await RequireContainerAsync(profile.PostgresContainerId,profile.PostgresContainerName,"5432/tcp","64082",token).ConfigureAwait(false);
  await RequireContainerAsync(profile.NatsContainerId,profile.NatsContainerName,"4222/tcp","14223",token).ConfigureAwait(false);
  using var deadline=CancellationTokenSource.CreateLinkedTokenSource(token);deadline.CancelAfter(TimeSpan.FromSeconds(5));
  using var socket=new TcpClient();await socket.ConnectAsync("127.0.0.1",14223,deadline.Token).ConfigureAwait(false);
  using var reader=new StreamReader(socket.GetStream(),Encoding.UTF8,false,4096);
  var info=await reader.ReadLineAsync(deadline.Token).ConfigureAwait(false);
  if(info is null||info.Length>65536||!info.StartsWith("INFO ",StringComparison.Ordinal))throw new InvalidDataException("BACKTEST.RESOURCES.NATS_INFO_REQUIRED");
  using var identity=JsonDocument.Parse(info[5..]);if(identity.RootElement.GetProperty("server_id").GetString()!=profile.NatsServerId)throw new InvalidDataException("BACKTEST.RESOURCES.NATS_SERVER_IDENTITY_CHANGED");
 }
 async Task RequireContainerAsync(string id,string name,string port,string expectedPort,CancellationToken token)
 {
  using var d=JsonDocument.Parse(await DockerAsync(["inspect",id],token).ConfigureAwait(false));var container=d.RootElement[0];
  if(container.GetProperty("Id").GetString()!=id||container.GetProperty("Name").GetString()!="/"+name||!container.GetProperty("State").GetProperty("Running").GetBoolean()||
   !container.GetProperty("NetworkSettings").GetProperty("Ports").GetProperty(port).EnumerateArray().Any(p=>p.GetProperty("HostIp").GetString()=="127.0.0.1"&&p.GetProperty("HostPort").GetString()==expectedPort))throw new InvalidDataException("BACKTEST.RESOURCES.EXACT_OWNED_CONTAINER_REQUIRED");
  if(port=="4222/tcp"&&!container.GetProperty("Mounts").EnumerateArray().Any(m=>m.GetProperty("Destination").GetString()=="/etc/nats/nats.conf"&&string.Equals(m.GetProperty("Source").GetString(),profile.NatsConfigurationPath,StringComparison.OrdinalIgnoreCase)))throw new InvalidDataException("BACKTEST.RESOURCES.NATS_CONFIGURATION_BIND_REQUIRED");
 }
 async Task<string> DockerAsync(string[] args,CancellationToken token,string? standardInput=null)
 {
  var start=new ProcessStartInfo(profile.DockerExecutablePath){UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=standardInput is not null,RedirectStandardOutput=true,RedirectStandardError=true};foreach(var arg in args)start.ArgumentList.Add(arg);
  using var deadline=CancellationTokenSource.CreateLinkedTokenSource(token);deadline.CancelAfter(TimeSpan.FromSeconds(15));
  using var child=Process.Start(start)??throw new InvalidOperationException("BACKTEST.RESOURCES.HELPER_START_FAILED");var output=child.StandardOutput.ReadToEndAsync(deadline.Token);var error=child.StandardError.ReadToEndAsync(deadline.Token);
  if(standardInput is not null){await child.StandardInput.WriteAsync(standardInput.AsMemory(),deadline.Token).ConfigureAwait(false);child.StandardInput.Close();}
  await child.WaitForExitAsync(deadline.Token).ConfigureAwait(false);
  var text=await output.ConfigureAwait(false);_ = await error.ConfigureAwait(false);if(child.ExitCode!=0)throw new InvalidOperationException("BACKTEST.RESOURCES.OWNED_HELPER_FAILED");return text;
 }
 static async Task AuthenticateRunAsync(string principal,string password,CancellationToken token)
 {
  // HUP is asynchronous. Authenticate the new account before normal graph startup; no actor or stream is started here.
  for(var attempt=0;attempt<5;attempt++){
   token.ThrowIfCancellationRequested();
   try{await using var probe=new NatsConnection(new NatsOpts{Url="nats://127.0.0.1:14223",Name="IFM.Backtesting.ResourceAdmission",AuthOpts=new(){Username=principal,Password=password},ConnectTimeout=TimeSpan.FromSeconds(1),MaxReconnectRetry=0});
    await probe.ConnectAsync().AsTask().WaitAsync(token).ConfigureAwait(false);await probe.PingAsync(token).ConfigureAwait(false);return;
   }catch(Exception error)when(attempt<4&&error is not OperationCanceledException){await Task.Delay(100,token).ConfigureAwait(false);}
  }
 }
 static async Task ExecuteAsync(NpgsqlConnection db,string sql,CancellationToken token){await using var command=new NpgsqlCommand(sql,db);await command.ExecuteNonQueryAsync(token).ConfigureAwait(false);}
 static string Quote(string value)=>"\""+value.Replace("\"","\"\"",StringComparison.Ordinal)+"\"";
 static string Literal(string value)=>"'"+value.Replace("'","''",StringComparison.Ordinal)+"'";
 static string Hash(string path)=>Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(path)));
 static T Read<T>(string path){var f=new FileInfo(path);if(!f.Exists||f.Length is <1 or >1048576||(f.Attributes&FileAttributes.ReparsePoint)!=0)throw new InvalidDataException("BACKTEST.RESOURCES.PRIVATE_FILE_REQUIRED");return JsonSerializer.Deserialize<T>(File.ReadAllBytes(path),new JsonSerializerOptions{PropertyNameCaseInsensitive=true})??throw new InvalidDataException("BACKTEST.RESOURCES.PRIVATE_FILE_REQUIRED");}
 static (string User,string Password) Credentials(string path){using var d=Read<JsonDocument>(path);string? user=null,password=null;foreach(var p in d.RootElement.EnumerateObject()){if(p.Name.Equals("userid",StringComparison.OrdinalIgnoreCase)||p.Name.Equals("username",StringComparison.OrdinalIgnoreCase))user=p.Value.GetString();if(p.Name.Equals("password",StringComparison.OrdinalIgnoreCase))password=p.Value.GetString();}return !string.IsNullOrWhiteSpace(user)&&!string.IsNullOrWhiteSpace(password)?(user,password):throw new InvalidDataException("BACKTEST.RESOURCES.PRIVATE_CREDENTIAL_REQUIRED");}
 static void WriteImmutable(string path,object value){using var stream=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.Read);JsonSerializer.Serialize(stream,value);stream.Flush(true);}
 static void EnsurePrivateDirectory(string path){if(!OperatingSystem.IsWindows())throw new PlatformNotSupportedException("BACKTEST.RESOURCES.WINDOWS_PRIVATE_DIRECTORY_REQUIRED");Directory.CreateDirectory(path);var acl=new DirectorySecurity();acl.SetAccessRuleProtection(true,false);foreach(var sid in new[]{WindowsIdentity.GetCurrent().User!,new SecurityIdentifier("S-1-5-18")})acl.AddAccessRule(new FileSystemAccessRule(sid,FileSystemRights.FullControl,InheritanceFlags.ContainerInherit|InheritanceFlags.ObjectInherit,PropagationFlags.None,AccessControlType.Allow));new DirectoryInfo(path).SetAccessControl(acl);}
}
