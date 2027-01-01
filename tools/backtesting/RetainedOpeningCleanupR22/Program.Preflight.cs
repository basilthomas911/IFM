using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using TomasAI.IFM.Application.Backtesting.Worker.Trading;
using TomasAI.IFM.Application.EventSourcing;
using TomasAI.IFM.Application.Storage.Composition;
using TomasAI.IFM.Application.Storage.EventSourceDb;
using TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Persistence;
using TomasAI.IFM.Framework.TradeBroker.InteractiveBrokers.Emulator.Engine;
using Ifm.ResidentPendingOpeningRecovery;
namespace Ifm.R22RetainedOpeningCleanup;
public static partial class Program
{
 static async Task<Facts> Preflight(Invocation i,bool retained,CancellationToken ct)
 {
  var expectedLedger=Path.GetFullPath(Path.Combine(Path.GetDirectoryName(i.HostLaunch.Path)!,"..","financial-v1",ExactRun.ToString("N"),"emulator-ledger.json"));
  if(Path.GetFullPath(i.Ledger.Path)!=expectedLedger||(File.GetAttributes(i.Ledger.Path)&FileAttributes.ReparsePoint)!=0||i.Ledger.Sha256!="d193d42fda5cd78e3a66f161474dab96630e3a90174a929e32d1d797d0aec34d")throw new InvalidDataException("R22_OPENING.EXACT_ORIGINAL_LEDGER_REQUIRED");
  var checkpoint=JsonSerializer.Deserialize<EmulatorLedgerCheckpoint>(Read(i.Ledger),Json)??throw new InvalidDataException("Checkpoint missing");
  using var launch=JsonDocument.Parse(Read(i.HostLaunch));var p=launch.RootElement.GetProperty("Process");
  var pid=p.GetProperty("ProcessId").GetInt32();var ticks=p.GetProperty("ProcessStartedUtcTicks").GetInt64();
  var exe=Path.GetFullPath(p.GetProperty("ExecutablePath").GetString()!);var hash=p.GetProperty("ExecutableSha256").GetString()!;
  if(pid!=64908||ticks!=639342453649351002||Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(exe)))!=hash||hash!="3641152ab736702800bf7948611ce6b5f5204c3b8c12bfd85ad05da7e2154cab")throw new InvalidDataException("R22_OPENING.EXACT_PROCESS_PIN_REQUIRED");
  _=Read(i.CandidateVector);
  bool alive=false;try{using var process=Process.GetProcessById(pid);alive=process.StartTime.ToUniversalTime().Ticks==ticks;}catch(ArgumentException){}
  if(!retained&&!alive)throw new InvalidOperationException("R22_OPENING.ORIGINAL_HOST_IDENTITY_NOT_ALIVE");
  if(retained)
  {
   if(alive||i.PhysicalExclusion is null||i.QualifiedMirror is null)throw new InvalidOperationException("R22_OPENING.EXCLUSION_AND_MIRROR_REQUIRED");
   using var mirror=JsonDocument.Parse(Read(i.QualifiedMirror));var m=mirror.RootElement;
   if(m.GetProperty("Contract").GetString()!="R22.PendingOpening.MirrorProof.v1"||!m.GetProperty("Qualified").GetBoolean()||m.GetProperty("OriginalResourcesMutated").GetBoolean()||m.GetProperty("OriginalRunId").GetGuid()!=ExactRun||m.GetProperty("OriginalLedgerSha256").GetString()!=i.Ledger.Sha256||m.GetProperty("Result").GetProperty("Dispatch").GetProperty("OperationId").GetGuid()!=i.CancellationOperationId||m.GetProperty("Accounting").GetString()!="IntradayEsVariationMargin.v1"||m.GetProperty("Margin").GetDecimal()!=50000)throw new InvalidDataException("R22_OPENING.MATCHING_MIRROR_REQUIRED");
   using var exclusion=JsonDocument.Parse(Read(i.PhysicalExclusion));var e=exclusion.RootElement;
   if(e.GetProperty("Contract").GetString()!="RAM.OriginalSubmittersExcluded.v1"||e.GetProperty("OriginalRunId").GetGuid()!=ExactRun||!e.GetProperty("PhysicalExclusionComplete").GetBoolean()||e.GetProperty("Originals").GetArrayLength()!=1)throw new InvalidDataException("R22_OPENING.PHYSICAL_EXCLUSION_REQUIRED");
   var o=e.GetProperty("Originals")[0];if(o.GetProperty("ProcessId").GetInt32()!=pid||o.GetProperty("ProcessStartedUtcTicks").GetInt64()!=ticks||Path.GetFullPath(o.GetProperty("ExecutablePath").GetString()!)!=exe||o.GetProperty("ExecutableSha256").GetString()!=hash)throw new InvalidDataException("R22_OPENING.EXCLUSION_IDENTITY_CHANGED");
  }
  using var setup=JsonDocument.Parse(Read(i.FinancialSetup));var s=setup.RootElement.GetProperty("FinancialSettings").Deserialize<BacktestingNormalFinancialSettings>(Json)??throw new InvalidDataException("Settings missing");
  var account="IFM-RAM-QUALIFICATION-"+ExactRun.ToString("N");
  if(s.Account!="IFM-RAM-QUALIFICATION"||s.FuturesCashPolicy!="IntradayEsVariationMargin.v1"||s.IntradayFuturesMarginPerContractUsd!=50000||s.InitialCapitalUsd!=100000||s.CommissionPerContractSideUsd!=1||s.SlippageTicks!=0||s.BrokerResponseLatency!=TimeSpan.Zero||checkpoint.AccountAlias!=account||checkpoint.Cash!=100000||checkpoint.Generation!=1||checkpoint.CommitRevision!=4||checkpoint.SubmissionOwnerEpoch!=1||checkpoint.ReleasedSubmissionEpoch!=0||checkpoint.Positions.Length!=0||checkpoint.Orders.Length!=1||checkpoint.FuturesCashPolicy!=s.FuturesCashPolicy||checkpoint.IntradayFuturesMarginPerContractUsd!=s.IntradayFuturesMarginPerContractUsd)throw new InvalidDataException("R22_OPENING.EXACT_ACCOUNTING_CHECKPOINT_REQUIRED");
  s=s with{Account=account};var order=checkpoint.Orders[0];
  if(order.Filled||order.Cancelled||order.FilledStrategyUnits!=0||order.Revision!=1||order.Request.IsClosing||order.Request.BrokerOrderId!="ESD/101/701/401/1"||order.Request.OperationId!=new Guid("dadfd67e-4555-4c31-b759-c87ae5994baf"))throw new InvalidDataException("R22_OPENING.NEVER_FILLED_ORDER_REQUIRED");
  var configuration=JsonSerializer.Deserialize<Dictionary<string,string>>(Read(i.Configuration),Json)!;
  var c=Connection(configuration["Storage:PostgresConnection"].Replace("{RunId}",ExactRun.ToString("N")),"ifm_ram_"+ExactRun.ToString("N"));
  c.Username=Environment.GetEnvironmentVariable("PGUSER");c.Password=Environment.GetEnvironmentVariable("PGPASSWORD");
  if(c.Username!=c.Database||string.IsNullOrEmpty(c.Password))throw new InvalidDataException("R22_OPENING.EXACT_SCOPED_CREDENTIALS_REQUIRED");
  c.Options="-c default_transaction_read_only=on";var identity=(await DatabaseIdentity(c.ConnectionString,ct)).Split('|',3);
  if(identity.Length!=3||identity[0]!=c.Database||identity[1]!=c.Database||identity[2]!="")throw new InvalidDataException("R22_OPENING.DATABASE_IDENTITY_REQUIRED");
  await using(var db=new Npgsql.NpgsqlConnection(c.ConnectionString)){await db.OpenAsync(ct);await using var owner=new Npgsql.NpgsqlCommand("SELECT pg_get_userbyid(datdba) FROM pg_database WHERE datname=current_database()",db);if((string?)await owner.ExecuteScalarAsync(ct)!=identity[1])throw new InvalidDataException("R22_OPENING.EXACT_DATABASE_OWNER_REQUIRED");}
  Environment.SetEnvironmentVariable("DOTNET_ENVIRONMENT","Backtesting");Environment.SetEnvironmentVariable("ASPNETCORE_ENVIRONMENT","Backtesting");
  Environment.SetEnvironmentVariable("POSTGRES_BACKTEST_KEY",JsonSerializer.Serialize(new{UserId=c.Username,Password=c.Password}));
  c.Remove("Username");c.Remove("Password");
  PersistedEventIdentityCatalog.RegisterProductionClosure(typeof(EsDailyStandingGrantStore).Assembly);
  var tx=new PostgresEventTransaction(ApplicationStorageConnections.CreatePostgres(c.ConnectionString));
  var grant=await new EsDailyStandingGrantStore(tx).ReadActiveAsync(101,new Guid("cce412fe-614a-4f4c-9cd6-4bb6bcb28851"),ct);
  if(grant.AccountAlias!=account||grant.FundId!=701||grant.ExactContract!="ES20261218"||grant.GrantRevision!=7)throw new InvalidDataException("R22_OPENING.EXACT_GRANT_REQUIRED");
  var input=new PendingOpeningCancellationInput(ExactRun,1,new DateTime(2026,11,4,14,30,3,DateTimeKind.Utc).AddTicks(10),101,701,grant.BookId,grant.GrantId,grant.OwnerGeneration,1,4,order.Request.OperationId,order.Request.BrokerOrderId,1,i.CancellationOperationId,"ES20261218",100000);
  _=Read(i.Ledger);c.Options="";
  return new(i,s,checkpoint,input,identity[1],string.Join('|',identity.Skip(2)),pid,ticks,exe,hash,c.ConnectionString);
 }
}
