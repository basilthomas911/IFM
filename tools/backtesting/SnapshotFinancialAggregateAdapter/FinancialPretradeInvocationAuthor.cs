using System.Collections.Immutable;
using System.Text.Json;
using System.Buffers.Binary;
using System.Security.Cryptography;
using Ifm.FinancialPretradeController;
using Ifm.ResearchNormalPreparation;
using Ifm.SnapshotFinancialOwnedInvocation;
using Ifm.SnapshotFinancialNormalRoot;
using Ifm.SnapshotFinancialOwnedComposition;
using Ifm.SnapshotFinancialComposition;
using Ifm.SnapshotFinancialCaseSetup;
using Ifm.SnapshotFinancialNativeJournal;
using Ifm.SnapshotFinancialNativePublication;
using Ifm.SnapshotNativeFeedOwner;
using Ifm.SnapshotNormalQualification;
using TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
using TomasAI.IFM.Application.Backtesting.CaseBindings;
using TomasAI.IFM.Application.Backtesting.CaseSupervision;
using TomasAI.IFM.Application.MarketData.Databento.Historical;
using TomasAI.IFM.Application.Storage.EventSourceDb;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Shared.EventModelActor;
namespace Ifm.SnapshotFinancialAggregateAdapter;
public sealed record FinancialPretradeAuthoringRequest(WorkerPinnedFile StaticInputs,WorkerPinnedFile ChildPackage,WorkerPinnedFile ChildAssembly,WorkerPinnedFile Case,WorkerPinnedFile Profile,WorkerPinnedFile EffectPolicy,WorkerPinnedFile Clock,WorkerPinnedFile RuntimeBindings,WorkerPinnedFile Provisioning,WorkerPinnedFile Budget,PretradeControlManifest Control,string MutableDirectory,string ProtocolDirectory);
public sealed record FinancialPretradeStaticInputs(WorkerPinnedFile PreparationRecipe,WorkerPinnedFile NativeMappingInvocation,WorkerPinnedFile Calibration,WorkerPinnedFile NativeOwnershipQualification,WorkerPinnedFile CaseSetupBlueprint,WorkerPinnedFile InitialObservationScope,WorkerPinnedFile AccessPolicy,string OriginalPreparedOwnerRoot,NormalAuditTransportLimits Transport,EsDailyJournalReadLimits JournalLimits,int SlippageTicks,long BrokerResponseLatencyTicks){public string? AccountAlias{get;init;}public decimal? StartingCash{get;init;}public bool PreparedConfigurationMode{get;init;}public bool InMemoryPreparedReplay{get;init;}[System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]public WorkerPinnedFile? PreparedMarketPublications{get;init;}public WorkerPinnedFile? PreparedFundingRecipe{get;init;}[System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]public FinancialPreparedExitAtrSeed? SelectedExitAtrSeed{get;init;}public long? DeclaredGuardEvidenceUpperBoundNs{get;init;}public int PreparedMaximumWaitSeconds{get;init;}=30;};
public static class FinancialPretradeInvocationAuthor
{
 public static Task<WorkerPinnedFile> AuthorAsync(FinancialPretradeAuthoringRequest input,CancellationToken token)
 {
  token.ThrowIfCancellationRequested();T Read<T>(WorkerPinnedFile p){WorkerV2Files.Verify(p);return WorkerV2Files.ReadJson<T>(p.Path,33554432);}
  WorkerPinnedFile Pin(string path){var b=WorkerV2Files.Read(path,33554432);return new(Path.GetFullPath(path),b.Length,WorkerV2Files.Hash(b));}
  var data=Read<FinancialPretradeStaticInputs>(input.StaticInputs);var request=Read<RuntimeBindingRequest>(input.RuntimeBindings);var target=request.Validate();var c=input.Control;var run=c.Subject.RunId;var generation=c.Subject.Generation;
  if(run!=request.RunId||generation!=request.Generation||c.Subject.SubmittedRequestSha256!=request.RequestSha256||c.Subject.ResolvedCaseSha256!=input.Case.Sha256||input.MutableDirectory!=target.MutableDirectory||input.ProtocolDirectory!=c.ProtocolRoot||!WorkerV2Files.AuthenticateProcess(c.ControllerProcess))throw new InvalidDataException("FINANCIAL.AUTHOR.ACTUAL_CONTROL_RESOURCE_CASE_REQUIRED");
  if(data.InMemoryPreparedReplay&&!data.PreparedConfigurationMode)throw new InvalidDataException("FINANCIAL.AUTHOR.MEMORY_REQUIRES_PREPARED_CONFIGURATION");
  if(data.InMemoryPreparedReplay&&data.PreparedMarketPublications is null)throw new InvalidDataException("FINANCIAL.AUTHOR.MEMORY_PREPARED_MARKET_PUBLICATIONS_REQUIRED");
  if(data.PreparedMarketPublications is{} publicationPin)
  {
   if(publicationPin.Bytes is <1 or >8388608)throw new InvalidDataException("FINANCIAL.AUTHOR.MARKET_PUBLICATIONS_BYTE_BOUND");
   WorkerV2Files.Verify(publicationPin);
  }
  string At(string name)=>WorkerV2Files.Within(target.MutableDirectory,Path.Combine(target.MutableDirectory,"financial-inputs",name));
  if(Directory.Exists(Path.GetDirectoryName(At("envelope.json"))))throw new IOException("FINANCIAL.AUTHOR.FRESH_INPUT_DIRECTORY_REQUIRED");Directory.CreateDirectory(Path.GetDirectoryName(At("envelope.json"))!);
  WorkerPinnedFile Write(string name,object value){var path=At(name);WorkerV2Files.WriteImmutable(path,value);return Pin(path);}
  Guid Id(string role)=>new(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes($"FinancialPretradeAuthor.v1/{run:D}/{generation}/{role}")).AsSpan(0,16));
  var prep=Read<ResearchPreparationRecipe>(data.PreparationRecipe);ResearchPreparationInputs.Validate(prep);var blueprint=Read<FinancialCaseSetupBlueprint>(data.CaseSetupBlueprint);blueprint.Validate();if(data.AccountAlias is not null&&data.AccountAlias!=blueprint.Recipe.AccountAlias||data.StartingCash is not null&&data.StartingCash!=blueprint.InitialCapitalUsd)throw new InvalidDataException("FINANCIAL.AUTHOR.DECLARED_ACCOUNT_CASH_CONFLICT");
  if(blueprint.Recipe.PortfolioId!=prep.PortfolioId||blueprint.Recipe.FundId!=prep.FundId||blueprint.ValueDate!=prep.ValueDate)throw new InvalidDataException("FINANCIAL.AUTHOR.EXPLICIT_FINANCIAL_BASELINE_RECIPE_CONFLICT");
  var originalPreparationAccount=prep.AccountAlias;prep=prep with{AccountAlias=blueprint.Recipe.AccountAlias};var preparationPin=Write("financial-preparation-recipe.json",prep);Write("preparation-account-binding.json",new{OriginalRecipe=data.PreparationRecipe,OriginalAccount=originalPreparationAccount,DeclaredFinancialAccount=prep.AccountAlias,HistoryAndEconomicPolicyChanged=false});
  var clockGeneration=Id("clock");var nativeEpoch=Id("native");var journal=Id("journal");var session=new EsDailySessionEntityId(run,prep.ValueDate,prep.Contract,"RawWithInitialBarCalibration.v1");var subject=new FinancialOwnedSubject(run,generation,clockGeneration,journal,session.CommandStream,prep.PortfolioId.ToString(System.Globalization.CultureInfo.InvariantCulture),prep.FundId.ToString(System.Globalization.CultureInfo.InvariantCulture),prep.AccountAlias,prep.Contract);
  var mapping=Read<JsonElement>(data.NativeMappingInvocation);var original=mapping.GetProperty("Request").Deserialize<NativeFeedOwnedRequest>(WorkerV2Files.Json)??throw new InvalidDataException("FINANCIAL.AUTHOR.NATIVE_SOURCE_RECIPE_REQUIRED");WorkerV2Files.Verify(new(original.Archive.Path,original.Archive.Bytes,original.Archive.Sha256));
  var raw=WorkerV2Files.Read(original.Archive.Path,1048576);if(raw.Length<128||raw[0]!=68||raw[1]!=66||raw[2]!=78||raw[3]!=3||BinaryPrimitives.ReadInt32LittleEndian(raw.AsSpan(4,4))+8!=128||(raw.Length-128)%368!=0)throw new InvalidDataException("FINANCIAL.AUTHOR.EXACT_DBN3_MBP10_REQUIRED");var rows=new List<FinancialOriginalRawRow>();
  for(var at=128;at<raw.Length;at+=368){var record=raw.AsSpan(at,368);if(record[0]*4!=368||record[1]!=10||rows.Count>=4096)throw new InvalidDataException("FINANCIAL.AUTHOR.ORIGINAL_RECORD_BOUND");var eventNs=BinaryPrimitives.ReadInt64LittleEndian(record[8..]);var receiveNs=BinaryPrimitives.ReadInt64LittleEndian(record[32..]);rows.Add(new(rows.Count+1,eventNs,receiveNs,Math.Max(eventNs,receiveNs),Convert.ToHexStringLower(SHA256.HashData(record))));}
  var caseJson=Read<JsonElement>(input.Case);
  if(data.SelectedExitAtrSeed is{} selectedSeed){if(!data.PreparedConfigurationMode)throw new InvalidDataException("FINANCIAL.AUTHOR.SELECTED_ATR_PREPARED_MODE_REQUIRED");selectedSeed.Validate();if(selectedSeed.OriginalSourceSha256!=original.Archive.Sha256)throw new InvalidDataException("FINANCIAL.AUTHOR.SELECTED_ATR_ORIGINAL_SOURCE_MISMATCH");}
  var prefix=data.PreparedConfigurationMode?checked((int)(caseJson.GetProperty("scenario").EnumerateArray().Where(x=>x.GetProperty("kind").GetString()=="EvaluateSnapshotGroup").Select(x=>long.Parse(x.GetProperty("sourceSequence").GetProperty("exactText").GetString()!,System.Globalization.CultureInfo.InvariantCulture)).Min()-1)):1406;
  if(prefix<1)throw new InvalidDataException("FINANCIAL.AUTHOR.POSITIVE_PREOPEN_PREFIX_REQUIRED");var index=Write("raw-index.json",new FinancialOriginalRawIndex(1,"FinancialOriginalRawIndex.v1",original.Archive.Sha256,rows.ToArray()));if(rows.Count<=prefix)throw new InvalidDataException("FINANCIAL.AUTHOR.DECLARED_PREFIX_MISSING");
  var actualRequest=original with{RunId=run,Generation=generation,ControllerEpoch=c.ControllerEpoch,NativeEpoch=nativeEpoch,SubmittedRequestSha256=c.Subject.SubmittedRequestSha256,CaseSha256=input.Case.Sha256,MutableDirectory=Path.Combine(target.MutableDirectory,"native")};var nativeRequest=Write("native-request.json",actualRequest);
  var actions=caseJson.GetProperty("scenario").EnumerateArray().Where(x=>x.GetProperty("kind").GetString()=="EvaluateSnapshotGroup").Select((x,i)=>new FinancialMaterializedAction(Id("action/"+x.GetProperty("itemId").GetString()),long.Parse(x.GetProperty("sourceSequence").GetProperty("exactText").GetString()!,System.Globalization.CultureInfo.InvariantCulture),long.Parse(x.GetProperty("eventNs").GetProperty("exactText").GetString()!,System.Globalization.CultureInfo.InvariantCulture),i,x.GetProperty("input").GetProperty("value").GetString()!,"ExplicitSnapshotCaseAction")).ToImmutableArray();
  var tapeValue=new FinancialMaterializedActionTape(1,"FinancialSnapshotActionTape.v1","SyntheticControlled",subject,input.Case,new(original.Archive.Path,original.Archive.Bytes,original.Archive.Sha256),actions);var tapePath=At("action-tape.json");WorkerV2Files.WriteImmutableBytes(tapePath,JsonSerializer.SerializeToUtf8Bytes(tapeValue,EsDailySnapshotJson.CreateOptions()));var tape=Pin(tapePath);
  var controlPin=Write("pretrade-control.json",c);var capabilityPath=At("capability.bin");WorkerV2Files.WriteImmutableBytes(capabilityPath,RandomNumberGenerator.GetBytes(32));var capability=Pin(capabilityPath);
  var calibration=Write("calibration.json",Read<JsonElement>(data.Calibration));var profileManifest=JsonSerializer.Deserialize<SnapshotRuntimeProfileManifest>(WorkerV2Files.Read(input.Profile.Path,1048576),EsDailySnapshotJson.CreateOptions())??throw new InvalidDataException("FINANCIAL.AUTHOR.PROFILE_REQUIRED");var resourceProfile=profileManifest.Resources;
  var nativeClosure=Write("native-closure.json",new{Contract="FinancialDeclaredNativeClosure.v1",Executable=original.Executable,Files=Directory.EnumerateFiles(Path.GetDirectoryName(original.Executable.Path)!).Where(x=>Path.GetExtension(x) is ".dll" or ".exe").Select(Pin).ToArray()});
  var lease=Write("native-process-lease.json",new{Contract="FinancialNativeDeclaredLease.v1",Subject=subject,Budget=input.Budget,Controller=c.ControllerProcess,NoFinancialPermission=true});
  var initialization=Write("native-initialization.json",new Ifm.SnapshotFinancialNativeSession.FinancialNativeBookInitialization(1,"FinancialNativeBookInitialization.v1",subject,"ExplicitEmptyBookHistoryBeforeOriginalPrefix",false,false));
  var nativeRecipe=Write("native-protection-recipe.json",new FinancialProtectionNativeRecipe(1,"FinancialProtectionNativeResources.v1",subject,true,false,session,clockGeneration,nativeEpoch,(ulong)prefix,rows[prefix-1].EventNs,rows.Count,data.JournalLimits.MaximumFrames,2,input.ChildPackage,new(original.Executable.Path,original.Executable.Bytes,original.Executable.Sha256),nativeClosure,new(original.Archive.Path,original.Archive.Bytes,original.Archive.Sha256),index,calibration,tape,input.Budget,resourceProfile,lease,data.NativeOwnershipQualification,initialization));
  var provisioningPath=At("provisioning.json");WorkerV2Files.Verify(input.Provisioning);WorkerV2Files.WriteImmutableBytes(provisioningPath,WorkerV2Files.Read(input.Provisioning.Path,1048576));var provisioningPin=Pin(provisioningPath);
  var resource=Write("financial-resources.json",new FinancialOwnedResourceRecipe(1,"FinancialOwnedResources.v1",subject,target.NamespaceKey,target.PostgresDatabase,target.RuntimePrincipal,target.NatsAccount,"OwnedEmulatorOnly",Path.Combine(target.MutableDirectory,"broker"),provisioningPin));
  var emulator=Write("emulator.json",new FinancialEmulatorRecipe(1,"SnapshotFinancialEmulator.v1",run,generation,prep.AccountAlias,"USD",blueprint.InitialCapitalUsd,blueprint.FeePerSideUsd,original.PublishedMaximumQuoteAgeTicks,1,blueprint.Recipe.FuturesCashPolicy,blueprint.MarginPerContractUsd,data.SlippageTicks,data.BrokerResponseLatencyTicks));
  var profileResources=SupervisionProfile.Read(WorkerV2Files.Read(resourceProfile.Path,1048576),resourceProfile.Sha256);var composition=new FinancialCompositionRecipe(1,"FinancialOwnedComposition.v1","SyntheticControlled",subject,provisioningPin,data.InitialObservationScope,data.AccessPolicy,preparationPin,index,emulator,data.CaseSetupBlueprint,data.OriginalPreparedOwnerRoot,target.MutableDirectory,rows[0].AvailableNs,prefix,prefix+1,rows.Count,Id("opening-operation"),Id("opening-source"),Id("qualification-operation"),Id("standing-grant"),Id("financial-owner"),data.JournalLimits,data.Transport,2,profileResources.QueueItems,profileResources.InFlight,256,4096,8192,67108864,2048,1048576,4096);
  var compositionPin=Write("composition.json",composition);var assigned=ResearchPreparationInputs.Author(prep,new(run,generation,clockGeneration,nativeEpoch),new CmeFuturesMarketSessionCalendar());
  var eastern=TimeZoneInfo.FindSystemTimeZoneById("America/New_York");var open=TimeZoneInfo.ConvertTimeToUtc(prep.ValueDate.ToDateTime(new TimeOnly(9,30)),eastern);var flatten=TimeZoneInfo.ConvertTimeToUtc(prep.ValueDate.ToDateTime(new TimeOnly(15,55)),eastern);
  var activation=new ActivateEsDailySessionCommand{CommandId=Id("source-activation"),EntityId=session,Subject=new(ActorType.Command,ActivateEsDailySessionCommand.Actor,ActivateEsDailySessionCommand.Verb,session.Format()),Activation=new(){SourceEpoch=journal,CaptureOnly=true,History=new(session.HistoryId,0,[],[]),RthOpenUtc=open,FlattenUtc=flatten,CalendarVersion="ES.Daily.ExchangeCalendar.v1",SourceResolution="RawTrades.v1"}};
  var sourceBinding=new NativeJournalBinding(run,generation,clockGeneration,nativeEpoch,session,journal,original.Source.Source,original.Source.Instrument,original.Source.Publisher,0,0,rows.Count,2);
  var definition=new FinancialDefinitionImport(1,prep.ValueDate,prep.Contract,original.ProviderSymbol,original.Source.Instrument,original.Source.Publisher,new(original.OriginalDefinitions.Path,original.OriginalDefinitions.Bytes,original.OriginalDefinitions.Sha256),original.PreparedDefinitions,new(original.Executable.Path,original.Executable.Bytes,original.Executable.Sha256));
  var startupValue=new FinancialAggregateStartupInput(definition,activation,sourceBinding,data.JournalLimits,calibration,target.MutableDirectory,original.Archive.Sha256,1048576,4096,assigned,new(composition.StandingGrantId,composition.FinancialOwnerGeneration,prep.ValueDate,prep.Contract),open,flatten,prefix,2,new(8192,67108864,2048)){InMemoryPreparedReplay=data.InMemoryPreparedReplay,PreparedMarketPublications=data.PreparedMarketPublications};
  if(data.PreparedConfigurationMode)
  {
   if(data.PreparedFundingRecipe is null||data.DeclaredGuardEvidenceUpperBoundNs is not >0||data.PreparedMaximumWaitSeconds is <1 or >30)throw new InvalidDataException("FINANCIAL.AUTHOR.PREPARED_DATA_FUNDING_AND_BOUND_REQUIRED");
   startupValue=startupValue with{Definitions=definition with{OnTheRun=true,Rollover=true},PreparedConfiguration=FinancialPreparedStartupAuthor.Author(input.Case,subject,profileResources.Sha256,assigned.DeploymentTemplate,data.PreparedFundingRecipe,data.DeclaredGuardEvidenceUpperBoundNs.Value,data.PreparedMaximumWaitSeconds,At("prepared-config"),data.SelectedExitAtrSeed,prep.StopRiskPolicy)};
  }
  var startup=Write("startup.json",startupValue);
  var intent=Write("startup-intent.json",new FinancialStartupIntent(1,"FinancialStartupIntent.v1",subject,FinancialStartupIntentKind.PretradeOnly,input.ChildPackage,input.Profile,input.Case,input.EffectPolicy,null));
  var qualification=Write("qualification-pending.json",new{Contract="FinancialPretradeQualificationPending.v1",Subject=subject,FinancialReady=false});
  var worker=new SnapshotWorkerInvocation(1,"CaseSnapshotWorker.v1",c.Subject,c.ControllerId,c.ControllerEpoch,c.WorkerToken,c.ControllerProcess,EsDailyProfile.ApplicationLifecycle,input.ChildAssembly,input.Profile,input.Case,input.EffectPolicy,input.Clock,input.ChildPackage,input.Budget,input.RuntimeBindings,capability,target.MutableDirectory,c.ProtocolRoot);
  var envelope=new FinancialOwnedInvocationEnvelope(1,"FinancialOwnedInvocation.v1",true,worker,subject,input.ChildPackage,nativeRecipe,nativeRecipe,tape,resource,qualification){CompositionRecipe=compositionPin,StartupIntent=intent};var envelopePin=Write("envelope.json",envelope);
  return Task.FromResult(Write("child-input.json",new FinancialPretradeChildInput(1,"FinancialPretradeChild.v1",envelopePin,compositionPin,preparationPin,nativeRequest,startup,controlPin)));
 }
}
