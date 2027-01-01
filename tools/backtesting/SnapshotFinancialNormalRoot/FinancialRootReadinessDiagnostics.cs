using System.Reflection;
using System.Security.Cryptography;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
using TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
namespace Ifm.SnapshotFinancialNormalRoot;
public static class FinancialRootReadinessDiagnostics
{
 public const string ExpectedCoreSha256="c3a74f5fa3a1b8c2804baa79411c8f6d3b8446ebaefe204a65499ea03a7fb9a7";
 public static object Capture(EsDailyPaperOwner paper,TimeProvider businessClock)
 {
  var type=typeof(EsDailyPaperOwner);var assembly=type.Assembly;
  using(var source=File.OpenRead(assembly.Location))if(Convert.ToHexStringLower(SHA256.HashData(source))!=ExpectedCoreSha256)throw new InvalidDataException("FINANCIAL.READINESS.DIAGNOSTIC_CORE_PIN_REQUIRED");
  return CaptureCore(paper,businessClock,ExpectedCoreSha256,"FinancialReadiness.ReadOnlyPinnedCore13.v1");
 }
 public static object Capture(EsDailyPaperOwner paper,TimeProvider businessClock,WorkerPinnedFile expectedCore,SnapshotConsumedPackage consumed)
 {
  ProbeCoreAbi(expectedCore,consumed);
  return CaptureCore(paper,businessClock,expectedCore.Sha256,"FinancialReadiness.ReadOnlyConsumedCore.v1");
 }
 public static object ProbeCoreAbi(WorkerPinnedFile expectedCore,SnapshotConsumedPackage consumed)
 {
  var assembly=typeof(EsDailyPaperOwner).Assembly;
  if(!consumed.Manifest.AssemblySelection.TryGetValue(assembly.GetName().Name!,out var selected)||
     Path.GetFullPath(selected)!=Path.GetFullPath(expectedCore.Path)||!consumed.Manifest.Files.Contains(expectedCore))
   throw new InvalidDataException("FINANCIAL.READINESS.EXACT_CONSUMED_CORE_SELECTION_REQUIRED");
  consumed.RequireLoadedOwner(assembly);
  return VerifyCoreAbi(expectedCore);
 }
 /// <summary>Read-only component probe; actual financial composition additionally requires its consumed-package selection.</summary>
 public static object VerifyCoreAbi(WorkerPinnedFile expectedCore)
 {
  var assembly=typeof(EsDailyPaperOwner).Assembly;
  if(Path.GetFullPath(assembly.Location)!=Path.GetFullPath(expectedCore.Path))throw new InvalidDataException("FINANCIAL.READINESS.DIAGNOSTIC_CORE_PATH_REQUIRED");
  using(var source=File.OpenRead(assembly.Location))if(source.Length!=expectedCore.Bytes||Convert.ToHexStringLower(SHA256.HashData(source))!=expectedCore.Sha256)
   throw new InvalidDataException("FINANCIAL.READINESS.DIAGNOSTIC_CORE_PIN_REQUIRED");
  FieldInfo Field(Type owner,string name)=>owner.GetField(name,BindingFlags.Instance|BindingFlags.NonPublic)??throw new InvalidDataException("FINANCIAL.READINESS.DIAGNOSTIC_FIELD_REQUIRED:"+name);
  PropertyInfo Property(Type owner,string name)=>owner.GetProperty(name,BindingFlags.Instance|BindingFlags.Public)??throw new InvalidDataException("FINANCIAL.READINESS.DIAGNOSTIC_PROPERTY_REQUIRED:"+name);
  var running=Field(typeof(EsDailyPaperOwner),"running");var workflow=Field(typeof(EsDailyPaperOwner),"<workflow>P");
  _=Property(running.FieldType,"Session");_=Property(running.FieldType,"Route");_=Property(workflow.FieldType,"SubmissionRoute");
  var session=typeof(EsDailyExecutionSession);var actor=Field(session,"actor");var buffer=Field(session,"buffer");var grant=Field(session,"grant");
  _=Field(session,"clock");_=Field(session,"active");_=Field(session,"freshThrough");_=Property(session,"IsReady");_=Property(session,"Failure");
  foreach(var name in new[]{"IsPrepared","IsStalled","IsBusy"})_=Property(actor.FieldType,name);
  foreach(var name in new[]{"IsHealthy","LastFailure"})_=Property(buffer.FieldType,name);
  _=Property(grant.FieldType,"ValidUntilUtc");
  return new{Contract="FinancialReadiness.ConsumedCoreAbiProbe.v1",ExpectedCore=expectedCore,CoreMvid=assembly.ManifestModule.ModuleVersionId,PrivateAbiVerified=true,OwnerInstantiated=false,FinancialAuthorityClaimed=false};
 }
 static object CaptureCore(EsDailyPaperOwner paper,TimeProvider businessClock,string coreSha256,string contract)
 {
  var assembly=typeof(EsDailyPaperOwner).Assembly;
  object? Field(object owner,string name)=>owner.GetType().GetField(name,BindingFlags.Instance|BindingFlags.NonPublic)?.GetValue(owner)??(owner.GetType().GetField(name,BindingFlags.Instance|BindingFlags.NonPublic) is not null?null:throw new InvalidDataException("FINANCIAL.READINESS.DIAGNOSTIC_FIELD_REQUIRED:"+name));
  object? Property(object owner,string name)=>owner.GetType().GetProperty(name,BindingFlags.Instance|BindingFlags.Public)?.GetValue(owner)??(owner.GetType().GetProperty(name,BindingFlags.Instance|BindingFlags.Public) is not null?null:throw new InvalidDataException("FINANCIAL.READINESS.DIAGNOSTIC_PROPERTY_REQUIRED:"+name));
  var running=Field(paper,"running");var workflow=Field(paper,"<workflow>P")??throw new InvalidDataException("FINANCIAL.READINESS.DIAGNOSTIC_WORKFLOW_REQUIRED");
  var session=running is null?null:Property(running,"Session");var route=running is null?null:Property(running,"Route");var currentRoute=Property(workflow,"SubmissionRoute");
  object? details=null;
  if(session is not null){if(session.GetType()!=typeof(EsDailyExecutionSession))throw new InvalidDataException("FINANCIAL.READINESS.DIAGNOSTIC_SESSION_TYPE_REQUIRED");var actor=Field(session,"actor")!;var buffer=Field(session,"buffer")!;var grant=Field(session,"grant")!;var sessionClock=(TimeProvider)Field(session,"clock")!;details=new{IsReady=Property(session,"IsReady"),Active=Field(session,"active"),ActorPrepared=Property(actor,"IsPrepared"),ActorStalled=Property(actor,"IsStalled"),ActorBusy=Property(actor,"IsBusy"),BufferHealthy=Property(buffer,"IsHealthy"),BufferFailure=Failure(Property(buffer,"LastFailure")),SessionFailure=Failure(Property(session,"Failure")),GrantValidUntilUtc=Property(grant,"ValidUntilUtc"),SessionBusinessNow=sessionClock.GetUtcNow(),FreshThroughUtcTicks=Field(session,"freshThrough"),SameActualBusinessClock=ReferenceEquals(sessionClock,businessClock)};}
  return new{Contract=contract,CoreSha256=coreSha256,CoreMvid=assembly.ManifestModule.ModuleVersionId,PaperReady=paper.Ready,PaperFailure=paper.Failure,RunningPresent=running is not null,WorkflowRoutePresent=currentRoute is not null,RunningRoutePresent=route is not null,WorkflowRouteIsExactRunningRoute=route is not null&&ReferenceEquals(route,currentRoute),ActualBusinessNow=businessClock.GetUtcNow(),Session=details,FinancialAuthorityClaimed=false,StateMutated=false};
 }
 static object? Failure(object? value)=>value is Exception error?new{Type=error.GetType().FullName,Message=error.Message.Length<=256?error.Message:error.Message[..256]}:value is null?null:throw new InvalidDataException("FINANCIAL.READINESS.DIAGNOSTIC_FAILURE_TYPE_REQUIRED");
}
public sealed partial class FinancialRootFacade
{
 bool captureReadinessAtScope;
 SnapshotConsumedPackage? readinessConsumedPackage;WorkerPinnedFile? readinessCorePin;
 internal void BindReadinessConsumedPackage(WorkerPinnedFile packagePin,string profileId)
 {
  if(readinessConsumedPackage is not null)throw new InvalidOperationException("FINANCIAL.READINESS.ONE_CONSUMED_PACKAGE_REQUIRED");
  var held=new SnapshotConsumedPackage(packagePin,profileId,"BootstrapReady");
  try
  {
   var name=typeof(EsDailyPaperOwner).Assembly.GetName().Name!;
   var selected=held.Manifest.AssemblySelection.TryGetValue(name,out var path)?path:throw new InvalidDataException("FINANCIAL.READINESS.CONSUMED_CORE_SELECTION_MISSING");
   var core=held.Manifest.Files.Single(p=>Path.GetFullPath(p.Path)==Path.GetFullPath(selected));
   _=FinancialRootReadinessDiagnostics.ProbeCoreAbi(core,held);
   readinessCorePin=core;readinessConsumedPackage=held;
  }
  catch{held.Dispose();throw;}
 }
 void DisposeReadinessConsumedPackage(){readinessConsumedPackage?.Dispose();readinessConsumedPackage=null;}
 void WriteReadinessDiagnostic(string stage)
 {
  if(paper is null)throw new InvalidOperationException("FINANCIAL.READINESS.DIAGNOSTIC_ACTUAL_PAPER_REQUIRED");
  var body=new{Stage=stage,ActualFrameId=clock.ReplayFrameId,Observed=readinessConsumedPackage is{} consumed&&readinessCorePin is{} core?FinancialRootReadinessDiagnostics.Capture(paper,clock,core,consumed):FinancialRootReadinessDiagnostics.Capture(paper,clock)};
  TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2.WorkerV2Files.WriteImmutable(Path.Combine(invocation.Worker.MutableDirectory,"readiness-"+stage+".json"),body);
 }
}
