using TomasAI.IFM.Application.Api.Server.Core.DependencyInjection;
using System.Collections.Immutable;
using System.Globalization;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using SimpleInjector;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.Backtesting.CaseBindings;
using TomasAI.IFM.Application.Backtesting.CaseResources;
using TomasAI.IFM.Application.Backtesting.CaseSupervision;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
using TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
using TomasAI.IFM.Shared.Workloads;
namespace Ifm.SnapshotNormalQualification;

public sealed record NormalAuditInvocationManifest(int Version,string Contract,bool RootAdmitted,
 string InputRoot,string NormalEnvironment,string AccountAlias,WorkerPinnedFile ComponentProfile,
 WorkerPinnedFile ConsumedPackage,WorkerPinnedFile RuntimeBindings,WorkerPinnedFile Provisioning,
 WorkerPinnedFile OriginalBudget,WorkerPinnedFile CommittedSources,WorkerPinnedFile? Control=null);
public sealed record NormalAuditInvocationEvidence(string Contract,string Phase,NormalAuditOwningEvidence? Audit,
 SupervisionSnapshot? Supervision,bool Joined,string? Failure,bool StrategyEvaluated,bool FinancialCapability,
 string Responsibility);
/// <summary>Standalone admitted driver; provisioning/retirement and process supervision remain the controller's responsibility.</summary>
public static class NormalAuditInvocationRunner
{
 public static bool CleanTermination(SupervisionSnapshot? snapshot,bool joined) => joined && snapshot is
  {Failure:null,UnjoinedEffects:0,CompletedFaultedEffects:0,UntrackedPhysicalEffects:false,OwnedExpectedWaits:0};
 public static bool Successful(NormalAuditInvocationEvidence evidence) => evidence.Contract=="NormalAuditInvocationEvidence.v1" && !evidence.StrategyEvaluated && !evidence.FinancialCapability && evidence.Failure is null && evidence.Phase=="NormalAuditComplete"
  && evidence.Audit is {ProjectorStarted:true,ProjectorStopped:true,DeniedPortfolioReads:0}
  && CleanTermination(evidence.Supervision,evidence.Joined);
 public static NormalAuditInvocationManifest Read(WorkerPinnedFile pin)
 {
  WorkerV2Files.Verify(pin);var m=WorkerV2Files.ReadJson<NormalAuditInvocationManifest>(pin.Path,1048576);
  if(m.Version!=1||m.Contract!="NormalAuditInvocation.v1"||!m.RootAdmitted||m.NormalEnvironment is not("Development" or "Production")||string.IsNullOrWhiteSpace(m.AccountAlias)||m.Control is null)
   throw new InvalidDataException("NORMAL.AUDIT_PROBE.EXPLICIT_ROOT_ADMISSION_REQUIRED");
  foreach(var input in new[]{m.ComponentProfile,m.ConsumedPackage,m.RuntimeBindings,m.Provisioning,m.OriginalBudget,m.CommittedSources,m.Control}){WorkerV2Files.Within(m.InputRoot,input.Path);WorkerV2Files.Verify(input);}
  return m;
 }
 public static async Task<NormalAuditInvocationEvidence> ExecuteAsync(WorkerPinnedFile invocation,CancellationToken token)
 {
  var m=Read(invocation);var p=NormalAuditComponentProfile.Read(m.ComponentProfile);
  using var consumed=new SnapshotConsumedPackage(m.ConsumedPackage,NormalAuditComponentProfile.ProfileId);
  consumed.RequireLoadedOwner(typeof(NormalAuditInvocationRunner).Assembly);
  consumed.RequireLoadedOwner(System.Reflection.Assembly.GetEntryAssembly() ?? throw new InvalidOperationException("NORMAL.AUDIT_PROBE.ENTRY_OWNER_REQUIRED"));
  var request=WorkerV2Files.ReadJson<RuntimeBindingRequest>(m.RuntimeBindings.Path,1048576);
  var provision=WorkerV2Files.ReadJson<CaseResourceBackendReceipt>(m.Provisioning.Path,1048576);
  var identity=WorkerV2Files.ReadJson<AttemptBudgetIdentity>(m.OriginalBudget.Path,1048576);
  if(identity.RunId!=request.RunId||identity.Generation!=request.Generation||identity.SubmittedRequestSha256!=request.RequestSha256)
   throw new InvalidDataException("NORMAL.AUDIT_PROBE.ORIGINAL_BUDGET_SUBJECT");
  using var owner=new AttemptSupervisor(p.Binding.Resources,identity,_=>{},TimeProvider.System);
  await using var control=new NormalAuditComponentControl(m.Control!,owner,request.Validate().MutableDirectory);
  using var controlled=CancellationTokenSource.CreateLinkedTokenSource(token,control.Stop);
  token=controlled.Token;
  string phase="OwnedBindings";NormalAuditOwningEvidence? evidence=null;string? failure=null;bool joined=false;
  Container? injector=null;NormalSnapshotFacade? facade=null;var diagnostics=new NormalAuditOperationDiagnostics();
  try
  {
   var bindings=new NormalAuditPrivateBindings(request,provision,p.Binding.Resources,m.NormalEnvironment,Environment.GetEnvironmentVariable){Diagnostics=diagnostics};
   var decoded=NormalAuditSourceArtifactReader.Read(m.CommittedSources,m.InputRoot,p);
   var pg=await bindings.VerifyOwnedPostgresAsync(owner,token);
   var config=new ConfigurationManager();config[TradingWorkloadPolicy.ConfigurationKey]=TradingWorkloadPolicy.DailyFuturesProfile;
   NormalAuditComponentConfiguration.ApplyProviders(config,p.Manifest.ExternalProviders);
   config["TradeBroker:Emulator:AccountAlias"]=m.AccountAlias;
   foreach(var property in typeof(TomasAI.IFM.Application.Backtesting.SnapshotRuntime.SnapshotAuditLimits).GetProperties())
    config["AppSettings:EsDailySnapshot:Audit:"+property.Name]=Convert.ToString(property.GetValue(p.Manifest.Audit),CultureInfo.InvariantCulture);
   config["AppSettings:EsDailySnapshot:MaximumBytes"]=p.Limits.MaxBytes.ToString(CultureInfo.InvariantCulture);
   config["AppSettings:EsDailySnapshot:MaximumDepth"]=p.Limits.MaxDepth.ToString(CultureInfo.InvariantCulture);
   config["AppSettings:EsDailySnapshot:MaximumCollectionCount"]=p.Limits.MaxCollectionCount.ToString(CultureInfo.InvariantCulture);
   var services=new ServiceCollection();injector=new Container();
   services.AddSimpleInjector(injector,o=>o.DisposeContainerWithServiceProvider=false);services.AddSingleton<IConfiguration>(config);services.AddSingleton(config);services.AddLogging();
   var snapshot=decoded.ExpectedCase.Snapshots[0];
   services.AddEsDailySnapshotNonfinancialRole(new("NormalAuditComponent.v1",snapshot.Identity.Namespace,snapshot.Identity.EvaluationScopeId,
    snapshot.InstrumentSession.Value!.Contract.Value!,DateOnly.ParseExact(snapshot.InstrumentSession.Value!.ValueDate.Value!,"yyyy-MM-dd",CultureInfo.InvariantCulture),"UTC.Physical",identity.HardDeadlineUtc,TimeSpan.FromSeconds(p.Binding.Resources.TotalSeconds),TimeSpan.FromSeconds(1),1,4,4,p.Limits.MaxBytes*4L),TimeProvider.System,_=>throw new InvalidOperationException("NORMAL.AUDIT_PROBE.EVALUATION_FORBIDDEN"));
   phase="ActualNormalRoot";
   var boundary=p.Manifest.NormalFactory=="SharedFactory.v1"
    ?NormalQualificationBoundary.RegisterSharedReferenceAuditRoot(services,config,diagnostics.Logger("ActualNormalRoot"),new AuditEnvironment(m.NormalEnvironment),TimeProvider.System,injector,bindings,p.Manifest.Nats,pg)
    :NormalQualificationBoundary.RegisterNormalAuditRoot(services,config,diagnostics.Logger("ActualNormalRoot"),new AuditEnvironment(m.NormalEnvironment),TimeProvider.System,injector,bindings,p.Manifest.Nats,pg);
   facade=boundary.Build(services);
   phase="ActualNormalCommittedAudit";
   var admission=new NormalAuditOwnedAdmission(new(1,NormalAuditComponentProfile.ProfileId,m.ComponentProfile.Sha256,true),provision,m.ComponentProfile,m.ConsumedPackage,
    decoded.Sources.Select(s=>s.AggregateId).Distinct(StringComparer.Ordinal).ToImmutableArray(),p.Manifest.MaximumEvents,p.Manifest.MaximumPolls,p.Manifest.PollMilliseconds,diagnostics,p.Manifest.DiagnosticMode=="FirstSourceFault.v1");
   evidence=await facade.ProbeOwnedNormalAuditAsync(p.Binding,owner,pg,admission,decoded,p.Limits,control,token);
   phase=p.Manifest.DiagnosticMode=="FirstSourceFault.v1"?"DiagnosticFirstSourceFinished_NotAcceptance":"NormalAuditComplete";
  }
  catch(Exception error){failure=error.ToString();if(failure.Length>8192)failure=failure[..8192];}
  finally
  {
   try{failure=await NormalAuditAsyncCleanup.CompleteAsync(owner,failure,facade,injector);joined=await owner.JoinAsync(CancellationToken.None);}
   finally{try{WorkerV2Files.WriteImmutable(Path.Combine(Path.GetDirectoryName(m.Control!.Path)!,"normal-audit-primary-diagnostics.json"),diagnostics.Snapshot());}catch(Exception error){failure??="NORMAL.AUDIT_DIAGNOSTIC_PRESERVATION_FAILED:"+error.GetType().Name;}}
  }
  var supervision=owner.Snapshot();
  if(!CleanTermination(supervision,joined))failure ??= "NORMAL.AUDIT_PROBE.SUPERVISION_NOT_CLEAN";
  return new("NormalAuditInvocationEvidence.v1",phase,evidence,supervision,joined,failure,false,false,
   "Actual normal committed delivery only; controller must additionally preserve source/read-model observations, authenticate process/resource ownership and retire all resources. No strategy or financial lifecycle acceptance.");
 }
 sealed class AuditEnvironment(string name):IHostEnvironment
 {
  public string EnvironmentName{get;set;}=name;public string ApplicationName{get;set;}="IFM.NormalAuditComponent";
  public string ContentRootPath{get;set;}=AppContext.BaseDirectory;public IFileProvider ContentRootFileProvider{get;set;}=new NullFileProvider();
 }
}
