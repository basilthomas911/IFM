using System.Security.Cryptography;
using System.Text;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.Backtesting.CaseSupervision;
using TomasAI.IFM.Application.MarketData.Contracts.Historical;
using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Application.Storage.EventSourceDb;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Domain.Reference.ParameterSets.EsDaily;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.Time;

namespace Ifm.SnapshotPreparedHistoryOwner;
public sealed record PreparedHistorySetupRow(DateOnly Date,string Contract,string EntryKey);
public sealed record NormalPreparedHistorySetupInput(int Version,Guid RunId,long ControlGeneration,Guid ClockGeneration,
 string ManifestSha256,DateOnly ValueDate,PreparedHistorySetupRow[] Rows,BeginEsDailyDeploymentCommand DeploymentTemplate);
public sealed record NormalPreparedHistorySetupReceipt(Guid RunId,long ControlGeneration,EsDailyHistoryDefinition ActualHistory,
 EsDailyDeploymentDefinition ActualAssignedDeployment,string ActualOriginalImportedFeaturesSha256,int OriginalCalculations,bool FinancialReady);
/// <summary>Explicit leaf installed in the actual normal root. This gate can only defer activation;
/// it grants no assignment, catalog, financial, source or strategy authority.</summary>
public sealed class PreparedHistoryAssignedOnlyGate(Guid runId):IEsDailyDeploymentActivationGate
{
 public bool DeferActivation(EsDailyDeploymentDefinition current)=>runId!=Guid.Empty&&current.Request.SessionId.ScopeId==runId;
}
/// <summary>Normal history import and deployment commands only. Constructor has no effects.
/// The supervised caller must already own actual PG/NATS and install the declared original input reader.</summary>
public sealed class NormalPreparedHistorySetupOwner(TimeProvider clock,IActorService actors,
 IEventSourceActorDbContext eventSource,IDbContextFactory databases,IMarketSessionCalendar calendar,
 PreparedHistoryAssignedOnlyGate installedGate,IEsDailyDeploymentEffects actualEffects,IEsDailyArchiveImportReader actualInstalledArchiveReader)
{
 public static void Validate(NormalPreparedHistorySetupInput input)
 {
  var r=input.DeploymentTemplate?.Request;
  if(input.Version!=1||input.RunId==Guid.Empty||input.ControlGeneration<=0||input.ClockGeneration==Guid.Empty||input.ManifestSha256 is not{Length:64}||!input.ManifestSha256.All(char.IsAsciiHexDigitLower)||input.ValueDate==default||input.Rows.Length is <1 or >250||input.Rows.Any(x=>x.Date>=input.ValueDate||string.IsNullOrWhiteSpace(x.Contract)||string.IsNullOrWhiteSpace(x.EntryKey))||input.Rows.Select(x=>x.Date).Distinct().Count()!=input.Rows.Length||input.Rows.Select(x=>x.EntryKey).Distinct().Count()!=input.Rows.Length||r is null||input.DeploymentTemplate!.CommandId==Guid.Empty||input.DeploymentTemplate.EntityId.Value==Guid.Empty||r.SessionId.ScopeId!=input.RunId||r.SessionId.Date!=input.ValueDate||r.SessionId.SourceLineage!="RawWithInitialBarCalibration.v1"||r.GuardCalculation is null||r.GuardCalculation.EntityId!=r.SessionId.HistoryId||r.GuardCalculation.ExpectedRevision!=0||r.ExpectedAssignmentRevision!=0||r.Activation is not{CaptureOnly:false}||r.Activation.SourceEpoch==Guid.Empty||!r.PublishExecutionCatalog||r.Strategies.Length!=4||r.Strategies.Any(x=>x.Workflow is null)||!Enum.GetValues<EsDailyStrategyKind>().ToHashSet().SetEquals(r.Strategies.Select(x=>x.Kind)))throw new InvalidDataException("PREPARED.SETUP.EXPLICIT_FRESH_NORMAL_INPUT_REQUIRED");
 }
 public async Task<NormalPreparedHistorySetupReceipt> ImportAndPublishAssignedAsync(NormalPreparedHistorySetupInput input,PreparedReadOnlySourceScope heldSources,AttemptSupervisor owner,CancellationToken token)
 {
  Validate(input);void Fence(){owner.RequireAdmission();heldSources.RequireCurrent();if(owner.Identity.RunId!=input.RunId||owner.Identity.Generation!=input.ControlGeneration||clock is not IMessageFrameClockIdentity{ReplayFrameId:not null} identity||identity.RunId!=input.RunId||identity.Generation!=input.ClockGeneration||calendar.GetValueDate(clock.GetUtcNow())!=input.ValueDate)throw new UnauthorizedAccessException("PREPARED.SETUP.CURRENT_NORMAL_OWNER_REQUIRED");}
  Fence();if(actualInstalledArchiveReader is not PinnedOriginalPreparedArchiveReader originalReader)throw new InvalidOperationException("PREPARED.SETUP.ACTUAL_PINNED_ORIGINAL_READER_REQUIRED");var template=input.DeploymentTemplate;var initial=new EsDailyDeploymentDefinition(template.EntityId,0,template.Request,new(){Phase=EsDailyDeploymentPhase.Requested},[]);
  if(!installedGate.DeferActivation(initial)||!actualEffects.DeferActivation(initial))throw new InvalidOperationException("PREPARED.SETUP.ACTUAL_ASSIGNED_ONLY_GATE_REQUIRED");
  var month=new DateOnly(input.ValueDate.Year,input.ValueDate.Month,1);var expected=Enumerable.Range(0,input.ValueDate.DayNumber-month.AddMonths(-6).DayNumber).Select(month.AddMonths(-6).AddDays).Where(calendar.IsTradingDate).ToArray();
  if(!expected.SequenceEqual(input.Rows.Select(x=>x.Date).Order())||!template.Request.GuardCalculation.ExpectedSessions.SequenceEqual(expected.Where(d=>d<month)))throw new InvalidDataException("PREPARED.SETUP.EXACT_CAUSAL_CALENDAR_ROSTER_REQUIRED");
  var historyId=template.Request.SessionId.HistoryId;
  Guid Operation(string step)=>new(SHA256.HashData(Encoding.UTF8.GetBytes($"NormalPreparedHistorySetup.v1/{input.RunId:N}/{input.ControlGeneration}/{input.ManifestSha256}/{step}")).AsSpan(0,16));
  foreach(var row in input.Rows.OrderBy(x=>x.Date))
  {
   Fence();var id=new EsDailySessionEntityId(input.RunId,row.Date,row.Contract,historyId.SourceLineage);var command=new ImportEsDailyArchiveSessionCommand{CommandId=Operation("import/"+row.EntryKey),EntityId=id,ManifestSha256=input.ManifestSha256,EntryKey=row.EntryKey,Subject=new(ActorType.Command,ActivateEsDailySessionCommand.Actor,ImportEsDailyArchiveSessionCommand.Verb,id.Format())};MessageOrigins.ForPublication(command,clock);
   var result=await owner.RunIoAsync(async ct=>await actors.RequestAsync<ImportEsDailyArchiveSessionCommand,EsDailySessionEntityId>(command,ct),token).ConfigureAwait(false);Fence();if(!result.Success)throw new InvalidOperationException("PREPARED.SETUP.NORMAL_IMPORT_REJECTED:"+result.ErrorMessage);owner.ObserveProgress("PreparedHistoryCommandsAccepted",input.Rows.OrderBy(x=>x.Date).TakeWhile(x=>x.Date<=row.Date).LongCount());
  }
  EsDailyHistoryDefinition? actual=null;
  while(true)
  {
   Fence();var query=new GetEsDailyHistoryQuery{History=historyId,Subject=new(ActorType.Query,GetEsDailyHistoryQuery.Actor,GetEsDailyHistoryQuery.Verb,historyId.Format())};var result=await owner.RunIoAsync(async ct=>await actors.RequestAsync<EsDailyHistoryDefinition,GetEsDailyHistoryQuery>(query,ct),token).ConfigureAwait(false);Fence();
   if(!result.Success&&result.ErrorMessage!="ES_DAILY.HISTORY_NOT_FOUND")throw new InvalidOperationException("PREPARED.SETUP.NORMAL_HISTORY_QUERY_REJECTED:"+result.ErrorMessage);
   if(result.Success&&result.Value is{} history&&history.Sessions.Length==input.Rows.Length&&history.Sessions.All(s=>s.CompletionEventId!=Guid.Empty&&s.CompletionEventLogId>0&&s.CompletionStreamVersion>0)){actual=history;break;}
   await Task.Delay(TimeSpan.FromMilliseconds(50),owner.PhysicalTime,token).ConfigureAwait(false);Fence();
  }
  if(!actual.Sessions.OrderBy(s=>s.Date).Select(s=>(s.Date,s.Contract)).SequenceEqual(input.Rows.OrderBy(s=>s.Date).Select(s=>(s.Date,s.Contract)))||actual.Sessions.Select(s=>s.CompletionEventId).Distinct().Count()!=input.Rows.Length)throw new InvalidDataException("PREPARED.SETUP.ACTUAL_COMPLETION_ROSTER_MISMATCH");
  var verifiedFeatures=originalReader.VerifyActualImported(actual);
  var request=template with{Request=template.Request with{GuardCalculation=template.Request.GuardCalculation with{ExpectedRevision=actual.Revision}}};MessageOrigins.ForPublication(request,clock);Fence();var accepted=await owner.RunIoAsync(async ct=>await actors.RequestAsync<BeginEsDailyDeploymentCommand,EsDailyDeploymentId>(request,ct),token).ConfigureAwait(false);Fence();if(!accepted.Success)throw new InvalidOperationException("PREPARED.SETUP.NORMAL_DEPLOYMENT_REJECTED:"+accepted.ErrorMessage);
  var store=new EsDailyDeploymentStore(eventSource,databases);
  while(true)
  {
   Fence();var committed=await owner.RunIoAsync(async ct=>await store.ReadAsync(request.EntityId,ct),token).ConfigureAwait(false);Fence();
   if(committed is{Receipt.Phase:EsDailyDeploymentPhase.Activated})throw new InvalidDataException("PREPARED.SETUP.UNEXPECTED_ACTIVATION");
   if(committed is{Receipt.Phase:EsDailyDeploymentPhase.Assigned,Receipt.Guard:not null,Receipt.Portfolio:not null,Receipt.AssignmentRevision:>0,Receipt.MarketPermissionVersion:1})
   {
    if(committed.Id!=request.EntityId||EsDailyDeploymentCommands.Hash(committed.Request)!=EsDailyDeploymentCommands.Hash(request.Request)||!installedGate.DeferActivation(committed)||!actualEffects.DeferActivation(committed))throw new InvalidDataException("PREPARED.SETUP.ACTUAL_ASSIGNED_OWNER_MISMATCH");
    return new(input.RunId,input.ControlGeneration,actual,committed,verifiedFeatures,0,false);
   }
   await Task.Delay(TimeSpan.FromMilliseconds(50),owner.PhysicalTime,token).ConfigureAwait(false);Fence();
  }
 }
}
