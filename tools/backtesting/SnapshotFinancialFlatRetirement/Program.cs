using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using Npgsql;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.Backtesting.Trading;
using TomasAI.IFM.Application.Backtesting.Worker.Trading;
using TomasAI.IFM.Application.EventSourcing;
using TomasAI.IFM.Application.Storage.Composition;
using TomasAI.IFM.Application.Storage.EventSourceDb;
using TomasAI.IFM.Application.TradeBroker;
using TomasAI.IFM.Application.TradeBroker.Contracts;
using TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Persistence;
using TomasAI.IFM.Domain.Portfolio.Financial.Repository;
using TomasAI.IFM.Domain.Portfolio.Shared.Execution.EsDaily;
using TomasAI.IFM.Domain.Portfolio.Shared.Financial;
using TomasAI.IFM.Framework.TradeBroker.InteractiveBrokers.Emulator.BrokerAccount;
using TomasAI.IFM.Framework.TradeBroker.InteractiveBrokers.Emulator.Engine;
using TomasAI.IFM.Framework.TradeBroker.InteractiveBrokers.Emulator.OrderExecution;
using TomasAI.IFM.Shared.EventModelActor;
[assembly:System.Runtime.CompilerServices.InternalsVisibleTo("FlatRetirement.Tests")]
if(BacktestingPreparedFinancialAdmission.PackageIdentity()!="7b0a66d6faeee73b4ba75a095e8e47c8ed37d54aafa1f7d971b86f7ffdf162c4")throw new InvalidDataException("Retirement requires exact original v6 financial19 roster");
var json=EsDailySnapshotJson.CreateOptions();json.PropertyNameCaseInsensitive=true;
static string Hash(string p)=>Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(p)));
T Read<T>(string p)=>JsonSerializer.Deserialize<T>(File.ReadAllBytes(p),json)!;
void Write(string p,object value){using var f=new FileStream(p,FileMode.CreateNew);JsonSerializer.Serialize(f,value,json);f.Flush(true);}
if(args.Length<1)throw new ArgumentException("--author-at config failed-output original-pid business-utc packet live-ledger | --validate packet hash output | --execute packet hash fresh-output-directory");
if(args[0]=="--author-at"){
 if(args.Length!=7)throw new ArgumentException("--author-at config failed-output original-pid business-utc packet confirmation-original-ledger");
 var host=Read<JsonElement>(args[1]);var output=Read<JsonElement>(args[2]);var run=output.GetProperty("run").GetProperty("runId").GetGuid();var generation=output.GetProperty("run").GetProperty("generation").GetInt64();
 var setupPath=host.GetProperty("FinancialSetupPath").GetString()!;var setup=Read<BacktestingPreparedFinancialHostSetup>(setupPath);var resourcePath=host.GetProperty("FinancialResourcesPath").GetString()!;
 var credentialPath=Read<JsonElement>(resourcePath).GetProperty("RuntimeCredentialsPath").GetString()!;var connection=Connection(setup,run,Read<JsonElement>(credentialPath));var facts=await Inspect(connection);Rules.RequireNoDispatch(facts);
 var grant=Rules.ReadStoredGrant(facts.GetProperty("grant"));var at=DateTime.Parse(args[4],null,System.Globalization.DateTimeStyles.RoundtripKind);if(at.Kind!=DateTimeKind.Utc)throw new InvalidDataException("Exact captured UTC required");
 using var original=Process.GetProcessById(int.Parse(args[3]));var executable=original.MainModule!.FileName!;var ledger=Path.GetFullPath(args[6]);using var ld=JsonDocument.Parse(File.ReadAllBytes(ledger));Rules.RequireEmptyLedger(ld.RootElement,grant.AccountAlias,run,generation);
 var owner=ld.RootElement.GetProperty("SubmissionOwnerEpoch").GetInt64();var commit=ld.RootElement.GetProperty("CommitRevision").GetInt64();
 var op=Guid.NewGuid();var entity=new FinancialExecutionId(grant.PortfolioId,op);var command=new RetireEsDailyStandingGrantCommand{CommandId=Guid.NewGuid(),OperationId=op,PortfolioId=grant.PortfolioId,EntityId=entity,CorrelationId=Guid.NewGuid(),CausationId=Guid.NewGuid(),Subject=new(ActorType.Command,RetireEsDailyStandingGrantCommand.Actor,RetireEsDailyStandingGrantCommand.Verb,entity.Format()),ExpectedFinancialRevision=facts.GetProperty("authorityRevision").GetInt64(),RequestedAtUtc=at,ExpiresAtUtc=at.AddMinutes(2),Access=new("IsolatedPreDispatchFlatRetirement",["PortfolioAdministrator"]),Body=new(){GrantId=grant.GrantId,ExpectedBrokerOwnerEpoch=owner,MinimumBrokerCommitRevision=commit,MaximumRecoveryRecords=100000,Reason="Isolated snapshot bridge failed before any financial intent or broker dispatch; original host physically excluded; no strategy replay"}};
 command=command with{InputSha256=FinancialCanonicalHash.Request(command)};
 Write(args[5],new Packet("IFM.IsolatedPreDispatchFlatRetirement.v1",run,generation,at,Path.GetFullPath(args[1]),Hash(args[1]),setupPath,Hash(setupPath),credentialPath,Hash(credentialPath),ledger,Hash(ledger),grant,command,new(original.Id,original.StartTime.ToUniversalTime().Ticks,executable,Hash(executable)),facts.GetProperty("cash").GetDecimal(),Directory.GetFiles(AppContext.BaseDirectory,"*.dll").OrderBy(x=>x,StringComparer.Ordinal).Select(x=>new ModulePin(Path.GetFileName(x),Hash(x))).ToArray()));Console.WriteLine("Cold packet authored; no financial effects.");return;
}
if(args.Length!=4||args[0] is not("--validate" or "--execute")||Hash(args[1])!=args[2])throw new ArgumentException("Exact pinned packet and fresh output required");
var packet=Read<Packet>(args[1]);if(packet.Schema!="IFM.IsolatedPreDispatchFlatRetirement.v1"||packet.RunId==Guid.Empty||packet.Command.InputSha256!=FinancialCanonicalHash.Request(packet.Command))throw new InvalidDataException("Exact retirement packet required");
foreach(var pin in new[]{(packet.HostPath,packet.HostSha),(packet.SetupPath,packet.SetupSha),(packet.CredentialPath,packet.CredentialSha),(packet.Original.Path,packet.Original.Sha)})if(Hash(pin.Item1)!=pin.Item2)throw new InvalidDataException("Original input changed");
foreach(var pin in packet.RuntimePins)if(Hash(Path.Combine(AppContext.BaseDirectory,pin.Name))!=pin.Sha)throw new InvalidDataException("Retirement helper dependency changed");
var excluded=Rules.OriginalExcluded(packet.Original);if(args[0]=="--execute"&&!excluded)throw new InvalidOperationException("RETIRE.ORIGINAL_HOST_STILL_LIVE");
if(Hash(packet.LedgerPath)!=packet.LedgerSha)throw new InvalidDataException("Original ledger changed; do not retry blindly after any partial retirement");
var originalSetup=Read<BacktestingPreparedFinancialHostSetup>(packet.SetupPath);var dbConnection=Connection(originalSetup,packet.RunId,Read<JsonElement>(packet.CredentialPath));var before=await Inspect(dbConnection);Rules.RequireNoDispatch(before);
var actualGrant=Rules.ReadStoredGrant(before.GetProperty("grant"));
if(FinancialCanonicalHash.Compute(actualGrant)!=FinancialCanonicalHash.Compute(packet.Grant)||before.GetProperty("cash").GetDecimal()!=packet.ExpectedCash||before.GetProperty("authorityRevision").GetInt64()!=packet.Command.ExpectedFinancialRevision)throw new InvalidDataException("Original grant/cash changed");
using(var ld=JsonDocument.Parse(File.ReadAllBytes(packet.LedgerPath)))Rules.RequireEmptyLedger(ld.RootElement,packet.Grant.AccountAlias,packet.RunId,packet.Generation);
if(args[0]=="--validate"){Write(args[3],new{Validated=true,OriginalExcluded=excluded,FinancialEffects=false,packet.RunId,GrantId=packet.Grant.GrantId,packet.ExpectedCash,NoOrders=true,NoIntents=true});return;}
if(Directory.Exists(args[3]))throw new InvalidDataException("Fresh output required");Directory.CreateDirectory(args[3]);Write(Path.Combine(args[3],"retirement-start.json"),new{packet.RunId,packet.Command.OperationId,OriginalExcluded=true,StrategyReplay=false,NewSubmission=false,FullCrashRecovery=false});
// Financial-only existing public owners. No application actor, strategy, source, NATS or capital preparation starts.
var clock=new ReplayTimeProvider(packet.BusinessUtc,new(packet.RunId,packet.Generation));using var frame=clock.EnterReplayFrame(packet.RunId,clock.WorkerGenerationId,packet.Command.OperationId);
var emulatorClock=new BacktestingEmulatorClock(clock);var settings=originalSetup.FinancialSettings;
var scenario=emulatorClock.CreateScenario(settings.Account,settings.InitialCapitalUsd,settings.CommissionPerContractSideUsd,settings.MaximumQuoteAge,settings.FuturesCashPolicy,settings.IntradayFuturesMarginPerContractUsd,settings.SlippageTicks,settings.BrokerResponseLatency);
var store=new FileEmulatorLedgerStore(packet.LedgerPath);if(store.Load() is null)throw new InvalidDataException("Existing ledger required");var ledgerOwner=new EmulatorLedger(scenario,emulatorClock,store);
ITradeBroker broker=new InteractiveBrokersEmulatorTradeBroker(new EmulatedOrderExecutionBroker(ledgerOwner),new EmulatedBrokerAccount(ledgerOwner));
var coverage=await broker.ReadSubmissionCoverageAsync(packet.Command.Body.ExpectedBrokerOwnerEpoch,100000,default);Rules.RequireCoverage(coverage,packet.Grant.AccountAlias,packet.ExpectedCash);
Environment.SetEnvironmentVariable("DOTNET_ENVIRONMENT","Backtesting");Environment.SetEnvironmentVariable("ASPNETCORE_ENVIRONMENT","Backtesting");Environment.SetEnvironmentVariable("POSTGRES_BACKTEST_KEY",File.ReadAllText(packet.CredentialPath));
var baseConnection=new NpgsqlConnectionStringBuilder(dbConnection);baseConnection.Remove("Username");baseConnection.Remove("Password");
var transactions=new PostgresEventTransaction(ApplicationStorageConnections.CreatePostgres(baseConnection.ConnectionString),timeProvider:clock);
var retired=await new EsDailyStandingGrantRetirement(transactions,broker).RetireAsync(packet.Command);Write(Path.Combine(args[3],"normal-retirement-receipt.json"),retired);
var after=await Inspect(dbConnection,false);var ownership=await broker.ReadSubmissionOwnershipAsync(default);var account=await broker.GetAccountSnapshotAsync(default);
if(after.GetProperty("pending").GetInt64()!=0||after.GetProperty("nonzeroCapacity").GetInt64()!=0||after.GetProperty("cash").GetDecimal()!=packet.ExpectedCash||ownership.ExclusiveOwnerActive||!account.Complete||account.CashBalance!=packet.ExpectedCash||account.Positions.Any(p=>p.SignedQuantity!=0))throw new InvalidDataException("Actual retirement readback not qualified");
Write(Path.Combine(args[3],"retirement-completed.json"),new{packet.RunId,ActualGrantRetired=true,ActualFlat=true,Ownership=ownership,Account=account,Financial=after,StrategyReplay=false,NewSubmission=false,ResetOrDrop=false,FullCrashRecoveryQualified=false});Console.WriteLine("Normal grant retirement completed and read back.");

