using Ifm.SnapshotNativeFeedOwner;
using Ifm.SnapshotNativeJournalRoot;
using Ifm.SnapshotNormalQualification;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using TomasAI.IFM.Application.Backtesting.CaseAccess;
using TomasAI.IFM.Application.Backtesting.CaseSupervision;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
using TomasAI.IFM.Application.HostLifecycle.StackOwnership;
using TomasAI.IFM.Application.MarketData.Databento.Historical;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Shared.Workloads;
namespace Ifm.SnapshotNativeJournalOwner;
public sealed record NativeJournalOperationResult(bool Accepted,bool Joined,NativeJournalOwnerResult? ActualSource,
 SourceJournalDatabaseObservation? Before,SourceJournalDatabaseObservation? After,string? PrimaryFailure,string? CleanupFailure,
 string TerminalStage,StackProcessIdentity? NativeIdentity,Ifm.SnapshotNativeFeedOwner.NativeSourceProcessStart[] ObservedProcessStarts,CaseAccessSnapshot FinalObservationAccess,bool StrategyEvaluated=false,bool FinancialLifecycleExecuted=false){public NativeJournalPartialProgress? Progress{get;init;}}
/// <summary>One source-only operation under the caller's original W04 owner. No resources, new
/// physical budgets, readiness grant or controller authority are allocated here.</summary>
public static class NativeJournalOperation
{
 public static async Task<NativeJournalOperationResult> RunAsync(NativeFeedOwnedRequest request,AttemptSupervisor owner,
  CaseAccessSession access,ReplayTimeProvider clock,ReplayCausalBarrier barrier,ReplayCausalWorkRegistry causal,
  NormalAuditPrivateBindings resources,NormalAuditTransportLimits transport,SnapshotBoundPostgres verified,NativeJournalSourceScope scope,
  EsDailyEffectPolicy effects,EsDailyCanonicalLimits limits,WorkerPinnedFile rootAdmission,
  WorkerPinnedFile calibration,string calibrationRoot,string runtimeConnection,Action requireCurrent,
  Action<StackProcessIdentity> observedNative,CancellationToken token)
 {
  NativeJournalClosedRoot? root=null;OwnedNativeJournalSourceSession? session=null;NativeJournalOwnerResult? actual=null;
  SourceJournalDatabaseObservation? before=null,after=null;Exception? primary=null,cleanup=null;Task<NativeJournalOwnerResult>? run=null;bool joined=false;
  using var observationAccess=new CaseAccessSession(NativeJournalAccess.ObservationPolicy(request,resources.Request),requireCurrent);
  try{
   owner.RequireAdmission();requireCurrent();NormalEffectAccess.Install(access);AppContext.SetSwitch("IFM.Harness.RequireEffectAudit",true);
   var target=resources.Request.Validate();
   RequireObservationAccess(access,resources);
   before=await owner.RunIoAsync(ct=>NativeJournalPostgresObservation.InspectAsync(runtimeConnection,target.PostgresDatabase,target.RuntimePrincipal,scope.Session,scope.JournalEpoch,scope.NativeEpoch,new(request.Dataset,request.Source.Publisher,request.Source.Instrument),ct),token);
   if(!before.Complete||before.Tables.Any(t=>t.Rows!=0)||before.Tables.Length!=0)throw new InvalidDataException("NATIVE.JOURNAL.FRESH_EMPTY_BASELINE_REQUIRED");
   var configuration=new ConfigurationManager();configuration[TradingWorkloadPolicy.ConfigurationKey]=TradingWorkloadPolicy.DailyFuturesProfile;
   configuration["AppSettings:Fmp:Enabled"]="false";configuration["AppSettings:IntrinsicTimeStrategyWorkflow:EsDailyOnly"]="true";
   root=NativeJournalRootRegistration.Prepare(configuration,new ComponentEnvironment(),NullLogger.Instance,scope,owner,clock,barrier,causal,new CmeFuturesMarketSessionCalendar(),resources,transport,verified,effects,limits);
   session=new(request,owner,access,clock,barrier,causal,effects,limits,requireCurrent,observedNative,root,scope,calibration,calibrationRoot);
   run=session.RunAsync(rootAdmission,token);actual=await run.ConfigureAwait(false);
  }catch(Exception error){primary=session?.OriginalSourceFailure??error;}
  finally{
   try{if(session is not null)await session.DisposeAsync().ConfigureAwait(false);else if(root is not null)await root.DisposeAsync().ConfigureAwait(false);joined=run is null||run.IsCompleted;}
   catch(Exception error){cleanup=error;joined=false;}
   // Independent SQL final-cut happens after actual actor/native work joined. The caller's SAME
   // cleanup budget governs this read, with no reopening of the source admission or new frame.
   if(joined)try{var target=resources.Request.Validate();RequireObservationAccess(observationAccess,resources);after=await owner.RunCleanupAsync(ct=>NativeJournalPostgresObservation.InspectAsync(runtimeConnection,target.PostgresDatabase,target.RuntimePrincipal,scope.Session,scope.JournalEpoch,scope.NativeEpoch,new(request.Dataset,request.Source.Publisher,request.Source.Instrument),ct)).ConfigureAwait(false);}catch(Exception error){cleanup??=error;}
  }
  var accepted=primary is null&&cleanup is null&&joined&&actual is not null&&before is{Complete:true}&&after is{Complete:true}&&before.FinancialStateSha256==after.FinancialStateSha256&&after.Events.Length>0&&after.Events.Sum(e=>e.Frames)==actual.ActualCommittedSource.SourceFrames&&actual.ActualOriginalCommands.Length==actual.ActualCommittedSource.SourceFrames&&NativeJournalFinalCut.Matches(after,actual.ActualAcknowledgedJournalFrames);
  return new(accepted,joined,actual,before,after,primary?.ToString(),cleanup?.ToString(),session?.CurrentStage??"BeforeSourceConstruction",session?.NativeProcessIdentity,session?.ObservedProcessStarts??[],observationAccess.Snapshot());
 }
 static void RequireObservationAccess(CaseAccessSession access,NormalAuditPrivateBindings resources){var target=resources.Request.Validate();var destination=$"postgres://{resources.Request.PostgresHost}:{resources.Request.PostgresPort}/{target.PostgresDatabase}/{target.RuntimePrincipal}";access.Require("postgres-application",destination,"connect");access.Require("postgres-application",destination,"read");}
 sealed class ComponentEnvironment:IHostEnvironment
 {public string EnvironmentName{get;set;}="Development";public string ApplicationName{get;set;}="IFM.NativeSourceJournal.NonFinancialComponent";public string ContentRootPath{get;set;}=AppContext.BaseDirectory;public IFileProvider ContentRootFileProvider{get;set;}=new NullFileProvider();}
}


