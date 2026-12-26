using System.Collections.Immutable;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Ifm.ResearchCausalSnapshots;
using TomasAI.IFM.Application.Backtesting.Research.Runner;
using TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Capture;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Research;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;

public sealed record OwnedResearchSlice(string Schema,ResearchPinnedInput CorpusManifest,ResearchPinnedInput Model,
 ResearchPinnedInput Creation,ResearchPinnedInput Definitions,ResearchPinnedInput EffectPolicy,DateOnly Date,long SignalSourceRow,
 string SignalSourceClock,long EndExclusiveNs,string InitialStatePolicy);
public sealed record OwnedResearchAuditInput(string Schema,ResearchPinnedInput Case,ResearchPinnedInput ActualReadback,
 ResearchPinnedInput IndependentAdminObservation,ResearchPinnedInput PriceTape,ResearchPinnedInput Producer,ResearchPinnedInput Slice,
 Guid RunId,long Generation,string ProfileSha256,string PackageSha256);

public partial class Program
{
 static readonly JsonSerializerOptions Wire=EsDailySnapshotJson.CreateOptions();
 static readonly JsonSerializerOptions Inputs=new(){PropertyNameCaseInsensitive=true,UnmappedMemberHandling=System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow};
 static readonly EsDailyCanonicalLimits Limits=new(128,4*1024*1024,100000);
 const string ModelSha="477c9d63c7f5b56a9e41557a8a364409427628429c8914a88df48193da982587";
 const string ManifestSha="58491f93005182ed072ad6f43c28e3b06cde4a23b6721859a1c9db50980b9b18";
 public static int Main(string[] args){try{
  if(args.Length!=4||args[0] is not("author" or "actual-execution" or "repair-clock"))throw new ArgumentException("author|actual-execution|repair-clock <input.json> <SHA256> <NEW-output-directory>");
  var input=new ResearchPinnedInput(Path.GetFullPath(args[1]),new FileInfo(args[1]).Length,args[2]);var bytes=ResearchCorpusScope.ReadPinned(input,1048576);var output=Path.GetFullPath(args[3]);if(Directory.Exists(output)||File.Exists(output))throw new IOException("Fresh output required");Directory.CreateDirectory(output);
  if(args[0]=="author")Author(JsonSerializer.Deserialize<OwnedResearchSlice>(bytes,Inputs)??throw new InvalidDataException(),input,output);
  else if(args[0]=="actual-execution")Execute(JsonSerializer.Deserialize<OwnedResearchAuditInput>(bytes,Inputs)??throw new InvalidDataException(),input,output);
  else RepairClock(bytes,input,output);
  return 0;
 }catch(Exception error){Console.Error.WriteLine(error);return 2;}}

 static void RepairClock(byte[] bytes,ResearchPinnedInput original,string output)
 {
  using var doc=JsonDocument.Parse(bytes);var r=doc.RootElement;
  ResearchPinnedInput P(string name)=>r.GetProperty(name).Deserialize<ResearchPinnedInput>(Wire)??throw new InvalidDataException();
  var oldPin=P("case");var value=Read<EsDailySnapshotCase>(oldPin,33554432,Wire);
  if(value.Profile!=EsDailyProfile.SnapshotWorkflowResearchComparison||value.Clock.SpeedNumerator is not{Unit:"ns",ExactText:"1"}||value.Clock.SpeedDenominator is not{Unit:"ns",ExactText:"1"})throw new InvalidDataException("RESEARCH.OWNED.EXACT_OLD_CLOCK_UNIT_DEFECT_REQUIRED");
  var snapshots=value.Snapshots.Select(s=>s.SnapshotHash).ToArray();value=value with{ContentHash="",Clock=value.Clock with{SpeedNumerator=value.Clock.SpeedNumerator with{Unit="ratio"},SpeedDenominator=value.Clock.SpeedDenominator with{Unit="ratio"}}};
  value=value with{ContentHash=EsDailyCanonical.Hash(EsDailyCanonical.FromJson(JsonSerializer.SerializeToElement(value,Wire),true),new(128,33554432,100000))};
  var sources=new List<ResearchPinnedInput>();foreach(var item in r.GetProperty("sourceArtifacts").EnumerateArray()){var pin=item.Deserialize<ResearchPinnedInput>(Wire)!;ResearchCorpusScope.ReadPinned(pin,1048576);var target=Path.Combine(output,Path.GetFileName(pin.Path));File.Copy(pin.Path,target);sources.Add(Pin(target));}
  var tape=P("sourceTape");if(Pin(tape.Path)!=tape)throw new InvalidDataException("RESEARCH.OWNED.ORIGINAL_TAPE_PIN");File.Copy(tape.Path,Path.Combine(output,"source-prices.ndjson"));
  File.Copy(Path.Combine(Path.GetDirectoryName(oldPin.Path)!,"effect-policy.json"),Path.Combine(output,"effect-policy.json"));Write(output,"clock.json",value.Clock);var next=Write(output,"case.json",value);
  if(!snapshots.SequenceEqual(value.Snapshots.Select(s=>s.SnapshotHash)))throw new InvalidDataException("RESEARCH.OWNED.CLOCK_REBIND_CHANGED_SNAPSHOT");
  Write(output,"authoring-receipt.json",new{Schema="SP15.OwnedResearchClockUnitCorrection.v1",Previous=original,Case=next,Producer=sources.Single(p=>Path.GetFileName(p.Path)=="producer.json"),SourceTape=Pin(Path.Combine(output,"source-prices.ndjson")),SourceArtifacts=sources,Slice=P("slice"),SnapshotsUnchanged=true,SourceAndScenarioNanosecondsUnchanged=true,ClockSpeedUnchanged=true,Correction="Both speed units ns -> ratio; exact1/1 identity mapping retained",StrategyInvoked=false,FinancialEffects=false,ExpectedOutputsUsed=false,Admission=false});
 }

