using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Npgsql;
using TomasAI.IFM.Application.Backtesting.CaseControl;
using TomasAI.IFM.Application.Backtesting.CaseControl.WorkerBridge;
namespace TomasAI.IFM.Application.Backtesting.CaseResources;
/// <summary>Concrete isolated SQL and authenticated NATS resource effects. Never launches the application or seeds financial state.</summary>
public sealed partial class CaseOwnedResourceBackend(CaseResourceReservations reservations,CaseResourceAuthority authority,CaseResourceBackendOptions options):IAsyncDisposable
{
 readonly SemaphoreSlim serial=new(1,1);
 CaseOwnedEndpointSelection? selectedEndpoint;
 readonly object endpointGate=new();
 int PostgresPort=>Endpoints.PostgresPort;int NatsPort=>Endpoints.NatsPort;
 CaseOwnedEndpointSelection Endpoints=>selectedEndpoint??throw new InvalidOperationException("RESOURCE.ENDPOINT.NOT_BOUND");
 string PostgresEndpoint=>"postgres://127.0.0.1:"+PostgresPort.ToString(System.Globalization.CultureInfo.InvariantCulture);
 string NatsEndpoint=>"nats://127.0.0.1:"+NatsPort.ToString(System.Globalization.CultureInfo.InvariantCulture);
 FileStream? infrastructureLease; Process? natsProcess; CaseOwnedNatsIdentity? infrastructureIdentity; bool disposed; bool closing;
 string InfrastructureRoot=>Path.Combine(authority.Profile.ReservationRoot,"nats-infrastructure",authority.Profile.InfrastructureInstance);
 static string Quote(string name)=>"\""+name.Replace("\"","\"\"")+"\"";
 static string Literal(string value)=>"'"+value.Replace("'","''")+"'";
 static string Hash(byte[] bytes)=>Convert.ToHexStringLower(SHA256.HashData(bytes));
 static string ImageSha(string path){using var image=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read,65536,FileOptions.SequentialScan);return Convert.ToHexStringLower(SHA256.HashData(image));}
 string Root(CaseResourceClaim c)=>Path.Combine(authority.Profile.ReservationRoot,"owned-backends",c.NamespaceKey);
 string Marker(CaseResourceClaim c)=>JsonSerializer.Serialize(new{Instance=c.InfrastructureInstance,RunId=c.RunId,Generation=c.Generation,TargetSha256=c.TargetRegistrySha256});
 void Access(string capability,string destination,string mode,Action fence){fence();options.AuthorizeAccess(capability,destination,mode);fence();}
 void ValidateOptions(CaseResourcePlan plan)
 {
  if(closing||disposed)throw new ObjectDisposedException(nameof(CaseOwnedResourceBackend));
  authority.Profile.Require(plan.Bindings);plan.Validate();var declared=CaseOwnedEndpointSelection.From(plan.Bindings);var b=new NpgsqlConnectionStringBuilder(options.PostgresAdministratorConnectionString);
  if(b.Host!="127.0.0.1"||b.Port!=declared.PostgresPort||b.Database!="postgres"||string.IsNullOrWhiteSpace(b.Username)||!ulong.TryParse(options.ExpectedPostgresSystemIdentifier,out _)||(RequiresNats(plan)&&(!Path.IsPathFullyQualified(options.NatsExecutable)||!WorkerBridgeFiles.IsHash(options.NatsExecutableSha256)))||options.AuthorizeAccess is null||options.AuthorizeInfrastructureCleanupAccess is null||options.SuperviseInfrastructureProcess is null||options.PhysicalTimeout<TimeSpan.FromSeconds(1)||options.PhysicalTimeout>TimeSpan.FromMinutes(2))throw new InvalidDataException("RESOURCE.BACKEND.CONFIGURATION");
  lock(endpointGate)selectedEndpoint=CaseOwnedEndpointSelection.Bind(selectedEndpoint,declared);
  RequirePrivateInfrastructure();
  if(RequiresNats(plan)){options.AuthorizeAccess("nats-process",options.NatsExecutable,"Read");WorkerBridgeFiles.RequireNoLinks(options.NatsExecutable);if(ImageSha(options.NatsExecutable)!=options.NatsExecutableSha256)throw new InvalidDataException("RESOURCE.NATS.EXECUTABLE_PIN");}
 }
 NpgsqlConnection Connection(){var b=new NpgsqlConnectionStringBuilder(options.PostgresAdministratorConnectionString){Pooling=false,Timeout=5,CommandTimeout=20,ApplicationName="IFM.CaseResources.OwnedV2"};return new(b.ConnectionString);}
 async Task<string> VerifySqlAsync(NpgsqlConnection db,Action fence,CancellationToken token)
 {
  Access("postgres-admin",PostgresEndpoint+"/postgres/"+new NpgsqlConnectionStringBuilder(options.PostgresAdministratorConnectionString).Username,"Read",fence);await using var cmd=new NpgsqlCommand("SELECT system_identifier::text FROM pg_control_system()",db);var id=(string)(await cmd.ExecuteScalarAsync(token))!;fence();if(id!=options.ExpectedPostgresSystemIdentifier)throw new InvalidDataException("RESOURCE.POSTGRES.SYSTEM_IDENTITY");
  await using var check=new NpgsqlCommand("SELECT current_setting('data_directory'),host(inet_server_addr()),inet_server_port(),current_user,r.rolsuper FROM pg_roles r WHERE r.rolname=current_user",db);Access("postgres-admin",PostgresEndpoint+"/postgres/"+new NpgsqlConnectionStringBuilder(options.PostgresAdministratorConnectionString).Username,"Read",fence);await using var reader=await check.ExecuteReaderAsync(token);fence();if(!await reader.ReadAsync(token))throw new InvalidDataException("RESOURCE.POSTGRES.ADMIN_IDENTITY");fence();if(!Path.GetFullPath(reader.GetString(0)).Equals(Path.GetFullPath(options.ExpectedPostgresDataDirectory),StringComparison.OrdinalIgnoreCase)||reader.GetString(1)!="127.0.0.1"||reader.GetInt32(2)!=PostgresPort||reader.GetString(3)!=new NpgsqlConnectionStringBuilder(options.PostgresAdministratorConnectionString).Username||!reader.GetBoolean(4))throw new InvalidDataException("RESOURCE.POSTGRES.ADMIN_DESTINATION");return id;
 }
 async Task<object?> ScalarAsync(NpgsqlConnection db,string sql,Action fence,CancellationToken token){Access("postgres-admin",PostgresEndpoint+"/postgres/"+new NpgsqlConnectionStringBuilder(options.PostgresAdministratorConnectionString).Username,"Read",fence);await using var command=new NpgsqlCommand(sql,db);var result=await command.ExecuteScalarAsync(token);fence();return result;}
 async Task ExecuteAsync(NpgsqlConnection db,string sql,string destination,Action fence,CancellationToken token){Access("postgres-admin",PostgresEndpoint+"/"+destination+"/"+new NpgsqlConnectionStringBuilder(options.PostgresAdministratorConnectionString).Username,"Write",fence);await using var command=new NpgsqlCommand(sql,db);await command.ExecuteNonQueryAsync(token);fence();}
 async Task ObserveAsync(CaseResourceClaim claim,string root,string step,JsonObject facts,Action fence,CancellationToken token)
 {
  var path=Path.Combine(root,step+".observed.json");Access("owned-file",path,"Write",fence);await WorkerBridgeFiles.WriteImmutableAsync(path,new CaseResourceBackendObservation(2,claim.RunId,claim.Generation,claim.SubmittedRequestSha256,claim.TargetRegistrySha256,step,"Observed",options.ExpectedPostgresSystemIdentifier,facts),token);fence();
 }
 int ConnectionLimit(CaseResourcePlan plan,Action fence)
 {fence();var value=options.RuntimeConnectionLimitForPlan?.Invoke(plan)??options.RuntimeConnectionLimit;fence();if(value is null&&Selection(plan,fence) is not null)throw new InvalidDataException("RESOURCE.PROFILE_SELECTION.CONNECTION_LIMIT_REQUIRED");if(value is <=0 or >65536)throw new InvalidDataException("RESOURCE.POSTGRES.CONNECTION_LIMIT_INVALID");return value??-1;}
 public async Task<CaseResourceBackendReceipt> PrepareAsync(CaseResourcePlan plan,CancellationToken token=default)
 {
  if(retirementOnly)throw new InvalidDataException("RESOURCE.NATS.RECOVERED_RETIREMENT_ONLY");ValidateOptions(plan);await serial.WaitAsync(token);try
  {
   var claim=await reservations.ClaimFreshAsync(plan,token);
   if(File.Exists(Path.Combine(Root(claim),"backend-prepared.receipt.json")))return await AuthenticateAsync(plan,token);
   return await reservations.ObserveOwnedStepAsync(plan,"Prepare",async(fence,ct)=>
   {
    using var timeout=CancellationTokenSource.CreateLinkedTokenSource(ct);timeout.CancelAfter(options.PhysicalTimeout);var cancellation=timeout.Token;var root=Root(claim);var connectionLimit=ConnectionLimit(plan,fence);
    Access("owned-file",root,"Provision",fence);EnsurePrivateDirectory(root);fence();
    var selection=await RequireSelectionAsync(plan,claim,root,fence,cancellation,true);var useNats=selection?.RequiresNats??true;
    var pgPath=Path.Combine(root,"pg.secret");var natsPath=useNats?Path.Combine(root,"nats.secret"):null;
    var pg=await SecretAsync(pgPath,fence,cancellation);var nats=useNats?await SecretAsync(natsPath!,fence,cancellation):null;
    await ObserveAsync(claim,root,"prepare-intent",new(){["markerSha256"]=Hash(Encoding.UTF8.GetBytes(Marker(claim))),["scylla"]="NotSelected.FileReplay"},fence,cancellation);
    await using var db=Connection();Access("postgres-admin",PostgresEndpoint+"/postgres/"+new NpgsqlConnectionStringBuilder(options.PostgresAdministratorConnectionString).Username,"Connect",fence);await db.OpenAsync(cancellation);fence();await VerifySqlAsync(db,fence,cancellation);
    var marker=Marker(claim);var role=Quote(claim.RuntimePrincipal);var database=Quote(claim.PostgresDatabase);
    var existingRole=await ScalarAsync(db,"SELECT json_build_object('marker',shobj_description(oid,'pg_authid'),'unsafe',rolsuper OR rolcreatedb OR rolcreaterole OR rolreplication OR rolbypassrls,'connectionLimit',rolconnlimit)::text FROM pg_roles WHERE rolname="+Literal(claim.RuntimePrincipal),fence,cancellation);
    if(existingRole is not null){if(existingRole is not string text)throw new InvalidDataException("RESOURCE.POSTGRES.FOREIGN_PRINCIPAL");var record=JsonNode.Parse(text)!;if(record["marker"]?.GetValue<string>()!=marker||record["unsafe"]?.GetValue<bool>()!=false||record["connectionLimit"]?.GetValue<int>()!=connectionLimit)throw new InvalidDataException("RESOURCE.POSTGRES.FOREIGN_PRINCIPAL");}
    else
    {
     await ExecuteAsync(db,"BEGIN; CREATE ROLE "+role+" NOLOGIN CONNECTION LIMIT "+connectionLimit.ToString(System.Globalization.CultureInfo.InvariantCulture)+" PASSWORD "+Literal(pg)+" NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION; COMMENT ON ROLE "+role+" IS "+Literal(marker)+"; COMMIT",claim.RuntimePrincipal,fence,cancellation);
    }
    await ObserveAsync(claim,root,"principal-created",new(){["principal"]=claim.RuntimePrincipal,["ownerMarker"]=marker,["connectionLimit"]=connectionLimit},fence,cancellation);
    var existingDb=await ScalarAsync(db,"SELECT json_build_object('marker',shobj_description(d.oid,'pg_database'),'owner',r.rolname)::text FROM pg_database d JOIN pg_roles r ON r.oid=d.datdba WHERE d.datname="+Literal(claim.PostgresDatabase),fence,cancellation);
    if(existingDb is string payload){var owned=JsonNode.Parse(payload)!;if(owned["marker"]?.GetValue<string>()!=marker||owned["owner"]?.GetValue<string>()!=claim.RuntimePrincipal)throw new InvalidDataException("RESOURCE.POSTGRES.FOREIGN_DATABASE");}
    else
    {
     await ExecuteAsync(db,"CREATE DATABASE "+database+" OWNER "+role+" TEMPLATE template0",claim.PostgresDatabase,fence,cancellation);
     // A lost reply before COMMENT is deliberately not adopted on retry: unknown ownership remains blocked.
     await ExecuteAsync(db,"COMMENT ON DATABASE "+database+" IS "+Literal(marker),claim.PostgresDatabase,fence,cancellation);
    }
    await ExecuteAsync(db,"REVOKE ALL ON DATABASE "+database+" FROM PUBLIC; GRANT CONNECT,TEMPORARY ON DATABASE "+database+" TO "+role,claim.PostgresDatabase,fence,cancellation);
    await ObserveAsync(claim,root,"database-created",new(){["database"]=claim.PostgresDatabase,["ownerMarker"]=marker},fence,cancellation);
    CaseOwnedNatsIdentity? natsIdentity=useNats?await PrepareNatsAsync(claim,root,nats!,fence,cancellation):null;
    await ConfigureRuntimeHbaAsync(claim,db,root,fence,cancellation);
    await ExecuteAsync(db,"ALTER ROLE "+role+" LOGIN",claim.RuntimePrincipal,fence,cancellation);
    var runtime=new NpgsqlConnectionStringBuilder{Host="127.0.0.1",Port=PostgresPort,Database=claim.PostgresDatabase,Username=claim.RuntimePrincipal,Password=pg,Pooling=false,Timeout=5};
    await using(var test=new NpgsqlConnection(runtime.ConnectionString)){Access("postgres-runtime",PostgresEndpoint+"/"+claim.PostgresDatabase+"/"+claim.RuntimePrincipal,"Connect",fence);await test.OpenAsync(cancellation);fence();Access("postgres-runtime",PostgresEndpoint+"/"+claim.PostgresDatabase+"/"+claim.RuntimePrincipal,"Read",fence);await using var command=new NpgsqlCommand("SELECT current_database(),current_user,rolsuper,rolcreatedb,rolcreaterole,rolreplication,rolbypassrls,rolconnlimit FROM pg_roles WHERE rolname=current_user",test);await using var check=await command.ExecuteReaderAsync(cancellation);fence();if(!await check.ReadAsync(cancellation))throw new InvalidDataException("RESOURCE.POSTGRES.RUNTIME_ROLE_MISSING");fence();if(check.GetString(0)!=claim.PostgresDatabase||check.GetString(1)!=claim.RuntimePrincipal||Enumerable.Range(2,5).Any(check.GetBoolean)||check.GetInt32(7)!=connectionLimit)throw new InvalidDataException("RESOURCE.POSTGRES.RUNTIME_ESCALATION");}
    var foreign=runtime;foreign.Database="postgres";var rejected=false;try{await using var foreignDb=new NpgsqlConnection(foreign.ConnectionString);Access("postgres-runtime",PostgresEndpoint+"/postgres/"+claim.RuntimePrincipal,"Connect",fence);await foreignDb.OpenAsync(cancellation);fence();}catch(PostgresException e)when(e.SqlState=="28000"){rejected=true;fence();}if(!rejected)throw new InvalidDataException("RESOURCE.POSTGRES.FOREIGN_DATABASE_NOT_REJECTED");
    await ObserveAsync(claim,root,"runtime-authenticated",new(){["database"]=claim.PostgresDatabase,["principal"]=claim.RuntimePrincipal,["natsServerId"]=natsIdentity?.ServerId,["natsDisposition"]=useNats?"Prepared":"NotSelected.Profile"},fence,cancellation);
    var metadata=Path.Combine(root,"generation-metadata.json");Access("owned-file",metadata,"Write",fence);
    await WorkerBridgeFiles.WriteImmutableAsync(metadata,new{Version=1,State="Prepared",Owner=Marker(claim),Secrets=useNats?new Dictionary<string,string>{{"pg",pg},{"nats",nats!}}:new Dictionary<string,string>{{"pg",pg}},SelectedResources=new{Postgres="Prepared",Nats=useNats?"Prepared":"NotSelected.Profile",Scylla="NotSelected.FileReplay"}},cancellation);fence();
    var secretsManifest=Path.Combine(root,"runtime-secret-handles.json");Access("owned-file",secretsManifest,"Write",fence);await WorkerBridgeFiles.WriteImmutableAsync(secretsManifest,new{Version=2,Postgres=pgPath,Nats=natsPath},cancellation);fence();
    var result=new CaseResourceBackendReceipt(2,claim,options.ExpectedPostgresSystemIdentifier,claim.PostgresDatabase,claim.RuntimePrincipal,useNats?claim.NatsAccount:string.Empty,natsIdentity,secretsManifest,metadata,Directory.GetFiles(root,"*.observed.json"));Access("owned-file",Path.Combine(root,"backend-prepared.receipt.json"),"Write",fence);await WorkerBridgeFiles.WriteImmutableAsync(Path.Combine(root,"backend-prepared.receipt.json"),result,cancellation);fence();RememberObservation(claim);return result;
   },token);
  }finally{serial.Release();}
 }
 async Task<string> SecretAsync(string path,Action fence,CancellationToken token)
 {
  if(!File.Exists(path)){Access("owned-file",path,"Provision",fence);WorkerBridgeFiles.CreatePrivateCapability(path);fence();}Access("owned-file",path,"Read",fence);var bytes=await File.ReadAllBytesAsync(path,token);fence();if(bytes.Length!=64||Encoding.ASCII.GetString(bytes).Any(c=>!char.IsAsciiHexDigitLower(c)))throw new InvalidDataException("RESOURCE.SECRET.INVALID");await WorkerBridgeFiles.CapabilityHashAsync(path,token);fence();return Encoding.ASCII.GetString(bytes);
 }

 async Task<string> ReadRequiredSecretAsync(string path,Action fence,CancellationToken token)
 {
  Access("owned-file",path,"Read",fence);WorkerBridgeFiles.RequireNoLinks(path);await WorkerBridgeFiles.CapabilityHashAsync(path,token);fence();var bytes=await File.ReadAllBytesAsync(path,token);fence();return Encoding.ASCII.GetString(bytes);
 }
 public static void EnsurePrivateDirectory(string path)
 {
  WorkerBridgeFiles.RequireNoLinks(path);Directory.CreateDirectory(path);WorkerBridgeFiles.RequireNoLinks(path);
  if(OperatingSystem.IsWindows()){var acl=new DirectorySecurity();acl.SetAccessRuleProtection(true,false);foreach(var sid in new[]{WindowsIdentity.GetCurrent().User!,new SecurityIdentifier(WellKnownSidType.LocalSystemSid,null)})acl.AddAccessRule(new FileSystemAccessRule(sid,FileSystemRights.FullControl,InheritanceFlags.ContainerInherit|InheritanceFlags.ObjectInherit,PropagationFlags.None,AccessControlType.Allow));new DirectoryInfo(path).SetAccessControl(acl);}
  else File.SetUnixFileMode(path,UnixFileMode.UserRead|UnixFileMode.UserWrite|UnixFileMode.UserExecute);
 }
 async Task<CaseOwnedNatsIdentity> PrepareNatsAsync(CaseResourceClaim claim,string root,string secret,Action fence,CancellationToken token)
 {
  var infrastructure=InfrastructureRoot;Access("owned-file",infrastructure,"Provision",fence);EnsurePrivateDirectory(infrastructure);fence();
  if(infrastructureLease is null){Access("owned-file",Path.Combine(infrastructure,"service.lock"),"Provision",fence);infrastructureLease=new FileStream(Path.Combine(infrastructure,"service.lock"),FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);fence();}
  if(disposed)throw new ObjectDisposedException(nameof(CaseOwnedResourceBackend));
  if(natsProcess is null&&IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners().Any(e=>e.Port==NatsPort))throw new InvalidDataException("RESOURCE.NATS.UNKNOWN_EXISTING_LISTENER");
  var accountFile=Path.Combine(infrastructure,claim.NatsAccount+".active.json");var retired=Path.Combine(infrastructure,claim.NatsAccount+".retired.json");WorkerBridgeFiles.RequireNoLinks(retired);if(File.Exists(retired))throw new InvalidDataException("RESOURCE.NATS.RETIRED_ACCOUNT_NEVER_REUSED");
  Access("owned-file",accountFile,"Write",fence);await WorkerBridgeFiles.WriteImmutableAsync(accountFile,new NatsAccountClaim(claim,Path.Combine(root,"nats.secret")),token);fence();
  if(natsProcess is null&&Directory.GetFiles(infrastructure,"*.active.json").Any(p=>p!=accountFile&&!File.Exists(p[..^".active.json".Length]+".retired.json")))throw new InvalidDataException("RESOURCE.NATS.INFRASTRUCTURE_RECOVERY_REQUIRED");
  await WriteNatsConfigurationAsync(fence,token);
  var config=Path.Combine(infrastructure,"nats.conf");var configHash=Hash(await File.ReadAllBytesAsync(config,token));fence();
  if(natsProcess is null)
  {
   if(IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners().Any(e=>e.Port==NatsPort))throw new InvalidDataException("RESOURCE.NATS.UNKNOWN_EXISTING_LISTENER");
   await ObserveAsync(claim,root,"nats-start-intent",new(){["executableSha256"]=options.NatsExecutableSha256,["configSha256"]=configHash},fence,token);
   Access("nats-process",options.NatsExecutable,"Provision",fence);var start=new ProcessStartInfo(options.NatsExecutable){UseShellExecute=false,CreateNoWindow=true,WorkingDirectory=infrastructure};start.ArgumentList.Add("-c");start.ArgumentList.Add(config);
   var temporary=Path.Combine(infrastructure,"runtime-temp");Access("owned-file",temporary,"Provision",fence);EnsurePrivateDirectory(temporary);fence();
   natsProcess=OperatingSystem.IsWindows()?OwnedHiddenNatsConsole.Start(options.NatsExecutable,config,infrastructure):Process.Start(start)??throw new IOException("RESOURCE.NATS.START_FAILED");
   infrastructureIdentity=new(natsProcess.Id,natsProcess.StartTime.ToUniversalTime().Ticks,Path.GetFullPath(options.NatsExecutable),options.NatsExecutableSha256,"",config,configHash);
   // Host owns this infrastructure process, separate from all run workers; every helper/task is awaited.
   try{options.SuperviseInfrastructureProcess(natsProcess);}catch{if(!natsProcess.HasExited){natsProcess.Kill();await natsProcess.WaitForExitAsync(CancellationToken.None);}throw;}
   var started=natsProcess.StartTime.ToUniversalTime().Ticks;fence();
   var server=await AuthenticateNatsAsync(claim.RuntimePrincipal,secret,claim.NatsAccount,fence,token);if(natsProcess.HasExited)throw new InvalidDataException("RESOURCE.NATS.STARTED_PROCESS_EXITED");
   infrastructureIdentity=new(natsProcess.Id,started,Path.GetFullPath(options.NatsExecutable),options.NatsExecutableSha256,server,config,configHash);
   await ObserveAsync(claim,root,"nats-started",new(){["processId"]=natsProcess.Id,["startedUtcTicks"]=started,["serverId"]=server,["configSha256"]=configHash,["infrastructureInstance"]=claim.InfrastructureInstance},fence,token);
  }
  else
  {
   RequireOwnedNatsProcess();await SignalAsync("reload",fence,token);
   var server=await AuthenticateNatsAsync(claim.RuntimePrincipal,secret,claim.NatsAccount,fence,token);if(server!=infrastructureIdentity!.ServerId)throw new InvalidDataException("RESOURCE.NATS.SERVER_CHANGED");
   infrastructureIdentity=infrastructureIdentity with{ConfigSha256=configHash};
   await ObserveAsync(claim,root,"nats-account-authenticated",new(){["serverId"]=server,["account"]=claim.NatsAccount,["configSha256"]=configHash},fence,token);
  }
  await WriteNatsOwnershipAsync(claim.ControllerEpoch,fence,token);
  return infrastructureIdentity!;
 }
 sealed record NatsAccountClaim(CaseResourceClaim Claim,string SecretPath);
 async Task WriteNatsConfigurationAsync(Action fence,CancellationToken token)
 {
  var root=InfrastructureRoot;var accounts=new List<string>();
  foreach(var file in Directory.GetFiles(root,"*.active.json").Order(StringComparer.Ordinal))
  {
   fence();WorkerBridgeFiles.RequireNoLinks(file);var retired=file[..^".active.json".Length]+".retired.json";if(File.Exists(retired))continue;
   Access("owned-file",file,"Read",fence);var data=await WorkerBridgeFiles.ReadAsync<NatsAccountClaim>(file,token);fence();
   if(data.Claim.InfrastructureInstance!=authority.Profile.InfrastructureInstance||Path.GetFileName(file)!=data.Claim.NatsAccount+".active.json"||Path.GetFullPath(data.SecretPath)!=Path.Combine(Root(data.Claim),"nats.secret"))throw new InvalidDataException("RESOURCE.NATS.ACCOUNT_ORIGIN");
   Access("owned-file",data.SecretPath,"Read",fence);await WorkerBridgeFiles.CapabilityHashAsync(data.SecretPath,token);fence();var secret=await File.ReadAllTextAsync(data.SecretPath,token);fence();
   accounts.Add(data.Claim.NatsAccount+" { jetstream: enabled; users: [ { user: "+JsonSerializer.Serialize(data.Claim.RuntimePrincipal)+", password: "+JsonSerializer.Serialize(secret)+" } ] }");
  }
  var systemSecret=await SecretAsync(Path.Combine(root,"system.secret"),fence,token);accounts.Add(SystemAccount+" { users: [ { user: "+JsonSerializer.Serialize(SystemUser)+", password: "+JsonSerializer.Serialize(systemSecret)+" } ] }");
  var config="host: 127.0.0.1\nport: "+NatsPort.ToString(System.Globalization.CultureInfo.InvariantCulture)+"\nsystem_account: "+SystemAccount+"\njetstream { store_dir: "+JsonSerializer.Serialize(Path.Combine(root,"jetstream"))+" }\nlogfile: "+JsonSerializer.Serialize(Path.Combine(root,"nats.log"))+"\nlog_size_limit: 1048576\naccounts { "+string.Join("\n",accounts)+" }\n";
  var path=Path.Combine(root,"nats.conf");var temporary=Path.Combine(root,"nats.conf.new");Access("nats-config",path,"Write",fence);WorkerBridgeFiles.RequireNoLinks(path);WorkerBridgeFiles.RequireNoLinks(temporary);
  await using(var output=new FileStream(temporary,FileMode.Create,FileAccess.Write,FileShare.None,4096,FileOptions.Asynchronous|FileOptions.WriteThrough)){await output.WriteAsync(Encoding.UTF8.GetBytes(config),token);await output.FlushAsync(token);output.Flush(true);}fence();Access("nats-config",path,"Write",fence);File.Move(temporary,path,true);fence();
 }
 void RequireOwnedNatsProcess()
 {
  var identity=infrastructureIdentity??throw new InvalidDataException("RESOURCE.NATS.NO_OBSERVED_OWNER");var p=natsProcess??throw new InvalidDataException("RESOURCE.NATS.NO_OWNED_PROCESS");
  if(p.HasExited||p.Id!=identity.ProcessId||p.StartTime.ToUniversalTime().Ticks!=identity.StartedUtcTicks||Path.GetFullPath(p.MainModule!.FileName)!=identity.ExecutablePath||ImageSha(identity.ExecutablePath)!=identity.ExecutableSha256)throw new InvalidDataException("RESOURCE.NATS.PROCESS_IDENTITY_CHANGED");
 }
 async Task SignalAsync(string signal,Action fence,CancellationToken token)
 {
  if(signal is not("reload" or "stop"))throw new ArgumentException("Fixed owned signals only");RequireOwnedNatsProcess();
  if(OperatingSystem.IsWindows()&&signal=="reload"){await SystemReloadAsync(fence,token);return;}Access("nats-process",options.NatsExecutable,"Provision",fence);
  var start=new ProcessStartInfo(options.NatsExecutable){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};start.ArgumentList.Add("--signal");start.ArgumentList.Add(signal+"="+infrastructureIdentity!.ProcessId);
  using var helper=Process.Start(start)??throw new IOException("RESOURCE.NATS.SIGNAL_START");var stdout=helper.StandardOutput.ReadToEndAsync();var stderr=helper.StandardError.ReadToEndAsync();try{await helper.WaitForExitAsync(token);}catch{if(!helper.HasExited){helper.Kill();await helper.WaitForExitAsync(CancellationToken.None);}await Task.WhenAll(stdout,stderr);throw;}await Task.WhenAll(stdout,stderr);fence();if(helper.ExitCode!=0)throw new IOException("RESOURCE.NATS.SIGNAL_FAILED");
 }
 async Task<string> AuthenticateNatsAsync(string username,string secret,string account,Action fence,CancellationToken token,bool retryRejected=true)
 {
  var expiry=Stopwatch.StartNew();Exception? last=null;
  while(expiry.Elapsed<options.PhysicalTimeout)
  {
   fence();try
   {
    Access("nats-auth",NatsEndpoint+"/"+account,"Connect",fence);using var tcp=new TcpClient();await tcp.ConnectAsync(IPAddress.Loopback,NatsPort,token);fence();using var reader=new StreamReader(tcp.GetStream(),Encoding.UTF8,false,4096,true);var info=await reader.ReadLineAsync(token);fence();if(info is null||info.Length>65536||!info.StartsWith("INFO ",StringComparison.Ordinal))throw new InvalidDataException("RESOURCE.NATS.INFO");var id=JsonNode.Parse(info[5..])!["server_id"]!.GetValue<string>();if(infrastructureIdentity is {ServerId.Length:>0}&&id!=infrastructureIdentity.ServerId)throw new InvalidDataException("RESOURCE.NATS.SERVER_CHANGED");
    Access("nats-auth",NatsEndpoint+"/"+account,"Connect",fence);var command="CONNECT "+JsonSerializer.Serialize(new{user=username,pass=secret,verbose=false,pedantic=true})+"\r\nPING\r\n";await tcp.GetStream().WriteAsync(Encoding.UTF8.GetBytes(command),token);fence();
    for(var i=0;i<4;i++){var line=await reader.ReadLineAsync(token);fence();if(line=="PONG")return id;if(line is null||line.StartsWith("-ERR",StringComparison.Ordinal))throw new UnauthorizedAccessException("RESOURCE.NATS.AUTHENTICATION_REJECTED");}
    throw new InvalidDataException("RESOURCE.NATS.AUTHENTICATION_NO_PONG");
   }
   catch(Exception e)when(e is SocketException or IOException||retryRejected&&e is UnauthorizedAccessException){last=e;await Task.Delay(50,token);fence();}
  }
  throw new IOException("RESOURCE.NATS.AUTHENTICATION_TIMEOUT",last);
 }
 public async ValueTask DisposeAsync()
 {
  await serial.WaitAsync();try{if(disposed)return;closing=true;if(natsProcess is not null&&!natsProcess.HasExited){RequireOwnedNatsProcess();if(OperatingSystem.IsWindows()){await StopWindowsConsoleAsync();}else{var start=new ProcessStartInfo(options.NatsExecutable){UseShellExecute=false,CreateNoWindow=true};start.ArgumentList.Add("--signal");start.ArgumentList.Add("stop="+natsProcess.Id);using var helper=Process.Start(start)??throw new IOException("RESOURCE.NATS.STOP_HELPER_FAILED");await helper.WaitForExitAsync();if(helper.ExitCode!=0)throw new IOException("RESOURCE.NATS.STOP_FAILED");using var deadline=new CancellationTokenSource(options.PhysicalTimeout);await natsProcess.WaitForExitAsync(deadline.Token);}}disposed=true;foreach(var image in observedImages.Values)image.Dispose();observedImages.Clear();natsProcess?.Dispose();infrastructureLease?.Dispose();}finally{serial.Release();}
 }
 void RequirePrivateInfrastructure()
 {
  foreach(var path in new[]{options.PrivateInfrastructureRoot,options.ExpectedPostgresDataDirectory,options.InfrastructureMarkerPath,options.PostgresHbaFile})if(!Path.IsPathFullyQualified(path))throw new InvalidDataException("RESOURCE.INFRASTRUCTURE.ABSOLUTE_ROOT_REQUIRED");
  var root=Path.GetFullPath(options.PrivateInfrastructureRoot);foreach(var path in new[]{options.ExpectedPostgresDataDirectory,options.InfrastructureMarkerPath,options.PostgresHbaFile,authority.Profile.ReservationRoot}){WorkerBridgeFiles.Owned(root,path);WorkerBridgeFiles.RequireNoLinks(path);}
  if(!Path.GetFullPath(options.PostgresHbaFile).Equals(Path.Combine(Path.GetFullPath(options.ExpectedPostgresDataDirectory),"pg_hba.conf"),StringComparison.OrdinalIgnoreCase)||!WorkerBridgeFiles.IsHash(options.InfrastructureMarkerSha256)||!WorkerBridgeFiles.IsHash(options.InitialPostgresHbaSha256))throw new InvalidDataException("RESOURCE.INFRASTRUCTURE.HBA_OR_PIN");
  options.AuthorizeAccess("owned-file",options.InfrastructureMarkerPath,"Read");var bytes=File.ReadAllBytes(options.InfrastructureMarkerPath);if(bytes.Length>65536||Hash(bytes)!=options.InfrastructureMarkerSha256)throw new InvalidDataException("RESOURCE.INFRASTRUCTURE.MARKER_PIN");var marker=JsonNode.Parse(bytes)!;
  if(marker["Version"]?.GetValue<int>()!=2||marker["InfrastructureInstance"]?.GetValue<string>()!=authority.Profile.InfrastructureInstance||marker["PostgresSystemIdentifier"]?.GetValue<string>()!=options.ExpectedPostgresSystemIdentifier||!Path.GetFullPath(marker["PostgresDataDirectory"]!.GetValue<string>()).Equals(Path.GetFullPath(options.ExpectedPostgresDataDirectory),StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("RESOURCE.INFRASTRUCTURE.MARKER_IDENTITY");
 }

 async Task ConfigureRuntimeHbaAsync(CaseResourceClaim claim,NpgsqlConnection db,string root,Action fence,CancellationToken token)
 {
  var baseFile=options.PostgresHbaFile;Access("owned-file",baseFile,"Read",fence);var original=await File.ReadAllBytesAsync(baseFile,token);fence();if(Hash(original)!=options.InitialPostgresHbaSha256)throw new InvalidDataException("RESOURCE.POSTGRES.IMMUTABLE_HBA_CHANGED");
  var text=Encoding.UTF8.GetString(original);if(!text.Split('\n').Select(l=>l.Trim()).Any(l=>l=="include_dir ifm-owned-hba"))throw new InvalidDataException("RESOURCE.POSTGRES.OWNED_HBA_INCLUDE_MISSING");
  var directory=Path.Combine(options.ExpectedPostgresDataDirectory,"ifm-owned-hba");WorkerBridgeFiles.RequireNoLinks(directory);if(!Directory.Exists(directory))throw new InvalidDataException("RESOURCE.POSTGRES.OWNED_HBA_DIRECTORY_MISSING");
  var path=Path.Combine(directory,claim.NamespaceKey+".conf");var rules=Encoding.UTF8.GetBytes("host "+claim.PostgresDatabase+" "+claim.RuntimePrincipal+" 127.0.0.1/32 scram-sha-256\nhost all "+claim.RuntimePrincipal+" 127.0.0.1/32 reject\n");
  Access("owned-file",path,"Write",fence);WorkerBridgeFiles.RequireNoLinks(path);if(File.Exists(path)){var retained=await File.ReadAllBytesAsync(path,token);fence();if(!retained.AsSpan().SequenceEqual(rules))throw new InvalidDataException("RESOURCE.POSTGRES.FOREIGN_HBA_RULE");}else{await using var output=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None,4096,FileOptions.Asynchronous|FileOptions.WriteThrough);await output.WriteAsync(rules,token);await output.FlushAsync(token);output.Flush(true);fence();}
  await ExecuteAsync(db,"SELECT pg_reload_conf()",claim.PostgresDatabase,fence,token);
  var result=await ScalarAsync(db,"SELECT json_build_object('rules',count(*),'errors',count(*) FILTER(WHERE error IS NOT NULL))::text FROM pg_hba_file_rules WHERE file_name="+Literal(path)+" OR file_name="+Literal(path.Replace('\\','/')),fence,token);var observed=JsonNode.Parse((string)result!)!;if(observed["rules"]!.GetValue<int>()!=2||observed["errors"]!.GetValue<int>()!=0)throw new InvalidDataException("RESOURCE.POSTGRES.HBA_NOT_VERIFIED");
  await ObserveAsync(claim,root,"hba-runtime-isolated",new(){["baseSha256"]=options.InitialPostgresHbaSha256,["ruleSha256"]=Hash(rules),["principal"]=claim.RuntimePrincipal},fence,token);
 }

 public async Task<CaseResourceBackendReceipt> AuthenticateAsync(CaseResourcePlan plan,CancellationToken token=default)
 {
  ValidateOptions(plan);return await reservations.ObserveOwnedStepAsync(plan,"Prepare",async(fence,ct)=>
  {
   var connectionLimit=ConnectionLimit(plan,fence);var claim=authority.Require(plan,"Prepare");var root=Root(claim);var selection=await RequireSelectionAsync(plan,claim,root,fence,ct);var useNats=selection?.RequiresNats??true;var path=Path.Combine(root,"backend-prepared.receipt.json");Access("owned-file",path,"Read",fence);var receipt=await WorkerBridgeFiles.ReadAsync<CaseResourceBackendReceipt>(path,ct);fence();if(receipt.Claim!=claim||receipt.PostgresSystemIdentifier!=options.ExpectedPostgresSystemIdentifier||receipt.PostgresDatabase!=claim.PostgresDatabase||receipt.RuntimePrincipal!=claim.RuntimePrincipal||receipt.NatsAccount!=(useNats?claim.NatsAccount:string.Empty)||(!useNats&&receipt.NatsProcessIdentity is not null))throw new InvalidDataException("RESOURCE.AUTHENTICATE.RECEIPT_IDENTITY");
   await using var db=Connection();Access("postgres-admin",PostgresEndpoint+"/postgres/"+new NpgsqlConnectionStringBuilder(options.PostgresAdministratorConnectionString).Username,"Connect",fence);await db.OpenAsync(ct);fence();await VerifySqlAsync(db,fence,ct);var marker=await ScalarAsync(db,"SELECT shobj_description(oid,'pg_database') FROM pg_database WHERE datname="+Literal(claim.PostgresDatabase),fence,ct);if(marker is not string value||value!=Marker(claim))throw new InvalidDataException("RESOURCE.AUTHENTICATE.DATABASE_MARKER");
   var role=await ScalarAsync(db,"SELECT json_build_object('marker',shobj_description(oid,'pg_authid'),'unsafe',rolsuper OR rolcreatedb OR rolcreaterole OR rolreplication OR rolbypassrls,'login',rolcanlogin,'connectionLimit',rolconnlimit)::text FROM pg_roles WHERE rolname="+Literal(claim.RuntimePrincipal),fence,ct);if(role is not string record)throw new InvalidDataException("RESOURCE.AUTHENTICATE.ROLE_MISSING");var roleBody=JsonNode.Parse(record)!;if(roleBody["marker"]?.GetValue<string>()!=Marker(claim)||roleBody["unsafe"]?.GetValue<bool>()!=false||roleBody["login"]?.GetValue<bool>()!=true||roleBody["connectionLimit"]?.GetValue<int>()!=connectionLimit)throw new InvalidDataException("RESOURCE.AUTHENTICATE.ROLE_CHANGED");
   Access("owned-file",options.PostgresHbaFile,"Read",fence);if(Hash(await File.ReadAllBytesAsync(options.PostgresHbaFile,ct))!=options.InitialPostgresHbaSha256)throw new InvalidDataException("RESOURCE.AUTHENTICATE.BASE_HBA_CHANGED");fence();
   var pg=await ReadRequiredSecretAsync(Path.Combine(root,"pg.secret"),fence,ct);var runtime=new NpgsqlConnectionStringBuilder{Host="127.0.0.1",Port=PostgresPort,Database=claim.PostgresDatabase,Username=claim.RuntimePrincipal,Password=pg,Pooling=false,Timeout=5};await using(var test=new NpgsqlConnection(runtime.ConnectionString)){Access("postgres-runtime",PostgresEndpoint+"/"+claim.PostgresDatabase+"/"+claim.RuntimePrincipal,"Connect",fence);await test.OpenAsync(ct);fence();}runtime.Database="postgres";var denied=false;try{Access("postgres-runtime",PostgresEndpoint+"/postgres/"+claim.RuntimePrincipal,"Connect",fence);await using var foreign=new NpgsqlConnection(runtime.ConnectionString);await foreign.OpenAsync(ct);fence();}catch(PostgresException e)when(e.SqlState=="28000"){denied=true;fence();}if(!denied)throw new InvalidDataException("RESOURCE.AUTHENTICATE.FOREIGN_DATABASE_NOT_REJECTED");

   if(useNats){var natsIdentity=RequireNatsIdentity(receipt);RequireOwnedNatsProcess();var secret=await ReadRequiredSecretAsync(Path.Combine(root,"nats.secret"),fence,ct);var server=await AuthenticateNatsAsync(claim.RuntimePrincipal,secret,claim.NatsAccount,fence,ct);if(server!=natsIdentity.ServerId)throw new InvalidDataException("RESOURCE.AUTHENTICATE.NATS_IDENTITY");}RememberObservation(claim);return receipt;
  },token);
 }
 public async Task<CaseResourceBackendObservation> RetireAsync(CaseResourcePlan plan,CaseResourceRetirementEvidence preservation,CancellationToken token=default)
 {
  ValidateOptions(plan);await serial.WaitAsync(token);try{return await reservations.ObserveOwnedStepAsync(plan,"ResetFresh",async(fence,ct)=>
  {
   using var deadline=CancellationTokenSource.CreateLinkedTokenSource(ct);deadline.CancelAfter(options.PhysicalTimeout);var cancellation=deadline.Token;var claim=authority.Require(plan,"ResetFresh");var root=Root(claim);var selection=await RequireSelectionAsync(plan,claim,root,fence,cancellation);var useNats=selection?.RequiresNats??true;
   Access("owned-file",preservation.ManifestPath,"Read",fence);var bytes=await WorkerBridgeFiles.ReadAsync(preservation.ManifestPath,cancellation);fence();if(Hash(bytes)!=preservation.ManifestSha256)throw new InvalidDataException("RESOURCE.RETIRE.PRESERVATION_PIN");var manifest=JsonSerializer.Deserialize<CaseResourcePreservationManifest>(bytes,WorkerBridgeFiles.Json)??throw new InvalidDataException("RESOURCE.RETIRE.PRESERVATION_MISSING");
   if(manifest.Version!=2||manifest.RunId!=claim.RunId||manifest.Generation!=claim.Generation||manifest.RequestSha256!=claim.SubmittedRequestSha256||manifest.TargetRegistrySha256!=claim.TargetRegistrySha256||!manifest.AdmissionClosed||manifest.PendingObligations.Length!=0||manifest.Originals.Length is <1 or >512)throw new InvalidDataException("RESOURCE.RETIRE.PRESERVATION_SUBJECT_OR_CLOSURE");
   var nonFinancial=NonFinancial(selection);var roles=manifest.NoBusinessAdmission?new[]{"NoBusinessAdmission"}:nonFinancial?new[]{"StrategyAuditSource","StrategyReadModels","EffectAudit","WorkerFinalization"}:new[]{"FinancialJournal","FinancialBalances","CapacityAndAuthority","BrokerCheckpoint","RequiredProjections","Subscriptions","WorkerFinalization"};
   if(manifest.NoBusinessAdmission?!authority.IsNoBusinessAdmission(plan):!manifest.WorkerJoined||(!nonFinancial&&!manifest.FinancialReconciled))throw new InvalidDataException("RESOURCE.RETIRE.CLOSURE_NOT_PROVEN");
   if(manifest.Originals.Any(p=>!roles.Contains(p.Role,StringComparer.Ordinal)))throw new InvalidDataException("RESOURCE.RETIRE.UNKNOWN_MATERIAL_ROLE");
   foreach(var role in roles)if(!manifest.Originals.Any(p=>p.Role==role))throw new InvalidDataException("RESOURCE.RETIRE.MATERIAL_ROLE_MISSING:"+role);
   foreach(var pin in manifest.Originals){if(!Path.IsPathFullyQualified(pin.Path)||pin.Bytes is <1 or >536870912||!WorkerBridgeFiles.IsHash(pin.Sha256)||IsBelow(claim.MutableDirectory,pin.Path))throw new InvalidDataException("RESOURCE.RETIRE.MATERIAL_NOT_PRESERVED");WorkerBridgeFiles.Owned(authority.Profile.StateRoot,pin.Path);WorkerBridgeFiles.RequireNoLinks(pin.Path);Access("owned-file",pin.Path,"Read",fence);await using var input=new FileStream(pin.Path,FileMode.Open,FileAccess.Read,FileShare.Read,65536,FileOptions.Asynchronous);if(input.Length!=pin.Bytes||Convert.ToHexStringLower(await SHA256.HashDataAsync(input,cancellation))!=pin.Sha256)throw new InvalidDataException("RESOURCE.RETIRE.MATERIAL_PIN_CHANGED");fence();}
   if(nonFinancial&&!manifest.NoBusinessAdmission){var effect=manifest.Originals.Single(p=>p.Role=="EffectAudit");if(effect.Bytes>65536)throw new InvalidDataException("RESOURCE.RETIRE.EFFECT_PROOF_LIMIT");Access("owned-file",effect.Path,"Read",fence);var proof=await ReadStrictResourceAsync<CaseNonFinancialEffectProof>(effect.Path,cancellation);fence();ValidateNonFinancialProof(proof,claim,selection!);}
   retainedOriginalPaths[(claim.RunId,claim.Generation)]=manifest.Originals.Select(p=>Path.GetFullPath(p.Path)).ToArray();RememberObservation(claim);
   await ObserveAsync(claim,root,"retire-preservation-verified",new(){["manifestSha256"]=preservation.ManifestSha256,["originalFiles"]=manifest.Originals.Length},fence,cancellation);
   await using var db=Connection();Access("postgres-admin",PostgresEndpoint+"/postgres/"+new NpgsqlConnectionStringBuilder(options.PostgresAdministratorConnectionString).Username,"Connect",fence);await db.OpenAsync(cancellation);fence();await VerifySqlAsync(db,fence,cancellation);var marker=Marker(claim);
   var roleMarker=await ScalarAsync(db,"SELECT shobj_description(oid,'pg_authid') FROM pg_roles WHERE rolname="+Literal(claim.RuntimePrincipal),fence,cancellation);
   if(roleMarker is not null&&roleMarker is not string||roleMarker is string rm&&rm!=marker)throw new InvalidDataException("RESOURCE.RETIRE.FOREIGN_ROLE");
   var dbMarker=await ScalarAsync(db,"SELECT json_build_object('marker',shobj_description(d.oid,'pg_database'),'owner',r.rolname)::text FROM pg_database d JOIN pg_roles r ON r.oid=d.datdba WHERE d.datname="+Literal(claim.PostgresDatabase),fence,cancellation);
   if(dbMarker is string text){var record=JsonNode.Parse(text)!;if(record["marker"]?.GetValue<string>()!=marker||record["owner"]?.GetValue<string>()!=claim.RuntimePrincipal||roleMarker is null)throw new InvalidDataException("RESOURCE.RETIRE.FOREIGN_DATABASE");}
   if(useNats){RequireOwnedNatsProcess();if(infrastructureLease is null)throw new InvalidDataException("RESOURCE.NATS.LIFETIME_LEASE_REQUIRED");}
   if(roleMarker is not null)await ExecuteAsync(db,"ALTER ROLE "+Quote(claim.RuntimePrincipal)+" NOLOGIN; SELECT pg_terminate_backend(pid) FROM pg_stat_activity WHERE usename="+Literal(claim.RuntimePrincipal)+" AND pid<>pg_backend_pid()",claim.RuntimePrincipal,fence,cancellation);
   await ObserveAsync(claim,root,"runtime-principal-revoked",new(){["principal"]=claim.RuntimePrincipal},fence,cancellation);
   if(useNats){
   var retired=Path.Combine(InfrastructureRoot,claim.NatsAccount+".retired.json");Access("owned-file",retired,"Write",fence);await WorkerBridgeFiles.WriteImmutableAsync(retired,new{Version=2,RunId=claim.RunId,Generation=claim.Generation,TargetSha256=claim.TargetRegistrySha256},cancellation);fence();await WriteNatsConfigurationAsync(fence,cancellation);
   if(natsProcess is not null&&!natsProcess.HasExited){await SignalAsync("reload",fence,cancellation);var secret=await ReadRequiredSecretAsync(Path.Combine(root,"nats.secret"),fence,cancellation);var rejected=false;var elapsed=Stopwatch.StartNew();while(elapsed.Elapsed<options.PhysicalTimeout&&!rejected){try{await AuthenticateNatsAsync(claim.RuntimePrincipal,secret,claim.NatsAccount,fence,cancellation,false);}catch(UnauthorizedAccessException){rejected=true;}if(!rejected){await Task.Delay(50,cancellation);fence();}}if(!rejected)throw new InvalidDataException("RESOURCE.RETIRE.NATS_AUTHORITY_STILL_ACTIVE");}
   else if(IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners().Any(e=>e.Port==NatsPort))throw new InvalidDataException("RESOURCE.RETIRE.UNKNOWN_NATS_LISTENER");
   await WriteNatsOwnershipAsync(plan.Attempt.OwnerEpoch,fence,cancellation);
   await ObserveAsync(claim,root,"nats-account-revoked",new(){["account"]=claim.NatsAccount,["infrastructureServiceRetained"]=true},fence,cancellation);
   }
   await CaptureCompleteDatabaseAsync(plan,claim,root,db,fence,cancellation);
   if(dbMarker is not null)await ExecuteAsync(db,"DROP DATABASE "+Quote(claim.PostgresDatabase)+" WITH (FORCE)",claim.PostgresDatabase,fence,cancellation);
   if(roleMarker is not null)await ExecuteAsync(db,"DROP ROLE "+Quote(claim.RuntimePrincipal),claim.RuntimePrincipal,fence,cancellation);
   var absence=await ScalarAsync(db,"SELECT json_build_object('databasePresent',EXISTS(SELECT 1 FROM pg_database WHERE datname="+Literal(claim.PostgresDatabase)+"),'principalPresent',EXISTS(SELECT 1 FROM pg_roles WHERE rolname="+Literal(claim.RuntimePrincipal)+"))::text",fence,cancellation);var final=JsonNode.Parse((string)absence!)!;if(final["databasePresent"]!.GetValue<bool>()||final["principalPresent"]!.GetValue<bool>())throw new InvalidDataException("RESOURCE.RETIRE.ABSENCE_NOT_VERIFIED");
   await ObserveAsync(claim,root,"retired",new(){["databaseRemoved"]=true,["principalRemoved"]=true,["natsAccountRevoked"]=useNats,["natsDisposition"]=useNats?"Revoked":"NotSelected.Profile",["mutableOriginalsRetained"]=true,["preservationManifestSha256"]=preservation.ManifestSha256},fence,cancellation);
   return await WorkerBridgeFiles.ReadAsync<CaseResourceBackendObservation>(Path.Combine(root,"retired.observed.json"),cancellation);
  },token);}finally{serial.Release();}
 }
 static bool IsBelow(string parent,string child)=>Path.GetFullPath(child).StartsWith(Path.TrimEndingDirectorySeparator(Path.GetFullPath(parent))+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase)||Path.GetFullPath(child).Equals(Path.GetFullPath(parent),StringComparison.OrdinalIgnoreCase);

}


