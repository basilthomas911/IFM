using System.Globalization;
using System.Text.Json;
using Ifm.SnapshotFinancialNormalRoot;
using Ifm.SnapshotFinancialOwnedInvocation;
using Ifm.SnapshotPreparedHistoryOwner;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.RiskManagement;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;

namespace Ifm.SnapshotFinancialAggregateAdapter;

/// <summary>File-only controlled-input authoring. No service, authority or expected result is read.</summary>
public static class FinancialPreparedStartupAuthor
{
 public static FinancialPreparedConfigurationStartup Author(WorkerPinnedFile caseFile,
  FinancialOwnedSubject subject,string resourceScopeSha256,BeginEsDailyDeploymentCommand template,
  WorkerPinnedFile fundingRecipe,long evidenceUpperBoundNs,int maximumWaitSeconds,string outputDirectory)
  =>Author(caseFile,subject,resourceScopeSha256,template,fundingRecipe,evidenceUpperBoundNs,maximumWaitSeconds,outputDirectory,null);
 public static FinancialPreparedConfigurationStartup Author(WorkerPinnedFile caseFile,FinancialOwnedSubject subject,string resourceScopeSha256,BeginEsDailyDeploymentCommand template,WorkerPinnedFile fundingRecipe,long evidenceUpperBoundNs,int maximumWaitSeconds,string outputDirectory,FinancialPreparedExitAtrSeed? selectedExitAtrSeed)
  =>Author(caseFile,subject,resourceScopeSha256,template,fundingRecipe,evidenceUpperBoundNs,maximumWaitSeconds,outputDirectory,selectedExitAtrSeed,null);
 public static FinancialPreparedConfigurationStartup Author(WorkerPinnedFile caseFile,FinancialOwnedSubject subject,string resourceScopeSha256,BeginEsDailyDeploymentCommand template,WorkerPinnedFile fundingRecipe,long evidenceUpperBoundNs,int maximumWaitSeconds,string outputDirectory,FinancialPreparedExitAtrSeed? selectedExitAtrSeed,EsDailyStopRiskPolicy? explicitStopRiskPolicy)
 {
  WorkerV2Files.Verify(caseFile);WorkerV2Files.Verify(fundingRecipe);selectedExitAtrSeed?.Validate();explicitStopRiskPolicy?.Validate();
  if(Directory.Exists(outputDirectory)||maximumWaitSeconds is <1 or >30||resourceScopeSha256.Length!=64)
   throw new InvalidDataException("B3.PREPARED.FRESH_AUTHORING_SCOPE_REQUIRED");
  var snapshots=FinancialMaterializedCaseRules.ReadTemplateSnapshots(caseFile);
  var snapshot=snapshots.Single(s=>s.Identity.StrategyCode==EsDailyStrategyCode.MorningBull);
  var g=snapshot.MorningBull.Value?.Guard.Value??throw new InvalidDataException("B3.PREPARED.DECLARED_GUARD_REQUIRED");
  string Text(EsDailyField<string> f)=>f.Status==EsDailyFieldStatus.Present&&f.Value is{} v?v:throw new InvalidDataException("B3.PREPARED.MISSING_GUARD_TEXT");
  long Count(EsDailyField<EsDailyNumber> f)=>f.Status==EsDailyFieldStatus.Present&&f.Value is{NumericType:EsDailyNumericType.Int64,ExactText:{} v}?long.Parse(v,CultureInfo.InvariantCulture):throw new InvalidDataException("B3.PREPARED.MISSING_GUARD_COUNT");
  double Floating(EsDailyField<EsDailyNumber> f)=>f.Status==EsDailyFieldStatus.Present&&f.Value is{NumericType:EsDailyNumericType.Float64,BitsHex:{} v}?BitConverter.UInt64BitsToDouble(ulong.Parse(v,NumberStyles.HexNumber,CultureInfo.InvariantCulture)):throw new InvalidDataException("B3.PREPARED.MISSING_GUARD_NUMBER");
  var month=DateOnly.ParseExact(Text(g.ForecastMonth)+"-01","yyyy-MM-dd",CultureInfo.InvariantCulture);
  var monthNs=checked((month.ToDateTime(TimeOnly.MinValue,DateTimeKind.Utc).Ticks-DateTime.UnixEpoch.Ticks)*100);
  if(evidenceUpperBoundNs<=0||evidenceUpperBoundNs>=monthNs)
   throw new InvalidDataException("B3.PREPARED.EXPLICIT_PRIOR_EVIDENCE_BOUND_REQUIRED");
  var r=template.Request;
  if(r.SessionId.ScopeId!=subject.RunId||r.SessionId.Contract!=subject.Contract||r.Portfolio.ParameterSetId!=subject.RunId)
   throw new InvalidDataException("B3.PREPARED.FRESH_TEMPLATE_IDENTITY_REQUIRED");
  r=r with{GuardCalculation=null!,Activation=r.Activation with{CaptureOnly=true},PreparedConfiguration=null};
  if(explicitStopRiskPolicy is{} policy)r=r with{Strategies=r.Strategies.Select(strategy=>strategy with{Workflow=EsDailyExecutionCatalog.Workflow(strategy.Kind,policy,catalogVersion:strategy.Workflow!.Deployment.Version)}).ToArray()};
  var guard=new EsDailyMorningGuardParameterSet{ParameterSetId=r.GuardSetId,Version=r.GuardVersion,
   Scope=r.Portfolio.Scope,Policy=EsDailyPolicyIds.Guard,ForecastMonth=month,
   HistoryStart=DateOnly.Parse(Text(g.HistoryStartDate),CultureInfo.InvariantCulture),
   HistoryEndExclusive=DateOnly.Parse(Text(g.HistoryEndDateExclusive),CultureInfo.InvariantCulture),
   HistoryFenceHash=caseFile.Sha256,CalculationEventId=Guid.Empty,SourceLineage=r.SessionId.SourceLineage,
   HistoryWaves=checked((int)Count(g.AtrSamples)),Signal15Samples=checked((int)Count(g.AtrSamples)),
   MaximumEvidenceNs=evidenceUpperBoundNs,AtrQ40=Floating(g.AtrQ40),EfficiencyQ40=Floating(g.EfficiencyQ40),
   VwapQ80=Floating(g.VwapQ80),RthReturnQ80=Floating(g.RthReturnQ80),DownsideQ60=Floating(g.DownsideQ60)};
  Directory.CreateDirectory(outputDirectory);
  WorkerPinnedFile Write(string name,object value,bool snapshotJson=false){var path=Path.Combine(outputDirectory,name);var bytes=JsonSerializer.SerializeToUtf8Bytes(value,snapshotJson?EsDailySnapshotJson.CreateOptions():WorkerV2Files.Json);using(var f=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.Read))f.Write(bytes);return new(path,bytes.Length,WorkerV2Files.Hash(bytes));}
  var body=Write("prepared-deployment-body.json",new FinancialPreparedDeploymentInputBody(r,guard){StopRiskPolicy=explicitStopRiskPolicy},snapshotJson:true);
  var prepared=new EsDailyPreparedDeploymentConfiguration(subject.RunId,subject.ControlGeneration,subject.ClockGeneration,resourceScopeSha256,caseFile.Sha256,body.Sha256,guard);
  var command=Write("prepared-deployment-command.json",template with{Request=r with{PreparedConfiguration=prepared}});
  var files=new[]{new PreparedReadOnlySourceFile(caseFile.Path,caseFile.Bytes,caseFile.Sha256),new PreparedReadOnlySourceFile(body.Path,body.Bytes,body.Sha256)}.Concat(selectedExitAtrSeed is{} seed?new[]{new PreparedReadOnlySourceFile(seed.CompletedBars.Path,seed.CompletedBars.Bytes,seed.CompletedBars.Sha256)}:[]).ToArray();
  var sources=Write("prepared-readonly-sources.json",new PreparedReadOnlySourceRecipe(1,"NormalPreparedHistory.ReadOnlyOriginals.v1",files,files.Sum(f=>f.Bytes),files.Max(f=>f.Bytes),files.Length,131072,1048576,false,false,false));
  Write("authoring-declaration.json",new{Contract="B3.PreparedConfigurationAuthoring.v1",Classification="SyntheticControlled",OriginalCase=caseFile,PreparedBody=body,DeclaredEvidenceUpperBoundNs=evidenceUpperBoundNs,HistoryFenceMeaning="Pinned controlled case, not an observed historical fence",GuardCountsMeaning="Declared stored ATR sample count reused for controlled guard parameter metadata",ObservedHistoricalMaximumClaimed=false,OriginalThresholdsChanged=false,OriginalCaseModified=false,ExpectedResultsRead=false,FinancialEffects=false});
  return new(sources,body,command,fundingRecipe,maximumWaitSeconds){SelectedExitAtrSeed=selectedExitAtrSeed};
 }
}