static string Connection(BacktestingPreparedFinancialHostSetup setup,Guid run,JsonElement c){var b=new NpgsqlConnectionStringBuilder(setup.Configuration(run)["Storage:PostgresConnection"]);if(b.Host!="127.0.0.1"||b.Database!="ifm_ram_"+run.ToString("N")||!string.IsNullOrEmpty(b.Username)||!string.IsNullOrEmpty(b.Password))throw new InvalidDataException("Exact isolated original database required");b.Username=c.GetProperty("UserId").GetString();b.Password=c.GetProperty("Password").GetString();return b.ConnectionString;}
static async Task<JsonElement> Inspect(string connection,bool requireGrant=true){await using var db=new NpgsqlConnection(connection);await db.OpenAsync();await using var tx=await db.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead);await using(var mode=new NpgsqlCommand("SET TRANSACTION READ ONLY; SET LOCAL statement_timeout='20s';",db,tx))await mode.ExecuteNonQueryAsync();
 const string sql="""
 SELECT jsonb_build_object('authorityRevision',(SELECT financial_revision FROM portfolio_financial.financial_authority),'cash',(SELECT coalesce(sum(b.balance),0) FROM portfolio_financial.ledger_account_balance b WHERE EXISTS(SELECT 1 FROM portfolio_financial.ledger_account a WHERE a.book_id=b.book_id AND a.account_id=b.account_id AND a.category='Cash')),'grant',(SELECT evidence FROM portfolio_financial.financial_encumbrance WHERE kind='EsDailyStandingGrant' AND status='Pending'),'pending',(SELECT count(*) FROM portfolio_financial.financial_encumbrance WHERE status='Pending'),'nonzeroCapacity',(SELECT count(*) FROM portfolio_financial.capacity_usage WHERE held<>0 OR working<>0 OR position<>0),'workingOrPosition',(SELECT count(*) FROM portfolio_financial.capacity_usage WHERE working<>0 OR position<>0),'reservations',(SELECT count(*) FROM portfolio_financial.capacity_reservation),'orders',(SELECT count(*) FROM trade.trade_order),'executions',(SELECT count(*) FROM trade.order_execution),'fills',(SELECT count(*) FROM trade.order_execution_fill),'closingClaims',(SELECT count(*) FROM portfolio_financial.broker_closing_basis_claim),'activeExecutions',(SELECT count(*) FROM trade.order_execution_active),'intents',(SELECT count(*) FROM portfolio_financial.broker_accounting_intent),'accepted',(SELECT count(*) FROM portfolio_financial.accepted_execution_capacity),'handoffs',(SELECT count(*) FROM trade.strategy_execution_handoff));
 """;
 await using var cmd=new NpgsqlCommand(sql,db,tx);using var data=JsonDocument.Parse((string)(await cmd.ExecuteScalarAsync())!);var facts=data.RootElement.Clone();
 await using(var cmdEvents=new NpgsqlCommand("SELECT e.eventversion,e.eventpayload FROM event_log e JOIN event_name_id n USING(eventnameid) WHERE n.eventname='EsDailyTradeExecutionChangedEvent' ORDER BY e.eventversion LIMIT 100001",db,tx))await using(var rows=await cmdEvents.ExecuteReaderAsync()){int count=0;while(await rows.ReadAsync()){if(++count>100000)throw new InvalidDataException("Event bound");var e=EventLogMessagePackCodec.Shared.Deserialize<EsDailyTradeExecutionChangedEvent>(rows.GetInt64(0),rows.GetFieldValue<byte[]>(1));if(e.Proposal is not null||e.Hold is not null||e.IntentId!=Guid.Empty||!string.IsNullOrEmpty(e.BrokerOrderId))throw new InvalidDataException("RETIRE.DURABLE_INTENT_PRESENT");}}
 await tx.CommitAsync();if(requireGrant&&facts.GetProperty("grant").ValueKind==JsonValueKind.Null)throw new InvalidDataException("Actual startup grant required");return facts;}