 static void Author(OwnedResearchSlice slice,ResearchPinnedInput slicePin,string output)
 {
  RequireSlice(slice);_=ResearchCorpusScope.ReadPinned(slice.Model,1048576);_=ResearchCorpusScope.ReadPinned(slice.Creation,1048576);var manifest=Read<ResearchCorpusSessionManifest>(slice.CorpusManifest,16*1024*1024);
  var session=manifest.Sessions.Single(s=>s.ValueDate==slice.Date);if(slice.EndExclusiveNs>session.FlattenNs||slice.EndExclusiveNs<=session.RthOpenNs||slice.SignalSourceRow>=session.Scope.MaximumSourceRows)throw new InvalidDataException("RESEARCH.OWNED.SOURCE_SLICE_BOUNDS");
  var effect=Read<EsDailyEffectPolicy>(slice.EffectPolicy,1048576,Wire);if(effect.PolicyId!="SnapshotWorkflowResearchComparison.Effects.v1"||effect.HandoffDisposition!="NotDispatchedByProfile"||effect.AllowedEffects.Any(x=>x is "BrokerSubmission" or "FinancialReservation" or "OrderMutation" or "CashMutation" or "FillMutation" or "PositionMutation" or "FinancialRecovery"))throw new InvalidDataException("RESEARCH.OWNED.NONFINANCIAL_POLICY_REQUIRED");
  using var source=new ResearchCorpusSessionLease(session);var history=new ResearchCorpusHistoryInputs(manifest.SourceHistoryProjection,manifest.FrozenGuardFolds,manifest.FirstRawDate);var prior=history.ForSession(slice.Date,session.Contract,source.FirstSourceNs);
  var generator=new ResearchSessionSnapshotGenerator(session.Scope,session.RthOpenNs,session.FlattenNs);source.Warm(generator);
  var historyFields=ResearchPriorHistorySnapshotFields.Create(prior,manifest.SourceHistoryProjection.Sha256,generator.SnapshotNamespace,generator.EvaluationScope,session.Contract,slice.Date);
  var recipe=new ResearchPolicyRecipe(ResearchPolicyRecipe.Model,ModelSha,1,2,.05m,2,2,100000,new(){ParameterSetId=Guid.Parse("dca81756-7fbd-46a5-b0e5-63ddfb310764"),Version=1,AccountAlias="ResearchSimulation",FundId=1,PortfolioId=1,MaximumContracts=1},0);
  var policy=ResearchPolicyRecipeProjection.Create(recipe,new(){BundleId=T("ResearchSimulation"),ContentSha256=T(ModelSha),PolicyVersion=T("1"),Enabled=F(new EsDailyFlag(true))},generator.SnapshotNamespace,generator.EvaluationScope,session.Contract,slice.Date,source.FirstSourceNs,session.RthEndNs+1,Limits);
  policy=new ResearchAuthenticDefinitions(slice.Definitions,manifest.Sessions.Select(s=>s.Contract)).Apply(policy,session.Contract,source.FirstSourceNs);
  var market=new ResearchMissingMarketModel(ResearchMissingMarketModel.Version,ModelSha,1,10,true,true,true);
  var empty=new ResearchLegacyExecution();var retained=new Dictionary<string,ResearchPreparedOpportunity>();ResearchGeneratedSignal? selected=null;long prefixRows=0,tapeRows=0;var tape=Path.Combine(output,"source-prices.ndjson");
  using(var prices=new StreamWriter(new FileStream(tape,FileMode.CreateNew,FileAccess.Write,FileShare.None))){
   foreach(var tick in source.ReadTicks()){
    if(tick.EventNs>=slice.EndExclusiveNs)break;prefixRows++;
    var groups=generator.Observe(tick,auxiliaryFactory:c=>Auxiliary(c,session,historyFields,policy,market,recipe,empty,retained),afterSourceUpdate:c=>{
     var facts=c.NativeUpdate.Facts;var milestones=EsDailyNativeMilestonePublication.Extract(facts,c.NativeUpdate.OriginalPrefixComplete,false);
     var row=new ResearchPriceRow(generator.DeclaredSourceEpoch.ToString("D"),session.Contract,slice.Date,tick.OriginalRow,tick.EventNs,tick.Price,
      milestones?.Milestones.Any(m=>m.Kind=="Bull.FirstExtension")??false,milestones?.Milestones.Any(m=>m.Kind=="Bear.FirstExtension")??false,
      facts.BullWave?.DcSourceTuple?.Ordinal??facts.BullWave?.DcOrdinal,facts.BearWave?.DcSourceTuple?.Ordinal??facts.BearWave?.DcOrdinal,c.ModeledAvailableNs);
     empty.Advance(row);if(tick.OriginalRow>=slice.SignalSourceRow){prices.WriteLine(JsonSerializer.Serialize(row,Wire));tapeRows++;}
    },priorHistory:prior);
    empty.AcceptPreparedAtCurrentRow([]);
    if(tick.OriginalRow==slice.SignalSourceRow){var exact=groups.Where(g=>g.NativeClock==slice.SignalSourceClock).ToArray();if(exact.Length!=1)throw new InvalidDataException("RESEARCH.OWNED.EXACT_DECLARED_SOURCE_PUBLICATION_REQUIRED");selected=exact[0];}
   }
  }
  if(selected is null||tapeRows<2||generator.LegacyEntryDecisions!=0)throw new InvalidDataException("RESEARCH.OWNED.COMPLETE_CAUSAL_PREFIX_REQUIRED");
  var snapshots=selected.Snapshots.Select(FreshPrior).ToImmutableArray();var groupHash=EsDailyHistoricalScenarioCodec.GroupHash(snapshots,Limits);
  var inventory=Write(output,"source-inventory.json",new{Schema="SP15.OwnedResearchSourceInventory.v1",Slice=slicePin,session.Raw12,session.TradeCsv,session.WarmupCsv,session.Volume16,manifest.SourceHistoryProjection,manifest.FrozenGuardFolds,PrefixRows=prefixRows,SelectedRow=slice.SignalSourceRow,TapeRows=tapeRows,NumericHistoryRecomputed=false,StrategyInvoked=false,InitialState=slice.InitialStatePolicy});
  var model=Write(output,"source-model.json",new{Schema="SP15.OwnedResearchModel.v1",slice.Model,slice.Creation,slice.Definitions,CapitalUsd=100000,FreshCaseAtSourceCut=true,EarlierSessionTradesNotReplayed=true,ExecutionModel=ResearchLegacyExecution.Model,ResearchLegacyExecution.ModelSha256,ObservedNativePublication=false,FinancialAuthority=false});
  var owners=Write(output,"source-owners.json",new{Schema="SP15.OwnedResearchSourceOwners.v1",Generator=Pin(typeof(ResearchSessionSnapshotGenerator).Assembly.Location),Core=Pin(typeof(ResearchPolicyRecipeProjection).Assembly.Location),Contracts=Pin(typeof(EsDailyStrategySnapshot).Assembly.Location),Domain=Pin(typeof(TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Evaluation.EsDailySnapshotWorkflow).Assembly.Location),Bridge=Pin(System.Reflection.Assembly.GetExecutingAssembly().Location)});
  var refs=new[]{Ref("SourceInventory.v1","source-inventory",inventory),Ref("ExplicitModel.v1","source-model",model),Ref("ImplementationOwners.v1","source-owners",owners)}.ToImmutableArray();
  var producer=new EsDailyHistoricalProducerManifest(1,EsDailyHistoricalScenarioCodec.ProducerContract,"SP15.Jan3.DeclaredSource159040.FreshResearchState.v1",owners.Sha256,"Ticks",refs[0],refs.Add(Ref("ResearchPriceTape.v1","price-tape",Pin(tape))),
   [new("observationCut/instrumentSession/sourcePriceAndVolume",EsDailyHistoricalFieldOriginKind.CausalDerivation,["source-inventory","source-owners"],"ExistingV31dCausalSourceGeneratorAndNormalAccumulators",null,null),new("wave/indicators/guard/history",EsDailyHistoricalFieldOriginKind.CausalDerivation,["source-inventory","source-owners"],"ExistingV31dNativeCaptureAndFrozenOriginalCalibration",null,null),new("configuration/market/sizing/portfolio",EsDailyHistoricalFieldOriginKind.ExplicitModel,["source-model"],null,"source-model",null)],ImmutableDictionary<string,string>.Empty.Add(snapshots[0].Identity.GroupId,groupHash));
  EsDailyHistoricalScenarioCodec.ValidateManifest(producer);var producerPin=Write(output,"producer.json",producer);
  var group=new EsDailyHistoricalSnapshotGroup(snapshots[0].Identity.GroupId,producer.ProducerId,producerPin.Sha256,groupHash);var ns=long.Parse(snapshots[0].ObservationCut.Value!.KnowledgeCutNs.Value!.ExactText!,CultureInfo.InvariantCulture);var at=checked((ns+99)/100*100);
  var value=new EsDailySnapshotCase{CaseId="SP15.Jan3.MorningBull.Source159040.FreshResearchState.v1",ContentHash="",Profile=EsDailyProfile.SnapshotWorkflowResearchComparison,Provenance=new(){Classification=T("PreservedCausalSourceWithDeclaredResearchModel"),SourceModelId=T(producer.ProducerId),SourceModelVersion=T("1"),DerivationId=T(owners.Sha256)},FreshState=new(generator.SnapshotNamespace,"SnapshotWorkflowResearchComparison.Resources.v1","NonExecuting","NoFinancialAccount",["StrategyConsumption","AuditProjection"],refs),Clock=new("SP15.SourceEventIdentity.Ceil100ns.v1","1","Research.SourceEventTime.UTC","Research.SourceEventTime.UTC","Physical.Utc",N0(0),N0(0),N0(1) with{Unit="ratio"},N0(1) with{Unit="ratio"}),EffectPolicy=effect,Snapshots=snapshots,CausalSourceManifests=[Ref(EsDailyHistoricalScenarioCodec.ProducerReferenceKind,producer.ProducerId,producerPin),..refs],Scenario=[new("declared-source-group",N0(at),new(EsDailyNumericType.Int64,"ordinal","ObservedOriginalRow.v1",ExactText:slice.SignalSourceRow.ToString(CultureInfo.InvariantCulture)),0,EsDailyHistoricalScenarioCodec.ScenarioKind,EsDailyHistoricalScenarioCodec.Write(group))],RequiredEvents=["EsDailyStrategySignalDecisionRecorded","EsDailyStrategyPipelineDecisionRecorded","EsDailyStrategyEvaluationFinalized"],RequiredProjections=["es_daily_strategy_signal_state","es_daily_strategy_operator_decision","es_daily_strategy_selection_group"],Completion=new(N0(1800000000000),N0(30000000000),N0(30000000000),["StrategyAuditSource","StrategyReadModels","EffectAudit","WorkerFinalization"],["WorkerJoined","ResourceRetired"])};
  value=value with{ContentHash=EsDailyCanonical.Hash(EsDailyCanonical.FromJson(JsonSerializer.SerializeToElement(value,Wire),true),new(128,33554432,100000))};
  var casePin=Write(output,"case.json",value);Write(output,"clock.json",value.Clock);File.WriteAllBytes(Path.Combine(output,"effect-policy.json"),ResearchCorpusScope.ReadPinned(slice.EffectPolicy,1048576));
  Write(output,"authoring-receipt.json",new{Schema="SP15.OwnedResearchCaseAuthoring.v1",Case=casePin,Producer=producerPin,SourceTape=Pin(tape),SourceArtifacts=new[]{producerPin,inventory,model,owners},Slice=slicePin,ActualSource=selected,StrategyInvoked=false,FinancialEffects=false,ExpectedOutputsUsed=false,Admission=false});
 }

