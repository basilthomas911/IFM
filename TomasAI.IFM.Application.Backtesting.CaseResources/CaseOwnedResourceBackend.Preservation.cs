using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Npgsql;
using TomasAI.IFM.Application.Backtesting.CaseControl.WorkerBridge;
namespace TomasAI.IFM.Application.Backtesting.CaseResources;
public sealed partial class CaseOwnedResourceBackend
{
 sealed record CompleteDatabaseOriginal(int Version,Guid RunId,long Generation,string RequestSha256,string TargetRegistrySha256,string SourceSystemIdentifier,string SourceDatabase,string SourcePrincipal,string OwnerMarkerSha256,string DumpExecutableSha256,int ServerMajor,string Path,long Bytes,string Sha256,string Format,bool ReadOnlySource,bool WholeDatabase);
 async Task CaptureCompleteDatabaseAsync(CaseResourcePlan plan,CaseResourceClaim claim,string root,NpgsqlConnection db,Action fence,CancellationToken token)
 {
  var output=Path.Combine(root,"complete-postgres-original.dump");var manifest=Path.Combine(root,"complete-postgres-original.manifest.json");
  if(File.Exists(manifest))
  {
   Access("owned-file",manifest,"Read",fence);var retained=await WorkerBridgeFiles.ReadAsync<CompleteDatabaseOriginal>(manifest,token);fence();
   if(retained.Version!=2||retained.RunId!=claim.RunId||retained.Generation!=claim.Generation||retained.RequestSha256!=claim.SubmittedRequestSha256||retained.TargetRegistrySha256!=claim.TargetRegistrySha256||retained.SourceSystemIdentifier!=options.ExpectedPostgresSystemIdentifier||retained.SourceDatabase!=claim.PostgresDatabase||retained.SourcePrincipal!=claim.RuntimePrincipal||retained.OwnerMarkerSha256!=Hash(Encoding.UTF8.GetBytes(Marker(claim)))||retained.Path!=output||retained.Format!="PostgreSQL.Custom.v1"||!retained.ReadOnlySource||!retained.WholeDatabase)throw new InvalidDataException("RESOURCE.RETIRE.COMPLETE_DUMP_IDENTITY");
   await VerifyCompleteDumpAsync(output,retained.Bytes,retained.Sha256,fence,token);return;
  }
  if(File.Exists(output))throw new InvalidDataException("RESOURCE.RETIRE.UNQUALIFIED_PARTIAL_DUMP_RETAINED");
  WorkerBridgeFiles.RequireNoLinks(options.PostgresDumpExecutable);Access("postgres-dump",options.PostgresDumpExecutable,"Read",fence);var executable=await File.ReadAllBytesAsync(options.PostgresDumpExecutable,token);fence();if(Hash(executable)!=options.PostgresDumpExecutableSha256)throw new InvalidDataException("RESOURCE.RETIRE.DUMP_EXECUTABLE_PIN");
  var serverMajor=int.Parse((string)(await ScalarAsync(db,"SELECT (current_setting('server_version_num')::int/10000)::text",fence,token))!);
  var version=await RunDumpHelperAsync(["--version"],null,fence,token);if(version.ExitCode!=0||!version.Stdout.StartsWith("pg_dump (PostgreSQL) "+serverMajor+".",StringComparison.Ordinal))throw new InvalidDataException("RESOURCE.RETIRE.DUMP_SERVER_VERSION");
  await ObserveAsync(claim,root,"complete-dump-intent",new(){["sourceDatabase"]=claim.PostgresDatabase,["systemIdentifier"]=options.ExpectedPostgresSystemIdentifier,["executableSha256"]=options.PostgresDumpExecutableSha256,["wholeDatabase"]=true},fence,token);
  var admin=new NpgsqlConnectionStringBuilder(options.PostgresAdministratorConnectionString);var start=DumpStart(["--format=custom","--no-owner","--no-privileges","--host=127.0.0.1","--port=15432","--username="+admin.Username,"--dbname="+claim.PostgresDatabase]);start.Environment["PGPASSWORD"]=admin.Password;start.Environment["PGOPTIONS"]="-c default_transaction_read_only=on";start.Environment["PGCONNECT_TIMEOUT"]="5";
  Access("postgres-dump",options.PostgresDumpExecutable,"Provision",fence);Access("owned-file",output,"Write",fence);using var process=Process.Start(start)??throw new IOException("RESOURCE.RETIRE.DUMP_START");using var observed=TrackHelper(process,options.PostgresDumpExecutable,options.PostgresDumpExecutableSha256);var errors=process.StandardError.ReadToEndAsync();long count=0;
  try
  {
   await using(var file=new FileStream(output,FileMode.CreateNew,FileAccess.Write,FileShare.None,65536,FileOptions.Asynchronous|FileOptions.WriteThrough))
   {
    var buffer=new byte[65536];while(true){var read=await process.StandardOutput.BaseStream.ReadAsync(buffer,token);fence();if(read==0)break;count=checked(count+read);if(count>2147483648L)throw new InvalidDataException("RESOURCE.RETIRE.COMPLETE_DUMP_BOUND");await file.WriteAsync(buffer.AsMemory(0,read),token);fence();}await file.FlushAsync(token);file.Flush(true);fence();
   }
   await process.WaitForExitAsync(token);await errors;fence();if(process.ExitCode!=0)throw new IOException("RESOURCE.RETIRE.COMPLETE_DUMP_FAILED");
  }
  catch{if(!process.HasExited){process.Kill();await process.WaitForExitAsync(CancellationToken.None);}await errors;throw;}
  var decoded=await RestoreReadbackAsync(output,fence,token);await ObserveAsync(claim,root,"complete-restore-output-decoded",new(){["decodedBytes"]=decoded.DecodedBytes,["logicalReadBatches"]=decoded.LogicalReadBatches,["physicalElapsedNanoseconds"]=decoded.PhysicalElapsedNanoseconds,["logicalReadBytes"]=CaseRestoreReadback.LogicalReadBytes,["completeDecodeAndHelperJoined"]=true},fence,token);await VerifySqlAsync(db,fence,token);Access("owned-file",output,"Read",fence);await using var input=new FileStream(output,FileMode.Open,FileAccess.Read,FileShare.Read,65536,FileOptions.Asynchronous);var sha=Convert.ToHexStringLower(await SHA256.HashDataAsync(input,token));fence();await VerifyCompleteDumpAsync(output,count,sha,fence,token);
  var proof=new CompleteDatabaseOriginal(2,claim.RunId,claim.Generation,claim.SubmittedRequestSha256,claim.TargetRegistrySha256,options.ExpectedPostgresSystemIdentifier,claim.PostgresDatabase,claim.RuntimePrincipal,Hash(Encoding.UTF8.GetBytes(Marker(claim))),options.PostgresDumpExecutableSha256,serverMajor,output,count,sha,"PostgreSQL.Custom.v1",true,true);
  Access("owned-file",manifest,"Write",fence);await WorkerBridgeFiles.WriteImmutableAsync(manifest,proof,token);fence();await ObserveAsync(claim,root,"complete-database-original-preserved",new(){["manifestSha256"]=Hash(await File.ReadAllBytesAsync(manifest,token)),["dumpSha256"]=sha,["dumpBytes"]=count,["dumpHelperJoined"]=process.HasExited,["wholeDatabase"]=true,["completeRestoreDecodeReadback"]=true},fence,token);
 }
 async Task VerifyCompleteDumpAsync(string file,long expectedBytes,string expectedSha,Action fence,CancellationToken token)
 {
  WorkerBridgeFiles.RequireNoLinks(file);Access("owned-file",file,"Read",fence);await using var stream=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.Read,65536,FileOptions.Asynchronous);if(stream.Length!=expectedBytes||expectedBytes is <16 or >2147483648L)throw new InvalidDataException("RESOURCE.RETIRE.COMPLETE_DUMP_LENGTH");var magic=new byte[5];await stream.ReadExactlyAsync(magic,token);fence();if(!magic.AsSpan().SequenceEqual("PGDMP"u8))throw new InvalidDataException("RESOURCE.RETIRE.COMPLETE_DUMP_FORMAT");stream.Position=0;if(Convert.ToHexStringLower(await SHA256.HashDataAsync(stream,token))!=expectedSha)throw new InvalidDataException("RESOURCE.RETIRE.COMPLETE_DUMP_HASH");fence();
 }
 ProcessStartInfo DumpStart(string[] args){var start=new ProcessStartInfo(options.PostgresDumpExecutable){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};foreach(var arg in args)start.ArgumentList.Add(arg);foreach(var key in start.Environment.Keys.Where(k=>k.StartsWith("PG",StringComparison.OrdinalIgnoreCase)).ToArray())start.Environment.Remove(key);return start;}
 async Task<(int ExitCode,string Stdout)> RunDumpHelperAsync(string[] args,string? password,Action fence,CancellationToken token)
 {
  Access("postgres-dump",options.PostgresDumpExecutable,"Provision",fence);using var process=Process.Start(DumpStart(args))??throw new IOException("RESOURCE.RETIRE.DUMP_HELPER_START");using var observed=TrackHelper(process,options.PostgresDumpExecutable,options.PostgresDumpExecutableSha256);var stdout=process.StandardOutput.ReadToEndAsync();var stderr=process.StandardError.ReadToEndAsync();try{await process.WaitForExitAsync(token);}catch{if(!process.HasExited){process.Kill();await process.WaitForExitAsync(CancellationToken.None);}await Task.WhenAll(stdout,stderr);throw;}await Task.WhenAll(stdout,stderr);fence();return(process.ExitCode,await stdout);
 }
 async Task<CaseRestoreReadbackMeasurement> RestoreReadbackAsync(string archive,Action fence,CancellationToken token)
 {
  WorkerBridgeFiles.RequireNoLinks(options.PostgresRestoreExecutable);Access("postgres-dump",options.PostgresRestoreExecutable,"Read",fence);if(Hash(await File.ReadAllBytesAsync(options.PostgresRestoreExecutable,token))!=options.PostgresRestoreExecutableSha256)throw new InvalidDataException("RESOURCE.RETIRE.RESTORE_EXECUTABLE_PIN");fence();
  Access("postgres-dump",options.PostgresRestoreExecutable,"Provision",fence);var start=new ProcessStartInfo(options.PostgresRestoreExecutable){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};foreach(var key in start.Environment.Keys.Where(k=>k.StartsWith("PG",StringComparison.OrdinalIgnoreCase)).ToArray())start.Environment.Remove(key);foreach(var arg in new[]{"--exit-on-error","--file=-",archive})start.ArgumentList.Add(arg);
  using var process=Process.Start(start)??throw new IOException("RESOURCE.RETIRE.RESTORE_READBACK_START");using var observed=TrackHelper(process,options.PostgresRestoreExecutable,options.PostgresRestoreExecutableSha256);var errors=process.StandardError.ReadToEndAsync();
  try{var measured=await CaseRestoreReadback.DrainAsync(process.StandardOutput.BaseStream,fence,token);await process.WaitForExitAsync(token);await errors;fence();if(process.ExitCode!=0)throw new InvalidDataException("RESOURCE.RETIRE.RESTORE_READBACK_FAILED");return measured;}
  catch{if(!process.HasExited){process.Kill();await process.WaitForExitAsync(CancellationToken.None);}await errors;throw;}
 }

}
