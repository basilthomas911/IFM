using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using Npgsql;
using TomasAI.IFM.Application.Backtesting.Worker.Trading;
using TomasAI.IFM.Application.Storage.Composition;
using TomasAI.IFM.Application.Storage.EventSourceDb;
using TomasAI.IFM.Application.TradeBroker;
using TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Persistence;
using TomasAI.IFM.Framework.TradeBroker.InteractiveBrokers.Emulator.Engine;
using Ifm.ResidentPendingOpeningRecovery;
namespace Ifm.R22RetainedOpeningCleanup;
public sealed record Pin(string Path,string Sha256);
public sealed record Invocation(int Version,Guid OriginalRunId,long Generation,Pin Ledger,Pin HostLaunch,Pin FinancialSetup,Pin Configuration,Pin CandidateVector,string OutputDirectory,Guid CancellationOperationId,Guid? MirrorId=null,string? MirrorDatabase=null,Pin? QualifiedMirror=null,Pin? PhysicalExclusion=null);
public sealed record Facts(Invocation Input,BacktestingNormalFinancialSettings Settings,EmulatorLedgerCheckpoint Checkpoint,PendingOpeningCancellationInput Cancellation,string Role,string DatabaseMarker,int ProcessId,long ProcessStartedTicks,string Executable,string ExecutableHash,string OriginalConnection);
public static partial class Program
{
 static readonly Guid ExactRun=new("1895bb70-5866-4b9e-a552-9291dadda2c3");
 static readonly JsonSerializerOptions Json=new(){PropertyNameCaseInsensitive=true,WriteIndented=true};
 static byte[] Read(Pin pin){var b=File.ReadAllBytes(pin.Path);if(Convert.ToHexStringLower(SHA256.HashData(b))!=pin.Sha256)throw new InvalidDataException("R22_OPENING.PIN_CHANGED");return b;}
 static async Task Write(string directory,string name,object value){Directory.CreateDirectory(directory);await using var f=new FileStream(Path.Combine(directory,name),FileMode.CreateNew,FileAccess.Write,FileShare.Read);await JsonSerializer.SerializeAsync(f,value,value.GetType(),Json);await f.FlushAsync();f.Flush(true);}
 public static async Task<int> Main(string[] args)
 {
  if(args.Length!=3||args[0] is not("--preflight" or "--mirror" or "--retained"))throw new ArgumentException("--preflight|--mirror|--retained invocation.json sha256");
  var inv=JsonSerializer.Deserialize<Invocation>(Read(new(args[1],args[2])),Json)??throw new InvalidDataException("Invocation required");
  if(inv.Version!=1||inv.OriginalRunId!=ExactRun||inv.Generation!=1||inv.CancellationOperationId==Guid.Empty||!Path.IsPathFullyQualified(inv.OutputDirectory)||Directory.Exists(inv.OutputDirectory))throw new InvalidDataException("R22_OPENING.EXACT_NEW_OWNED_INVOCATION_REQUIRED");
  using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(60));
  var facts=await Preflight(inv,args[0]=="--retained",timeout.Token);
  if(args[0]=="--preflight"){await Write(inv.OutputDirectory,"preflight.json",new{Contract="R22.PendingOpening.ReadOnlyPreflight.v1",Passed=true,inv.OriginalRunId,inv.Generation,facts.Cancellation,facts.Role,facts.DatabaseMarker,facts.ProcessId,facts.ProcessStartedTicks,Accounting=facts.Settings.FuturesCashPolicy,Margin=facts.Settings.IntradayFuturesMarginPerContractUsd,OriginalLedgerSha256=inv.Ledger.Sha256,BrokerCoverage=await ReadOnlyCoverage(facts,timeout.Token),OriginalResourcesMutated=false,StrategyReplay=false,FullCrashRecoveryQualified=false});return 0;}
  return await CancelAsync(facts,args[0]=="--mirror",timeout.Token);
 }
 static NpgsqlConnectionStringBuilder Connection(string original,string database){var c=new NpgsqlConnectionStringBuilder(original){Database=database};if(c.Host!="127.0.0.1"||c.Port!=64082)throw new InvalidDataException("R22_OPENING.ISOLATED_POSTGRES_ONLY");return c;}
 static async Task<string> DatabaseIdentity(string connection,CancellationToken token){await using var db=new NpgsqlConnection(connection);await db.OpenAsync(token);await using var tx=await db.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead,token);await using(var ro=new NpgsqlCommand("SET TRANSACTION READ ONLY",db,tx))await ro.ExecuteNonQueryAsync(token);await using var q=new NpgsqlCommand("SELECT current_database() || '|' || current_user || '|' || COALESCE(shobj_description(oid,'pg_database'),'') FROM pg_database WHERE datname=current_database()",db,tx);var identity=(string)(await q.ExecuteScalarAsync(token))!;await tx.CommitAsync(token);return identity;}
}
