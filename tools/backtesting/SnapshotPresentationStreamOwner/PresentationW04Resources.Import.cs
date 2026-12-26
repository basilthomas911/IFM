using System.Diagnostics;
using System.Text;
using Npgsql;
using TomasAI.IFM.Application.Backtesting.CaseControl;
using TomasAI.IFM.Application.Backtesting.CaseResources;
using TomasAI.IFM.Application.Backtesting.CaseSupervision;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
using TomasAI.IFM.Application.Storage.EsDailySnapshot;
namespace Ifm.SnapshotPresentationStreamOwner;
public sealed partial class PresentationW04Resources
{
 public async Task ImportRecordedReadModelsAsync(ControlAttemptAddress at,AttemptSupervisor owner,string protocol,CancellationToken token)
 {
  var plan=Plan(at);using var scope=Enter(plan,"Prepare");var pin=component.Presentation.OriginalAcceptedArchive;
  PresentationComponentProfile.ValidateRecordedArchive(pin,component.Presentation.OriginalAcceptedArchiveVerification);
  RequireAccess("owned-file",pin.Path,"Read");WorkerV2Files.Verify(pin);WorkerV2Files.Verify(pins.PostgresRestore);
  using var archiveLease=new FileStream(pin.Path,FileMode.Open,FileAccess.Read,FileShare.Read);if(archiveLease.Length!=pin.Bytes||Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(archiveLease))!=pin.Sha256)throw new InvalidDataException("PRESENTATION.IMPORT.ACTUAL_ARCHIVE_PIN");
  var secret=Text("AdministratorSecretFile");WorkerBridgeSafe(secret);var password=Encoding.UTF8.GetString(WorkerV2Files.Read(secret,128));var target=plan.Validate();
  void Fence(){owner.RequireAdmission();new ControllerEffectFence(store,lease).Require(at,"Prepare");}
  Fence();RequireAccess("postgres-dump",pins.PostgresRestore.Path,"Provision");
  var start=new ProcessStartInfo(pins.PostgresRestore.Path){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};
  foreach(var arg in new[]{"--exit-on-error","--no-owner","--no-privileges","--host=127.0.0.1","--port=15432","--username="+Text("Administrator"),"--dbname="+target.PostgresDatabase,pin.Path})start.ArgumentList.Add(arg);start.Environment["PGPASSWORD"]=password;
  var deferred=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);var actual=RestoreAsync(deferred.Task);try{owner.TrackEstablishedEffect(actual);deferred.SetResult();}catch(Exception e){deferred.TrySetException(e);throw;}await actual;Fence();
  async Task RestoreAsync(Task admitted)
  {
   await admitted;Fence();WorkerV2Files.WriteImmutable(Path.Combine(protocol,"source-import-launch-intent.json"),new{at.RunId,at.Generation,OriginalArchive=pin,Helper=pins.PostgresRestore,Destination=target.PostgresDatabase,StrategyReplay=false});
   using var imageLease=new FileStream(pins.PostgresRestore.Path,FileMode.Open,FileAccess.Read,FileShare.Read);if(Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(imageLease))!=pins.PostgresRestore.Sha256)throw new InvalidDataException("PRESENTATION.IMPORT.HELD_HELPER_IMAGE");
   using var child=Process.Start(start)??throw new IOException("PRESENTATION.IMPORT.RESTORE_START_FAILED");
   var identity=new CaseOwnedProcessIdentity(child.Id,child.StartTime.ToUniversalTime().Ticks,pins.PostgresRestore.Path,pins.PostgresRestore.Sha256,false);
   PresentationHelperObservation.Validate(identity,[pins.PostgresRestore]);WorkerV2Files.WriteImmutable(Path.Combine(protocol,"source-import-actual-launch.json"),identity);
   lock(infrastructure){if(infrastructure.Count>=128)throw new InvalidDataException("PRESENTATION.IMPORT.HELPER_ROSTER_BOUND");infrastructure.Add(identity);}
   using var logs=new CancellationTokenSource();var stdout=PresentationConsoleCapture.DrainAsync(child.StandardOutput,Path.Combine(protocol,"import-restore-stdout.log"),owner,logs.Token);var stderr=PresentationConsoleCapture.DrainAsync(child.StandardError,Path.Combine(protocol,"import-restore-stderr.log"),owner,logs.Token);
   try{await child.WaitForExitAsync(token);await Task.WhenAll(stdout,stderr).WaitAsync(token);}catch{if(!child.HasExited){child.Kill(true);await child.WaitForExitAsync(owner.CleanupToken);}await Task.WhenAll(stdout,stderr).WaitAsync(owner.CleanupToken);throw;}
   WorkerV2Files.WriteImmutable(Path.Combine(protocol,"actual-source-import-restore.json"),new{Contract="RecordedReadModelArchiveImport.v1",OriginalArchive=pin,ActualHelper=pins.PostgresRestore,ActualPid=child.Id,child.ExitCode,Joined=child.HasExited,StrategyEvaluation=false,StrategyReplay=false});if(child.ExitCode!=0)throw new InvalidOperationException("PRESENTATION.IMPORT.ACTUAL_RESTORE_FAILED");
  }
  var admin=new NpgsqlConnectionStringBuilder{Host="127.0.0.1",Port=15432,Database=target.PostgresDatabase,Username=Text("Administrator"),Password=password,Pooling=false,Timeout=5,CommandTimeout=component.Binding.Resources.IoSeconds};
  RequireAccess("postgres-admin",$"postgres://127.0.0.1:15432/{target.PostgresDatabase}/{Text("Administrator")}","Connect");await using var db=new NpgsqlConnection(admin.ConnectionString);Fence();await db.OpenAsync(token);Fence();
  // Additive generated original-time projection; all canonical source/result bodies remain unchanged.
  await using(var ddl=new NpgsqlCommand(EsDailySnapshotSchema.Create(),db)){await ddl.ExecuteNonQueryAsync(token);Fence();}
  var schemas=new List<string>();await using(var q=new NpgsqlCommand("SELECT nspname FROM pg_namespace WHERE nspname NOT LIKE 'pg_%' AND nspname<>'information_schema' ORDER BY nspname LIMIT 17",db)){await using var reader=await q.ExecuteReaderAsync(token);while(await reader.ReadAsync(token)){if(schemas.Count>=16)throw new InvalidDataException("PRESENTATION.IMPORT.SCHEMA_ROSTER_BOUND");schemas.Add(reader.GetString(0));}}Fence();
  var role=new NpgsqlCommandBuilder().QuoteIdentifier(target.RuntimePrincipal);foreach(var schema in schemas){var name=new NpgsqlCommandBuilder().QuoteIdentifier(schema);RequireAccess("postgres-admin",$"postgres://127.0.0.1:15432/{target.PostgresDatabase}/{Text("Administrator")}","Write");await using var grant=new NpgsqlCommand($"GRANT USAGE ON SCHEMA {name} TO {role}; GRANT SELECT ON ALL TABLES IN SCHEMA {name} TO {role}",db);await grant.ExecuteNonQueryAsync(token);Fence();}
 }
 public async Task RequireImportHelperJoinedAsync(ControlAttemptAddress at,string protocol,CancellationToken token)
 {
  if(!File.Exists(Path.Combine(protocol,"source-import-launch-intent.json")))return;
  var launch=Path.Combine(protocol,"source-import-actual-launch.json");var result=Path.Combine(protocol,"actual-source-import-restore.json");
  if(!File.Exists(launch)||!File.Exists(result))throw new InvalidDataException("PRESENTATION.IMPORT.UNPROVEN_HELPER_RETAINED");
  var id=WorkerV2Files.ReadJson<CaseOwnedProcessIdentity>(launch,65536);PresentationHelperObservation.Validate(id,[pins.PostgresRestore]);
  try{using var p=Process.GetProcessById(id.ProcessId);if(!p.HasExited){if(p.StartTime.ToUniversalTime().Ticks!=id.StartedUtcTicks||Path.GetFullPath(p.MainModule?.FileName??"")!=id.ExecutablePath)throw new InvalidDataException("PRESENTATION.IMPORT.HELPER_IDENTITY_CHANGED");await p.WaitForExitAsync(token);}}catch(ArgumentException){}
  new ControllerEffectFence(store,lease).Require(at,"CloseAdmission");
 }
}
