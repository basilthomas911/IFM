using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.Backtesting.Trading;
using TomasAI.IFM.Application.Backtesting.Worker.Trading;
using TomasAI.IFM.Application.EventSourcing;
using TomasAI.IFM.Application.Storage.Composition;
using TomasAI.IFM.Application.Storage.EventSourceDb;
using TomasAI.IFM.Application.TradeBroker;
using TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Persistence;
using TomasAI.IFM.Domain.Portfolio.Shared.Execution.EsDaily;
using TomasAI.IFM.Framework.TradeBroker.InteractiveBrokers.Emulator.BrokerAccount;
using TomasAI.IFM.Framework.TradeBroker.InteractiveBrokers.Emulator.Engine;
using TomasAI.IFM.Framework.TradeBroker.InteractiveBrokers.Emulator.OrderExecution;

namespace Ifm.ResidentUnusedGrantRetirement;
public sealed record Pin(string Path,string Sha256);
public sealed record HostIdentity(int ProcessId,long StartedUtcTicks,string ExecutablePath,string ExecutableSha256);
public sealed record Exclusion(string Contract,Guid RunId,long Generation,Guid SourceEpoch,bool PhysicalExclusionComplete,HostIdentity OriginalHost);
public sealed record Invocation(int Version,string Mode,UnusedGrantScope Scope,string ConnectionString,string ExpectedRole,string DatabaseMarker,
 Pin Ledger,Pin FinancialSetup,Pin ExpectedGrant,Pin SourceProof,Pin OriginalHostLaunch,Pin PhysicalExclusion,
 string ExpectedRetirementModuleSha256,string OutputDirectory,Pin? QualificationProof=null,Pin? DatabaseIdentity=null);
public sealed record QualificationProof(string Contract,bool Qualified,bool FreshFakeScope,bool ActualNormalRetirement,
 Guid ScopeRunId,string HelperSha256,string RetirementModuleSha256,string EconomicsSha256,string PackageIdentitySha256);