 public static void RequireSlice(OwnedResearchSlice x){if(x.Schema!="SP15.OwnedResearchSlice.v1"||x.CorpusManifest.Sha256!=ManifestSha||x.Model.Sha256!=ModelSha||x.Creation.Sha256!="6ebee1b8750794cf009e75d20e2fa6da862ee6acb7397a642f31efbc4f61b897"||x.Definitions.Sha256!=ResearchAuthenticDefinitions.ReviewedSha||x.Date!=new DateOnly(2025,1,3)||x.SignalSourceRow!=159040||x.SignalSourceClock!="NativeMilestone"||x.InitialStatePolicy!="FreshResearch100000AtDeclaredSourceCut.NoPriorTradesReplayed.v1")throw new InvalidDataException("RESEARCH.OWNED.EXACT_DECLARED_FIXTURE_AND_MODEL_REQUIRED");}
 static void Execute(OwnedResearchAuditInput input,ResearchPinnedInput pin,string output)
 {
  var slice=Read<OwnedResearchSlice>(input.Slice,1048576);RequireSlice(slice);
  var authored=Read<EsDailySnapshotCase>(input.Case,33554432,Wire);var actual=Read<EsDailyHistoricalAuditReadback>(input.ActualReadback,33554432,Wire);
  RequireAuditSubject(input,authored,actual);
  var producer=Read<EsDailyHistoricalProducerManifest>(input.Producer,1048576,Wire);EsDailyHistoricalScenarioCodec.ValidateManifest(producer);
  var expected=EsDailyHistoricalScenarioCodec.Read(authored.Scenario[0].Input);
  if(input.Producer.Sha256!=expected.ProducerDescriptorSha256||producer.ProducerId!=expected.ProducerId||producer.SnapshotGroups[expected.GroupId]!=expected.SnapshotGroupSha256||producer.Inputs.Single(r=>r.Id=="price-tape").ContentSha256!=input.PriceTape.Sha256)throw new InvalidDataException("RESEARCH.OWNED.PRODUCER_PRICE_TAPE_BINDING");
  using var admin=JsonDocument.Parse(ResearchCorpusScope.ReadPinned(input.IndependentAdminObservation,134217728),new JsonDocumentOptions{MaxDepth=128});
  Ifm.ResearchAuditOffline.OfflineAuditAnchor.Require(admin.RootElement,actual,authored,Limits);
  var group=new HistoricalSnapshotGroupResult("SnapshotWorkflowResearchComparison",actual.GroupId,authored.Snapshots,actual.RecordedDecisions.Select(r=>r.Result).ToImmutableArray(),false,false);
  var prepared=HistoricalResearchWorkflowRunner.ReadPrepared(group);
  var tape=Pin(input.PriceTape.Path);if(tape!=input.PriceTape||tape.Bytes>268435456)throw new InvalidDataException("RESEARCH.OWNED.SEALED_PRICE_TAPE_REQUIRED");
  var model=new ResearchLegacyExecution();long count=0;bool supplied=false;ResearchPriceRow? last=null;
  using(var reader=new StreamReader(new FileStream(tape.Path,FileMode.Open,FileAccess.Read,FileShare.Read))){string? line;while((line=reader.ReadLine())is not null){if(line.Length>4096||++count>1000000)throw new InvalidDataException("RESEARCH.OWNED.PRICE_TAPE_BOUND");var row=JsonSerializer.Deserialize<ResearchPriceRow>(line,Wire)??throw new InvalidDataException();if(row.Date!=slice.Date||row.EventNs>=slice.EndExclusiveNs||row.Row<slice.SignalSourceRow||count==1&&row.Row!=slice.SignalSourceRow)throw new InvalidDataException("RESEARCH.OWNED.PRICE_TAPE_SLICE_CONFLICT");model.Advance(row);model.AcceptPreparedAtCurrentRow(!supplied&&row.Row==slice.SignalSourceRow?prepared:[]);supplied=true;last=row;}}
  if(!supplied||count<2||last is null)throw new InvalidDataException("RESEARCH.OWNED.SOURCE_TAPE_MISSING");var execution=model.Finish();var result=Write(output,"actual-model-execution.json",execution);
  var passed=execution.CompleteFlat&&execution.Trades.Count==1&&execution.Trades[0].StrategyCode==EsDailyStrategyCode.MorningBull&&execution.Trades[0].Net>0&&!execution.FinancialActionsPerformed;
  Write(output,"actual-owned-research-result.json",new{Schema="SP15.ActualOwnedResearchModeledLifecycle.v1",Input=pin,ActualPersistedReadback=input.ActualReadback,IndependentAdminObservation=input.IndependentAdminObservation,Case=input.Case,Producer=input.Producer,PriceTape=tape,Slice=input.Slice,Execution=result,Passed=passed,ActualOperatorRecords=actual.RecordedDecisions.Length,ActualPreparedInstructions=prepared.Length,SourceRows=count,FinancialEffects=false,StrategyInvokedByPostrun=false,ExpectedOutcomesUsed=false,ObservedNativeAndFinancialParity=false,FullLegacyIntermediateParity="NotQualifiedForScope",StrictCorpusNumericParity=false,ProfileScope="Owned nonfinancial research workflow/audit plus existing declared execution model; not financial lifecycle qualification"});
  if(!passed)throw new InvalidDataException("RESEARCH.OWNED.PROFIT_LIFECYCLE_NOT_QUALIFIED: actual outputs retained");
 }
 public static void RequireAuditSubject(OwnedResearchAuditInput input,EsDailySnapshotCase authored,EsDailyHistoricalAuditReadback actual)
 {
  if(input.Schema!="SP15.OwnedResearchAuditInput.v1"||input.RunId==Guid.Empty||input.Generation<=0||input.ProfileSha256.Length!=64||input.PackageSha256.Length!=64||authored.Profile!=EsDailyProfile.SnapshotWorkflowResearchComparison||authored.Snapshots.Length!=4||authored.Scenario.Length!=1)throw new InvalidDataException("RESEARCH.OWNED.EXACT_NONFINANCIAL_AUDIT_INPUT_REQUIRED");
  var expected=EsDailyHistoricalScenarioCodec.Read(authored.Scenario[0].Input);
  if(actual.Version!=1||actual.Contract!="EsDailyHistoricalAuditReadback.v1"||actual.RunId!=input.RunId||actual.Generation!=input.Generation||actual.ProfileSha256!=input.ProfileSha256||actual.PackageSha256!=input.PackageSha256||actual.GroupId!=expected.GroupId||actual.ProducerDescriptorSha256!=expected.ProducerDescriptorSha256||actual.QueryOwner!="SnapshotRuntime.SourceOwnedPostgres.v1"||actual.RecordedDecisions.Length!=20||!actual.MissingOrConflictingEvidence.IsEmpty)throw new InvalidDataException("RESEARCH.OWNED.ACTUAL_PERSISTED_SUBJECT_OR_EVIDENCE_CONFLICT");
 }
 static EsDailyStrategySnapshot FreshPrior(EsDailyStrategySnapshot s){var key=TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Evaluation.EsDailySnapshotStages.OpportunityKey(s,Limits);if(key is null)return s;var value=s with{SnapshotHash=null,PriorContext=F(new EsDailyPriorContext{OpportunityKey=T(key),KnownConsumed=F(new EsDailyFlag(false)),ConsumptionReceipt=EsDailyField<EsDailySourceReceipt>.Missing("Fresh declared research case has no earlier process-local claim.")})};return value with{SnapshotHash=EsDailySnapshotWire.Hash(value,Limits)};}
 static T Read<T>(ResearchPinnedInput p,long bound,JsonSerializerOptions? options=null)=>JsonSerializer.Deserialize<T>(ResearchCorpusScope.ReadPinned(p,bound),options??Inputs)??throw new InvalidDataException();
 static ResearchPinnedInput Pin(string path){path=Path.GetFullPath(path);using var f=File.OpenRead(path);return new(path,f.Length,Convert.ToHexStringLower(SHA256.HashData(f)));}
 static ResearchPinnedInput Write<T>(string output,string name,T value){var path=Path.Combine(output,name);using(var f=new FileStream(path,FileMode.CreateNew,FileAccess.Write))JsonSerializer.Serialize(f,value,Wire);return Pin(path);}
 static EsDailyManifestReference Ref(string kind,string id,ResearchPinnedInput p)=>new(kind,id,p.Sha256,Path.GetFileName(p.Path));
 static EsDailyNumber N0(long v)=>new(EsDailyNumericType.Int64,"ns","SP15.DeclaredSourceClock.v1",ExactText:v.ToString(CultureInfo.InvariantCulture));
 static EsDailyField<T> F<T>(T value)where T:class=>EsDailyField<T>.Present(value);static EsDailyField<string>T(string value)=>F(value);
}
