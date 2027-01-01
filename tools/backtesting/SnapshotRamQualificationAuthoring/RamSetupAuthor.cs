using TomasAI.IFM.Shared.EventModelActor;
using System.Security.Cryptography;
using System.Text.Json;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.Backtesting.Worker.Preparation;
using TomasAI.IFM.Application.Backtesting.Worker.Trading;
using TomasAI.IFM.Application.MarketData.Rust.Delivery;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.MarketData.Definitions;
namespace Ifm.SnapshotRamQualificationAuthoring;
/// <summary>Cold data authoring only; creates no connection, account, grant, order, receipt or service.</summary>
public static class RamSetupAuthor
{
 public static BacktestingPreparedFinancialHostSetup Build(string authoringDirectory,string preparedPayloadPath,
  string workspace,string mutableRoot,IReadOnlyDictionary<string,string?> configurationTemplates,
  string recoveryQualificationPath,string recoveryQualificationSha256)
 {
  foreach(var path in new[]{authoringDirectory,preparedPayloadPath,workspace,mutableRoot,recoveryQualificationPath})
   if(!Path.IsPathFullyQualified(path))throw new ArgumentException("Explicit absolute authoring paths required.");
  var options=EsDailySnapshotJson.CreateOptions();options.PropertyNameCaseInsensitive=true;
  T Read<T>(string name)=>JsonSerializer.Deserialize<T>(File.ReadAllBytes(Path.Combine(authoringDirectory,name)),options)
   ??throw new InvalidDataException("Missing authoring input: "+name);
  var deployment=Read<BacktestingPreparedDeploymentInput>("deployment-body.original.json");
  var recipe=Read<ReplayPortfolioFinancialBaselineRecipe>("financial-baseline-recipe.json");
  var settings=Read<BacktestingNormalFinancialSettings>("financial-settings.json");
  using var payload=JsonDocument.Parse(File.ReadAllBytes(preparedPayloadPath));var root=payload.RootElement;
  var date=DateOnly.Parse(root.GetProperty("SessionDate").GetString()!,System.Globalization.CultureInfo.InvariantCulture);
  var instrument=root.GetProperty("Instruments").EnumerateArray().Single(x=>x.GetProperty("Root").GetString()=="ES");
  var contract=instrument.GetProperty("Contract").GetString()!;var id=instrument.GetProperty("InstrumentId").GetUInt32();
  var publisher=root.GetProperty("ReplayRecords")[0].GetProperty("PublisherId").GetUInt16();
  var bull=root.GetProperty("StrategyTemplates").EnumerateArray().Single(x=>x.GetProperty("Strategy").GetString()=="MorningBull");
  if(bull.GetProperty("PolicyDeclarations").GetProperty("ProtectionConstruction").GetProperty("ExitPolicyVersion").GetString()!=EsDailyExitPolicyVersions.MorningBullDualEntryThresholdExp050)
   throw new InvalidDataException("Exact selected Morning Bull Exponential050 fixture required.");
  if(deployment.Request.SessionId.Date!=date||deployment.Request.SessionId.Contract!=contract||
     recipe.PeriodStart>date||recipe.PeriodEnd<date||settings.Account!=recipe.AccountAlias)
   throw new InvalidDataException("Saved authoring and selected prepared session differ.");
  var session=deployment.Request.SessionId with{ScopeId=Guid.NewGuid()};var guardId=Guid.NewGuid();
  var request=deployment.Request with{
   SessionId=session,ExpectedAssignmentRevision=0,PreparedConfiguration=null,PublishExecutionCatalog=true,
   Portfolio=deployment.Request.Portfolio with{ParameterSetId=Guid.NewGuid(),Version=1,AccountAlias=settings.Account,
    PortfolioId=recipe.PortfolioId,FundId=recipe.FundId,SingleActorExecution=null},
   Strategies=deployment.Request.Strategies.Select(s=>s with{ParameterSetId=Guid.NewGuid(),Version=1,
    Workflow=EsDailyExecutionCatalog.Workflow(s.Kind,deployment.StopRiskPolicy,s.Workflow?.Deployment.Version??1)}).ToArray(),
   Filter=deployment.Request.Filter with{ParameterSetId=Guid.NewGuid(),Version=1},GuardSetId=guardId,GuardVersion=1,
   // Prepared deployment supplies its frozen guard; a calibration command is deliberately absent.
   GuardCalculation=deployment.Request.GuardCalculation is {} calculation ? calculation with{EntityId=session.HistoryId,CommandId=Guid.NewGuid(),
    Subject=new(ActorType.Command,CalculateEsDailyGuardCommand.Actor,CalculateEsDailyGuardCommand.Verb,session.HistoryId.Format())} : null!,
   Activation=deployment.Request.Activation with{SourceEpoch=Guid.NewGuid(),CaptureOnly=true}
  };
  deployment=new(request,deployment.Guard with{ParameterSetId=guardId,Version=1},deployment.StopRiskPolicy);
  recipe=recipe with{BaselineIdentity=Guid.NewGuid()};
  // The archive contains later definitions too. Select the genuine latest record known at the first source cut;
  // never import future records or alter provider timestamps to make them appear available.
  var firstAvailableNs=root.GetProperty("ReplayRecords")[0].GetProperty("AvailableNs").GetUInt64();
  var selectedDefinition=File.ReadLines(Path.Combine(authoringDirectory,"definitions.prepared.jsonl")).Where(l=>!string.IsNullOrWhiteSpace(l)).Select(line=>{
   using var doc=JsonDocument.Parse(line);return ExactInstrumentDefinition.Parse(doc.RootElement.GetProperty("Dataset").GetString()!,doc.RootElement.GetProperty("Json").GetString()!);
  }).Where(d=>!d.Deleted&&d.InstrumentClass=="F"&&d.Asset=="ES"&&d.InstrumentId==id&&d.PublisherId==publisher&&
    Math.Max(d.EventNanoseconds,d.ReceivedNanoseconds)<=firstAvailableNs)
   .OrderByDescending(d=>Math.Max(d.EventNanoseconds,d.ReceivedNanoseconds)).ThenByDescending(d=>d.EventNanoseconds).FirstOrDefault()
   ??throw new InvalidDataException("Exact genuine ES futures definition unavailable at the prepared source cut.");
  if(selectedDefinition.Asset+(selectedDefinition.Summary.MaturityDate?.ToString("yyyyMMdd",System.Globalization.CultureInfo.InvariantCulture))!=contract)
   throw new InvalidDataException("Selected as-of provider definition does not identify the prepared contract.");
  ExactInstrumentDefinition[] definitions=[selectedDefinition];
  var bytes=File.ReadAllBytes(Path.Combine(authoringDirectory,"funding.json"));using var fundingJson=JsonDocument.Parse(bytes);
  var funding=EsDailyFundingRecipeContract.Bind(bytes,Convert.ToHexStringLower(SHA256.HashData(bytes)),
   fundingJson.RootElement.GetProperty("publicationReference").GetString()!,new(128,4194304,100000));
  var auditBytes=File.ReadAllBytes(Path.Combine(authoringDirectory,"audit-profile.json"));
  if(Convert.ToHexStringLower(SHA256.HashData(auditBytes))!="149ed5c100afc4543c7f41f2aecd174f1d264ec6e6f669217daa498cd669ed67")
   throw new InvalidDataException("Exact qualified bounded audit profile required.");
  using var auditProfile=JsonDocument.Parse(auditBytes);var audit=auditProfile.RootElement.GetProperty("audit");
  var qualifiedConfiguration=configurationTemplates.ToDictionary(pair=>pair.Key,pair=>pair.Value,StringComparer.OrdinalIgnoreCase);
  foreach(var key in new[]{"MaximumItems","MaximumBytes","MaximumEvaluations","MaximumTrackingBytes","MaximumDiagnostics","AppendTimeoutMilliseconds","AppendJoinTimeoutMilliseconds","ShutdownTimeoutMilliseconds"})
   qualifiedConfiguration["AppSettings:EsDailySnapshot:Audit:"+key]=audit.GetProperty(char.ToLowerInvariant(key[0])+key[1..]).GetInt64().ToString(System.Globalization.CultureInfo.InvariantCulture);
  var setup=new BacktestingPreparedFinancialHostSetup(workspace,mutableRoot,new(qualifiedConfiguration),settings,recipe,deployment,
   new(contract,id,publisher,MarketDataLane.FuturesGlbx),definitions,funding,
   new("RamQualification",Path.Combine(mutableRoot,"source-join.json"),4096,4096,10000,100000,16777216,
    root.GetProperty("InitialSeed").GetProperty("PrefixLastOrdinal").GetInt64()),4096,4,8388608,
   recoveryQualificationPath,recoveryQualificationSha256);
  setup.Validate();
  _=TomasAI.IFM.Domain.Reference.ParameterSets.EsDaily.EsDailyDeploymentCommands.Hash(deployment); // Cold exact-contract preflight, before any financial allocation.
  return setup;
 }
}