public static class Program
{
 internal static readonly Guid FreshQualificationRun=new("c85e932a-f3d5-4510-ae9e-37191f998af0");
 internal static readonly JsonSerializerOptions Json=new(){PropertyNameCaseInsensitive=true,WriteIndented=true,Converters={new JsonStringEnumConverter()}};
 internal static string Hash(byte[] bytes)=>Convert.ToHexStringLower(SHA256.HashData(bytes));
 internal static BacktestingNormalFinancialSettings ReadSettings(byte[] bytes)
 {
  using var doc=JsonDocument.Parse(bytes);
  if(doc.RootElement.TryGetProperty("FinancialSettings",out _))return JsonSerializer.Deserialize<BacktestingPreparedFinancialHostSetup>(bytes,Json)!.FinancialSettings;
  var setup=JsonSerializer.Deserialize<BacktestingResidentFinancialSetup>(bytes,Json)??throw new InvalidDataException("Financial setup required");
  if(!setup.Enabled||setup.SourceProfile!=BacktestingResidentFinancialSourceProfile.PreparedHistoricalRam)Guards.Fail("ORIGINAL_PREPARED_RAM_FINANCIAL_SETUP_REQUIRED");
  return setup.Host?.FinancialSettings??setup.Settings??throw new InvalidDataException("Explicit original economics required");
 }
 internal static BacktestingNormalFinancialSettings BindRecordedAccount(BacktestingNormalFinancialSettings settings,string account,Guid run)
 {
  // Exact two existing normal creator forms: resident seed alias, or isolated qualification alias.
  if(account!=settings.Account&&account!=settings.Account+"-"+run.ToString("N"))Guards.Fail("RECORDED_NORMAL_ACCOUNT_REQUIRED");
  return settings with{Account=account};
 }
 internal static byte[] Pinned(Pin pin)
 {
  if(!System.IO.Path.IsPathFullyQualified(pin.Path)||pin.Sha256.Length!=64)Guards.Fail("ABSOLUTE_PIN_REQUIRED");
  for(var at=System.IO.Path.GetFullPath(pin.Path);!string.IsNullOrEmpty(at);at=System.IO.Path.GetDirectoryName(at))
   if((File.GetAttributes(at)&FileAttributes.ReparsePoint)!=0)Guards.Fail("REPARSE_POINT_REJECTED");
  var info=new FileInfo(pin.Path);if(info.Length is<=0 or>268435456)Guards.Fail("PIN_SIZE_LIMIT");
  var bytes=File.ReadAllBytes(pin.Path);if(!string.Equals(Hash(bytes),pin.Sha256,StringComparison.OrdinalIgnoreCase))Guards.Fail("PIN_CHANGED");return bytes;
 }
 internal static void RequireSource(Invocation input,JsonElement proof)
 {
  var s=input.Scope;
  if(input.Mode=="Qualification"&&proof.TryGetProperty("ScopeSource",out var scopes))
  {
   if(scopes.GetArrayLength()!=1||scopes[0].GetProperty("scope_id").GetGuid()!=s.RunId||scopes[0].GetProperty("source_epoch").GetGuid()!=s.SourceEpoch||proof.GetProperty("ApprovedOrSelected").GetInt32()!=0)Guards.Fail("EXACT_CAPTURED_QUALIFICATION_SOURCE_REQUIRED");
   var snapshots=scopes[0].GetProperty("snapshots").GetInt32();var count=0;
   foreach(var op in proof.GetProperty("OperatorSummary").EnumerateArray())
   {
    if(op.GetProperty("execution_status").GetString()!="Evaluated"||op.GetProperty("business_decision").GetString() is "RiskApproved" or "Selected" or "Composed")Guards.Fail("NO_QUALIFICATION_APPROVED_HANDOFF_REQUIRED");
    count+=op.GetProperty("count").GetInt32();
   }
   if(snapshots<1||count!=snapshots*5)Guards.Fail("COMPLETE_CAPTURED_QUALIFICATION_ACTORS_REQUIRED");return;
  }
  if(input.Mode=="Qualification"&&proof.TryGetProperty("Contract",out var contract)&&contract.GetString()=="UnusedGrant.FreshFakeScope.v1")
  {
   if(proof.GetProperty("Contract").GetString()!="UnusedGrant.FreshFakeScope.v1"||proof.GetProperty("RunId").GetGuid()!=s.RunId||
    proof.GetProperty("Generation").GetInt64()!=s.Generation||proof.GetProperty("SourceEpoch").GetGuid()!=s.SourceEpoch||
    !proof.GetProperty("NoRiskApproved").GetBoolean()||proof.GetProperty("FinancialProposals").GetInt32()!=0||proof.GetProperty("FinancialReceipts").GetInt32()!=0||!proof.GetProperty("NormalUnusedGrantProvisioned").GetBoolean())Guards.Fail("FRESH_FAKE_SCOPE_PROOF_REQUIRED");
   return;
  }
  if(proof.GetProperty("schema").GetString()!="Backtesting.ResidentDisplay.v1"||proof.GetProperty("runId").GetGuid()!=s.RunId||
   proof.GetProperty("generation").GetInt64()!=s.Generation||proof.GetProperty("sourceEpoch").GetGuid()!=s.SourceEpoch||
   !proof.GetProperty("runComplete").GetBoolean()||proof.GetProperty("hasMore").GetBoolean()||
   proof.GetProperty("rows").GetArrayLength()!=proof.GetProperty("totalRows").GetInt32())Guards.Fail("COMPLETE_ORIGINAL_FAILED_SOURCE_PROOF_REQUIRED");
  if(proof.GetProperty("executionOutcome").GetString()!="Failed")Guards.Fail("ORIGINAL_FAILED_RUN_REQUIRED");
  foreach(var row in proof.GetProperty("rows").EnumerateArray())
  {
   if(row.GetProperty("operators").GetArrayLength()!=5)Guards.Fail("FIVE_ORIGINAL_SOURCE_ACTORS_REQUIRED");
   foreach(var op in row.GetProperty("operators").EnumerateArray())
    if(op.TryGetProperty("businessDecision",out var decision)&&decision.GetString()=="RiskApproved")Guards.Fail("NO_APPROVED_HANDOFF_REQUIRED");
  }
  if(proof.TryGetProperty("financialView",out var financial)&&financial.ValueKind==JsonValueKind.Object&&
   financial.TryGetProperty("receipts",out var receipts)&&receipts.GetArrayLength()!=0)Guards.Fail("NO_FINANCIAL_RECEIPTS_REQUIRED");
 }
 internal static void RequireExcluded(Invocation input)
 {
  var exclusion=JsonSerializer.Deserialize<Exclusion>(Pinned(input.PhysicalExclusion),Json)??throw new InvalidDataException("Exclusion required");
  var s=input.Scope;var h=exclusion.OriginalHost;
  if(exclusion.Contract!="UnusedGrant.PhysicalExclusion.v1"||exclusion.RunId!=s.RunId||exclusion.Generation!=s.Generation||
   exclusion.SourceEpoch!=s.SourceEpoch||!exclusion.PhysicalExclusionComplete||h.ProcessId<=0||h.StartedUtcTicks<=0)Guards.Fail("EXACT_PHYSICAL_EXCLUSION_REQUIRED");
  using var launch=JsonDocument.Parse(Pinned(input.OriginalHostLaunch));var original=launch.RootElement;
  if(original.GetProperty("ProcessId").GetInt32()!=h.ProcessId||original.GetProperty("StartedUtc").GetDateTimeOffset().UtcTicks!=h.StartedUtcTicks||
   original.GetProperty("Executable").GetString()!=h.ExecutablePath||original.GetProperty("ExecutableSha256").GetString()!=h.ExecutableSha256)
   Guards.Fail("ORIGINAL_HOST_IDENTITY_MISMATCH");
  _=Pinned(new(h.ExecutablePath,h.ExecutableSha256));
  RequireOriginalProcessAbsent(h);
 }
 internal static void RequireOriginalProcessAbsent(HostIdentity h)
 {try{using var live=Process.GetProcessById(h.ProcessId);if(live.StartTime.ToUniversalTime().Ticks==h.StartedUtcTicks)Guards.Fail("ORIGINAL_HOST_STILL_ALIVE");}catch(ArgumentException){}}
 internal static void RequireQualification(QualificationProof? q,UnusedGrantScope s,string helper,string module,string economics,string package="package")
 {
  if(q is null||q.Contract!="UnusedGrant.FreshScopeQualification.v1"||!q.Qualified||!q.FreshFakeScope||!q.ActualNormalRetirement||
   q.ScopeRunId==s.RunId||q.ScopeRunId==Guid.Empty||q.HelperSha256!=helper||q.RetirementModuleSha256!=module||q.EconomicsSha256!=economics||q.PackageIdentitySha256!=package)
   Guards.Fail("MATCHING_SEPARATE_FRESH_SCOPE_QUALIFICATION_REQUIRED");
 }
 internal static void RequireDatabaseIdentity(Invocation input,string database,string role,string owner,string? marker)
 {
  if(database!="ifm_ram_"+input.Scope.RunId.ToString("N")||role!=input.ExpectedRole)Guards.Fail("EXACT_PRIVATE_DATABASE_IDENTITY_REQUIRED");
  if(!string.IsNullOrEmpty(input.DatabaseMarker))
  {if(marker!=input.DatabaseMarker||!marker.EndsWith("|"+input.Scope.RunId.ToString("N"),StringComparison.Ordinal))Guards.Fail("EXACT_PRIVATE_DATABASE_MARKER_REQUIRED");return;}
  if(input.Mode!="Qualification"||input.Scope.RunId!=FreshQualificationRun||role!=database||owner!=role||marker is not null||input.DatabaseIdentity is null)Guards.Fail("EXACT_FRESH_DATABASE_OWNER_REQUIRED");
  using var proof=JsonDocument.Parse(Pinned(input.DatabaseIdentity));var p=proof.RootElement;
  if(p.GetProperty("Database").GetString()!=database||p.GetProperty("OwnerRole").GetString()!=owner||p.GetProperty("DatabaseMarker").ValueKind!=JsonValueKind.Null||
   p.GetProperty("ScopeEpoch").GetGuid()!=input.Scope.SourceEpoch||p.GetProperty("FinancialRevision").GetInt64()!=input.Scope.FinancialRevision)Guards.Fail("PINNED_FRESH_DATABASE_IDENTITY_REQUIRED");
 }
 public static async Task<int> Main(string[] args)
 {
  if(args.Length==1&&args[0]=="--guard-tests")return GuardTests.Run();
  if(args.Length==5&&args[0]=="--constructor-check")return ConstructorCheck.Run(new(args[1],args[2]),new(args[3],args[4]));
  if(args.Length!=3||args[0] is not("--preflight" or "--qualify" or "--retire-unused"))throw new ArgumentException("--preflight|--qualify|--retire-unused invocation.json sha256; or --guard-tests");
  var input=JsonSerializer.Deserialize<Invocation>(Pinned(new(args[1],args[2])),Json)??throw new InvalidDataException("Invocation required");
  Guards.Scope(input.Scope);var s=input.Scope;
  var dsn=new NpgsqlConnectionStringBuilder(input.ConnectionString);
  var qualifying=input.Mode=="Qualification";
  if(input.Version!=1||input.Mode is not("Qualification" or "Retained")||args[0]=="--qualify"&&!qualifying||args[0]=="--retire-unused"&&qualifying||
   dsn.Host!="127.0.0.1"||dsn.Port<=0||!string.IsNullOrEmpty(dsn.Username)&&dsn.Username!=input.ExpectedRole||
   dsn.Database!="ifm_ram_"+s.RunId.ToString("N")||qualifying&&s.RunId!=FreshQualificationRun||
   !(input.ExpectedRole==dsn.Database||input.ExpectedRole.StartsWith("ifm_bt_",StringComparison.Ordinal))||
   (string.IsNullOrEmpty(input.DatabaseMarker)?(!qualifying||input.DatabaseIdentity is null):!input.DatabaseMarker.EndsWith("|"+s.RunId.ToString("N"),StringComparison.Ordinal))||
   !System.IO.Path.IsPathFullyQualified(input.OutputDirectory)||Directory.Exists(input.OutputDirectory))Guards.Fail("EXACT_ISOLATED_TARGET_REQUIRED");
  RequireExcluded(input);
  using(var source=JsonDocument.Parse(Pinned(input.SourceProof)))RequireSource(input,source.RootElement);
  var pinned=JsonSerializer.Deserialize<EsDailyExecutionGrant>(Pinned(input.ExpectedGrant),Json)??throw new InvalidDataException("Pinned grant required");
  Guards.Grant(s,pinned,pinned);
  var settings=BindRecordedAccount(ReadSettings(Pinned(input.FinancialSetup)),s.Account,s.RunId);
  var checkpoint=JsonSerializer.Deserialize<EmulatorLedgerCheckpoint>(Pinned(input.Ledger),Json)??throw new InvalidDataException("Existing ledger required");
  Guards.Checkpoint(s,checkpoint);Guards.Economics(s,settings,checkpoint);
  var helperHash=Hash(File.ReadAllBytes(typeof(Program).Assembly.Location));
  var moduleHash=Hash(File.ReadAllBytes(typeof(EsDailyStandingGrantRetirement).Assembly.Location));
  if(!string.Equals(moduleHash,input.ExpectedRetirementModuleSha256,StringComparison.OrdinalIgnoreCase))Guards.Fail("QUALIFIED_RETIREMENT_MODULE_CHANGED");
  var modules=Directory.GetFiles(System.IO.Path.GetDirectoryName(typeof(EsDailyStandingGrantRetirement).Assembly.Location)!,"*.dll")
   .Where(p=>!string.Equals(p,typeof(Program).Assembly.Location,StringComparison.OrdinalIgnoreCase)).OrderBy(System.IO.Path.GetFileName,StringComparer.Ordinal)
   .Select(p=>new{Name=System.IO.Path.GetFileName(p),Sha256=Hash(File.ReadAllBytes(p))}).ToArray();
  var packageIdentity=Hash(JsonSerializer.SerializeToUtf8Bytes(modules,Json));
  var economicsHash=Hash(JsonSerializer.SerializeToUtf8Bytes(settings with{Account="QUALIFIED_NO_EXPOSURE_PROFILE"},Json));
  if(!qualifying&&args[0]=="--retire-unused")
  {
   var qualified=input.QualificationProof is null?null:JsonSerializer.Deserialize<QualificationProof>(Pinned(input.QualificationProof),Json);
   RequireQualification(qualified,s,helperHash,moduleHash,economicsHash,packageIdentity);
  }
  Directory.CreateDirectory(input.OutputDirectory);
  async Task Evidence(string name,object value,CancellationToken ct)
  {await using var f=new FileStream(System.IO.Path.Combine(input.OutputDirectory,name),FileMode.CreateNew,FileAccess.Write,FileShare.Read);await JsonSerializer.SerializeAsync(f,value,value.GetType(),Json,ct);await f.FlushAsync(ct);f.Flush(true);}
  using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(60));var token=timeout.Token;
  try
  {
   PersistedEventIdentityCatalog.RegisterProductionClosure(typeof(EsDailyStandingGrantStore).Assembly);
   var clock=new ReplayTimeProvider(new DateTimeOffset(s.BusinessUtc),new(s.RunId,s.Generation));
   var barrier=new ReplayCausalBarrier(clock.Identity);var work=new ReplayCausalWorkRegistry(clock,barrier);work.RequireFrames();
   var root=barrier.BeginFrame(clock.Identity,1);using var frame=work.EnterRoot(root);
   var tx=new PostgresEventTransaction(ApplicationStorageConnections.CreatePostgres(input.ConnectionString),timeProvider:clock);
   var target=await tx.ExecuteReadOnlySnapshotAsync((db,ct)=>db.ScalarAsync("SELECT json_build_object('Database',current_database(),'Role',current_user,'Owner',pg_get_userbyid(datdba),'Marker',shobj_description(oid,'pg_database'))::text FROM pg_database WHERE datname=current_database()",[],ct),token);
   using(var identity=JsonDocument.Parse((string?)target??throw new InvalidDataException("Database identity required")))
   {var p=identity.RootElement;RequireDatabaseIdentity(input,p.GetProperty("Database").GetString()!,p.GetProperty("Role").GetString()!,p.GetProperty("Owner").GetString()!,p.GetProperty("Marker").GetString());}
   RequireExcluded(input);_=Pinned(input.Ledger);
   using var store=new FileEmulatorLedgerStore(input.Ledger.Path);
   _=Pinned(input.Ledger); // Re-pin after acquiring the existing exclusive ledger owner.
   var loaded=store.Load()??throw new InvalidDataException("Existing checkpoint required; initialization/reset forbidden");
   Guards.Checkpoint(s,loaded);Guards.Economics(s,settings,loaded);
   var ec=new BacktestingEmulatorClock(clock);
   var scenario=ec.CreateScenario(settings.Account,settings.InitialCapitalUsd,settings.CommissionPerContractSideUsd,settings.MaximumQuoteAge,
    settings.FuturesCashPolicy,settings.IntradayFuturesMarginPerContractUsd,settings.SlippageTicks,settings.BrokerResponseLatency)with{CapitalPolicyVersion=settings.CapitalPolicyVersion};
   var ledger=new EmulatorLedger(scenario,ec,store);
   var broker=new InteractiveBrokersEmulatorTradeBroker(new EmulatedOrderExecutionBroker(ledger),new EmulatedBrokerAccount(ledger),NullLogger.Instance,clock);
   var execute=args[0]!="--preflight";
   var result=await UnusedGrantRetirement.RunAsync(s,pinned,tx,clock,broker,()=>RequireExcluded(input),Evidence,execute,token);
   await Evidence("result.json",new{Contract="UnusedGrant.Result.v1",Mode=input.Mode,Qualified=execute,ActualNormalRetirement=execute,
    ScopeRunId=s.RunId,HelperSha256=helperHash,RetirementModuleSha256=moduleHash,EconomicsSha256=economicsHash,PackageIdentitySha256=packageIdentity,Modules=modules,Result=result,
    OriginalFailedRunRemainsFailed=true,OriginalSourceJoined=false,FullCrashRecoveryQualified=false},token);
   if(qualifying&&execute)await Evidence("qualification-proof.json",new QualificationProof("UnusedGrant.FreshScopeQualification.v1",true,true,true,s.RunId,helperHash,moduleHash,economicsHash,packageIdentity),token);
   root.CompleteAfterDurableEffectsRegistered();await barrier.WaitForQuiescenceAsync(token);Console.WriteLine(execute?"Normal unused-grant retirement confirmed.":"Read-only unused-grant preflight passed; no retirement.");return 0;
  }
  catch(Exception error){await Evidence("failure.json",new{Qualified=false,Code=error.Message,ResourcesRetained=true,OriginalFailedRunRemainsFailed=true,FullCrashRecoveryQualified=false},CancellationToken.None);return 2;}
 }
}