record Original(int Pid,long Started,string Path,string Sha);
record Packet(string Schema,Guid RunId,long Generation,DateTime BusinessUtc,string HostPath,string HostSha,string SetupPath,string SetupSha,string CredentialPath,string CredentialSha,string LedgerPath,string LedgerSha,EsDailyExecutionGrant Grant,RetireEsDailyStandingGrantCommand Command,Original Original,decimal ExpectedCash,ModulePin[] RuntimePins);
record ModulePin(string Name,string Sha);
static class Rules{
 public static EsDailyExecutionGrant ReadStoredGrant(JsonElement grant)=>Newtonsoft.Json.JsonConvert.DeserializeObject<EsDailyExecutionGrant>(grant.GetRawText())??throw new InvalidDataException("Actual durable grant required");
 public static bool OriginalExcluded(Original original){try{using var p=Process.GetProcessById(original.Pid);return p.HasExited||p.StartTime.ToUniversalTime().Ticks!=original.Started;}catch(ArgumentException){return true;}}
 public static void RequireNoDispatch(JsonElement f){foreach(var name in new[]{"workingOrPosition","reservations","orders","executions","fills","closingClaims","activeExecutions","intents","accepted","handoffs"})if(f.GetProperty(name).GetInt64()!=0)throw new InvalidDataException("RETIRE.NOT_PREDISPATCH_FLAT:"+name);if(f.GetProperty("pending").GetInt64()!=1)throw new InvalidDataException("Exactly one original startupgrant required");}
 public static void RequireEmptyLedger(JsonElement l,string account,Guid run,long generation){if(l.GetProperty("AccountAlias").GetString()!=account||l.GetProperty("IsolationScope").GetString()!="backtesting/"+run.ToString("N")+"/"+generation)throw new InvalidDataException("Exact isolated broker scope");foreach(var key in new[]{"Orders","Operations","Positions","Observations","QuoteReceipts","MatchReceipts"})if(l.GetProperty(key).GetArrayLength()!=0)throw new InvalidDataException("RETIRE.ORIGINAL_BROKER_NOT_UNUSED:"+key);if(l.TryGetProperty("Quarantines",out var q)&&q.ValueKind!=JsonValueKind.Null&&q.GetArrayLength()!=0)throw new InvalidDataException("Broker quarantine retained");}
 public static void RequireCoverage(BrokerSubmissionRecovery c,string account,decimal cash){if(c.AccountAlias!=account||!c.Account.Complete||c.Account.CashBalance!=cash||c.Orders.Length!=0||c.Receipts.Length!=0||c.Observations.Any(o=>o.Kind==BrokerObservationKind.Execution)||c.Account.Positions.Any(p=>p.SignedQuantity!=0))throw new InvalidDataException("RETIRE.ACTUAL_EMPTY_BROKER_COVERAGE_REQUIRED");}
}
