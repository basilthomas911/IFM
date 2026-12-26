using System.Text.Json;
using Ifm.SnapshotFinancialAggregateAdapter;
using Ifm.SnapshotNativeFeedOwner;
using Ifm.ResearchNormalPreparation;
using Ifm.SnapshotPreparedHistoryOwner;
using TomasAI.IFM.Application.Backtesting.CaseAccess;
using TomasAI.IFM.Application.Backtesting.CaseBindings;
using TomasAI.IFM.Application.Backtesting.CaseControl;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
namespace Ifm.FinancialPretradeOwner;
public static class PretradeAccessAuthor
{
 public static void ValidateShape(CaseAccessPolicy policy){using var shape=new CaseAccessSession(policy,()=>throw new InvalidOperationException("PRETRADE.POLICY.SHAPE_CHECK_MUST_NOT_ADMIT_EFFECTS"));}
 public static CaseAccessPolicy Author(ControlAttemptAddress at,RuntimeBindingRequest request,FinancialPretradeStaticInputs data,WorkerPinnedFile childPackage,WorkerPinnedFile casePin)
 {
  var target=request.Validate();if(at.RunId!=request.RunId||at.Generation!=request.Generation||at.SubmittedRequestSha256!=request.RequestSha256)throw new InvalidDataException("PRETRADE.ACCESS.EXACT_OWNED_TARGET_REQUIRED");
  CaseAccessPolicy? template=null;if(data.AccessPolicy is not null){WorkerV2Files.Verify(data.AccessPolicy);template=WorkerV2Files.ReadJson<CaseAccessPolicy>(data.AccessPolicy.Path,1048576);}
  WorkerV2Files.Verify(data.PreparationRecipe);var prep=WorkerV2Files.ReadJson<ResearchPreparationRecipe>(data.PreparationRecipe.Path,33554432);WorkerV2Files.Verify(data.NativeMappingInvocation);using var mapping=JsonDocument.Parse(WorkerV2Files.Read(data.NativeMappingInvocation.Path,33554432));var native=mapping.RootElement.GetProperty("Request").Deserialize<NativeFeedOwnedRequest>(WorkerV2Files.Json)??throw new InvalidDataException("PRETRADE.ACCESS.ORIGINAL_NATIVE_MAPPING_REQUIRED");
  bool LegacyHistoryPath(string path){var full=Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar);return new[]{Path.GetFullPath(data.OriginalPreparedOwnerRoot),Path.GetDirectoryName(Path.GetFullPath(prep.Fixture.Path))!}.Any(old=>full.Equals(old.TrimEnd(Path.DirectorySeparatorChar),StringComparison.OrdinalIgnoreCase)||full.StartsWith(old.TrimEnd(Path.DirectorySeparatorChar)+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase)||old.StartsWith(full+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase));}
  var readRoots=new HashSet<string>(StringComparer.OrdinalIgnoreCase){Path.GetDirectoryName(Path.GetFullPath(childPackage.Path))!,Path.GetDirectoryName(Path.GetFullPath(casePin.Path))!,Path.GetDirectoryName(Path.GetFullPath(native.Executable.Path))!};
  if(!data.PreparedConfigurationMode){readRoots.Add(Path.GetFullPath(data.OriginalPreparedOwnerRoot));readRoots.Add(Path.GetDirectoryName(Path.GetFullPath(prep.Fixture.Path))!);}
  foreach(var root in template?.ReadOnlyRoots??[])if(!data.PreparedConfigurationMode||!LegacyHistoryPath(root))readRoots.Add(Path.GetFullPath(root));
  var rules=new List<CaseAccessRule>{new("owned-file","provision",Path.Combine(target.MutableDirectory,"native")),new("owned-file","read",target.MutableDirectory,true),new("owned-file","write",target.MutableDirectory,true)};
  foreach(var rule in (template?.Rules??[]).Where(x=>x.Mode.Equals("read",StringComparison.OrdinalIgnoreCase)&&Path.IsPathFullyQualified(x.Destination))){var full=Path.GetFullPath(rule.Destination);if(data.PreparedConfigurationMode&&LegacyHistoryPath(full))continue;if(full.StartsWith(Path.GetFullPath(target.MutableDirectory)+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))continue;rules.Add(rule with{Destination=full});}
  if(data.PreparedConfigurationMode){var funding=data.PreparedFundingRecipe??throw new InvalidDataException("PRETRADE.ACCESS.PREPARED_FUNDING_REQUIRED");WorkerV2Files.Verify(funding);rules.Add(new("owned-file","read",funding.Path,false,funding.Bytes,funding.Sha256));readRoots.Add(Path.GetDirectoryName(Path.GetFullPath(funding.Path))!);}
  else{var original=WorkerV2Files.ReadJson<PreparedReadOnlySourceRecipe>(prep.ReadonlySourceRecipe.Path,1048576);foreach(var file in original.Files)rules.Add(new("owned-file","read",file.Path,false,file.Bytes,file.Sha256));}
  foreach(var file in new[]{native.Archive,native.OriginalDefinitions}){rules.Add(new("owned-file","read",file.Path,false,file.Bytes,file.Sha256));readRoots.Add(Path.GetDirectoryName(Path.GetFullPath(file.Path))!);}
  rules.Add(new("native-archive","read",native.Archive.Path,false,native.Archive.Bytes,native.Archive.Sha256));
  foreach(var root in readRoots){if(Path.GetFullPath(target.MutableDirectory).StartsWith(root.TrimEnd(Path.DirectorySeparatorChar)+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("PRETRADE.ACCESS.WRITABLE_ROOT_INSIDE_IMMUTABLE_INPUTS");rules.Add(new("owned-file","read",root,true));}
  foreach(var cap in new[]{"native-process","native-library"})rules.Add(new(cap,"read",native.Executable.Path,false,native.Executable.Bytes,native.Executable.Sha256));rules.Add(new("native-process","provision",native.Executable.Path));rules.Add(new("native-library","read",Path.GetDirectoryName(native.Executable.Path)!,true));
  var postgres=$"postgres://{request.PostgresHost}:{request.PostgresPort}/{target.PostgresDatabase}/{target.RuntimePrincipal}";
  foreach(var mode in new[]{"connect","read","write"})rules.Add(new("postgres-application",mode,postgres));
  var route=request.NatsUrl+"/"+target.RuntimePrincipal;foreach(var mode in new[]{"connect","read","write"})rules.Add(new("nats-socket",mode,route));rules.Add(new("nats-application","connect",route));foreach(var mode in new[]{"publish","write","subscribe"})rules.Add(new("nats-wire",mode,route));
  WorkerV2Files.Verify(data.CaseSetupBlueprint);var blueprint=WorkerV2Files.ReadJson<Ifm.SnapshotFinancialCaseSetup.FinancialCaseSetupBlueprint>(data.CaseSetupBlueprint.Path,1048576);blueprint.Recipe.Validate();
  if(data.AccountAlias is not null&&data.AccountAlias!=blueprint.Recipe.AccountAlias)throw new InvalidDataException("PRETRADE.ACCESS.ORIGINAL_CASE_ACCOUNT_REQUIRED");
  if(blueprint.Recipe.PortfolioId!=prep.PortfolioId||blueprint.Recipe.FundId!=prep.FundId||blueprint.ValueDate!=prep.ValueDate)throw new InvalidDataException("PRETRADE.ACCESS.ORIGINAL_CASE_PORTFOLIO_FUND_REQUIRED");
  var callbacks=new FinancialBrokerCallbackScope(blueprint.Recipe.AccountAlias,blueprint.Recipe.PortfolioId,blueprint.Recipe.FundId);
  if(data.SelectedExitAtrSeed is{} seed){if(!data.PreparedConfigurationMode)throw new InvalidDataException("PRETRADE.ACCESS.SELECTED_ATR_PREPARED_MODE_REQUIRED");seed.Validate();if(seed.OriginalSourceSha256!=native.Archive.Sha256)throw new InvalidDataException("PRETRADE.ACCESS.SELECTED_ATR_SOURCE_MISMATCH");rules.Add(new("owned-file","read",seed.CompletedBars.Path,false,seed.CompletedBars.Bytes,seed.CompletedBars.Sha256));readRoots.Add(Path.GetDirectoryName(Path.GetFullPath(seed.CompletedBars.Path))!);}
  var nats=CompiledFinancialRoster.Build(childPackage,route,at.RunId,at.Generation,callbacks,data.SelectedExitAtrSeed is not null)
   .Concat(FinancialPreparedHistoryRoster.Build(prep with{AccountAlias=blueprint.Recipe.AccountAlias},at.RunId).Select(x=>new CaseAccessNatsRule(route,x.Operation,x.Pattern)))
   .Concat(FinancialFuturesReferenceRoster.Build(prep.Contract).Select(x=>new CaseAccessNatsRule(route,x.Operation,x.Pattern)))
   .Concat(FinancialPortfolioSourceRoster.Build(blueprint.Recipe.PortfolioId,blueprint.Recipe.FundId,blueprint.Recipe.PolicyId).Select(x=>new CaseAccessNatsRule(route,x.Operation,x.Pattern)))
   .Concat(FinancialOwnedHandlerRoster.Build(blueprint.Recipe.PortfolioId,blueprint.Recipe.FundId,blueprint.Recipe.PolicyId).Select(x=>new CaseAccessNatsRule(route,x.Operation,x.Pattern)))
   .Concat(data.SelectedExitAtrSeed is null?[]:FinancialPreparedAtrRoster.Build(prep.Contract,prep.ValueDate).Select(x=>new CaseAccessNatsRule(route,x.Operation,x.Pattern)))
   .Distinct().ToArray();
  var policy=new CaseAccessPolicy(1,new(at.RunId,at.Generation,at.OwnerEpoch,at.SubmittedRequestSha256,at.ResolvedCaseSha256),rules.Distinct().ToArray(),template?.MaximumReceipts??4096,template?.MaximumCounters??4096,nats,readRoots.ToArray());
  ValidateShape(policy);return policy;
 }
}
