using System.Diagnostics;
using System.Text.Json;
using Ifm.Sp17ProcessIdentity;
using Ifm.SnapshotFinancialNormalRoot;
using Ifm.SnapshotNormalQualification;
using Ifm.SnapshotPresentationStreamNormalRoot;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using TomasAI.IFM.Application.Backtesting.CaseBindings;
using TomasAI.IFM.Application.Backtesting.CaseControl.WorkerBridge;
using TomasAI.IFM.Application.Backtesting.CaseResources;
using TomasAI.IFM.Application.Backtesting.CaseSupervision;
using TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Presentation;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.Workloads;
namespace Ifm.SnapshotPresentationStreamOwner;
public sealed record PresentationInvocationManifest(int Version,string Contract,bool RootAdmitted,string InputRoot,string NormalEnvironment,string AccountAlias,
 WorkerPinnedFile ComponentProfile,WorkerPinnedFile ConsumedPackage,WorkerPinnedFile RuntimeBindings,WorkerPinnedFile Provisioning,
 WorkerPinnedFile OriginalBudget,WorkerPinnedFile CommittedSources,WorkerPinnedFile? Control=null);
public sealed record PresentationInvocationEvidence(string Contract,string Phase,SupervisionSnapshot? Supervision,bool Joined,string? Failure,
 bool ActualNormalQueryActorStarted,bool ActualNormalQueryActorStopped,long ReadOnlyTransactions,long DeniedWriteAttempts,
 WorkerPinnedFile? ActualNativeReceipt,bool NativeExitZero,bool StrategyEvaluated,bool FinancialCapability)
 {public PresentationRootStartupEvidence? ActualStartupEvidence{get;init;}}
public static class PresentationInvocationRunner
{
 public static bool CleanTermination(SupervisionSnapshot? s,bool joined)=>joined&&s is{Failure:null,UnjoinedEffects:0,CompletedFaultedEffects:0,UntrackedPhysicalEffects:false,OwnedExpectedWaits:0};
 public static bool Successful(PresentationInvocationEvidence e)=>e.Contract=="NormalPresentationInvocationEvidence.v1"&&e.Phase=="PresentationComplete"&&e.Failure is null&&e.ActualNormalQueryActorStarted&&e.ActualNormalQueryActorStopped&&e.ReadOnlyTransactions>=6&&e.DeniedWriteAttempts==0&&e.ActualNativeReceipt is not null&&e.NativeExitZero&&!e.StrategyEvaluated&&!e.FinancialCapability&&CleanTermination(e.Supervision,e.Joined);
 public static async Task<PresentationInvocationEvidence> ExecuteAsync(WorkerPinnedFile invocation,CancellationToken token)
 {
  WorkerV2Files.Verify(invocation);var m=WorkerV2Files.ReadJson<PresentationInvocationManifest>(invocation.Path,1048576);
  if(m.Version!=1||m.Contract!="NormalPresentationInvocation.v1"||!m.RootAdmitted||m.NormalEnvironment!="Backtesting"||m.Control is null)throw new InvalidDataException("PRESENTATION.INVOCATION.EXACT_ROOT_ADMISSION_REQUIRED");
  foreach(var pin in new[]{m.ComponentProfile,m.ConsumedPackage,m.RuntimeBindings,m.Provisioning,m.OriginalBudget,m.CommittedSources,m.Control})WorkerV2Files.Verify(pin);
  var profile=PresentationComponentProfile.Read(m.ComponentProfile);using var package=new SnapshotConsumedPackage(m.ConsumedPackage,PresentationComponentProfile.ProfileId);
  foreach(var assembly in new[]{typeof(PresentationInvocationRunner).Assembly,typeof(PresentationStreamQueryRoot).Assembly,System.Reflection.Assembly.GetEntryAssembly()!})package.RequireLoadedOwner(assembly);
  var request=WorkerV2Files.ReadJson<RuntimeBindingRequest>(m.RuntimeBindings.Path,1048576);var provision=WorkerV2Files.ReadJson<CaseResourceBackendReceipt>(m.Provisioning.Path,1048576);var identity=WorkerV2Files.ReadJson<AttemptBudgetIdentity>(m.OriginalBudget.Path,1048576);
  if(identity.RunId!=request.RunId||identity.Generation!=request.Generation||identity.SubmittedRequestSha256!=request.RequestSha256)throw new InvalidDataException("PRESENTATION.INVOCATION.ORIGINAL_BUDGET_SUBJECT");
  using var owner=new AttemptSupervisor(profile.Binding.Resources,identity,_=>{},TimeProvider.System);await using var control=new PresentationControl(m.Control,owner,request.Validate().MutableDirectory);using var cancel=CancellationTokenSource.CreateLinkedTokenSource(token,control.Stop);token=cancel.Token;
  PresentationStreamQueryRoot? root=null;PresentationVerifiedSource? pg=null;bool started=false,stopped=false,joined=false,nativeExit=false;WorkerPinnedFile? nativeReceipt=null;string? failure=null;PresentationRootStartupEvidence? actualStartup=null;
  try
  {
   control.RequireStartup();var resources=new FinancialPrivateResourceBindings(request,provision,profile.Binding.Resources,Environment.GetEnvironmentVariable);pg=await resources.CreatePresentationReadOnlySourceAsync(owner,token);
   var original=NormalAuditSourceArtifactReader.Read(m.CommittedSources,m.InputRoot,profile.SourceProfile);var snapshot=original.ExpectedCase.Snapshots[0];var config=new ConfigurationManager();config[TradingWorkloadPolicy.ConfigurationKey]=TradingWorkloadPolicy.DailyFuturesProfile;config["AppSettings:Fmp:Enabled"]="false";config["TradeBroker:Emulator:AccountAlias"]=m.AccountAlias;
   var metadata=WorkerV2Files.ReadJson<PresentationRecordedMetadata>(profile.Presentation.RecordedMetadata.Path,1048576);root=PresentationStreamQueryRoot.Prepare(config,new OwnedEnvironment{ContentRootPath=request.Validate().MutableDirectory},NullLogger.Instance,new(1,true,request.RunId,request.Generation,snapshot.Identity.Namespace,snapshot.Identity.EvaluationScopeId,owner.Profile.Sha256),owner.PhysicalTime,owner,resources,profile.Manifest.Nats,pg.Actual,metadata);
   await root.StartAsync(token);started=true;control.RequireStartup();control.PublishQueryReady();await control.WaitForRunningAsync(token);control.Require();
   var capability=await root.QueryThroughNormalActorAsync(new(){Kind=EsDailyPresentationKind.Capabilities,Subject=new(ActorType.Query,GetEsDailyPresentationQuery.Actor,GetEsDailyPresentationQuery.Verb,"none")},token);
   if(capability.PayloadKind!="Capabilities")throw new InvalidDataException("PRESENTATION.INVOCATION.NORMAL_CAPABILITIES_FAILED");
   WorkerV2Files.WriteImmutable(Path.Combine(control.ProtocolRoot,"normal-query-network-readiness.json"),new{Contract="NormalPresentationActualQueryRoundtrip.v1",ActualNormalQueryRequestCompleted=true,Subject="Query.EsDailySnapshotQuery.GetPresentation.none",ActualBindings=root.DescribeActualStartedQueryTransport(),capability.PayloadKind,capability.BodySha256,BodyBytes=capability.BodyUtf8.Length,RuntimePrincipal=request.Validate().RuntimePrincipal,ActualPhysicalUtc=owner.PhysicalTime.GetUtcNow(),NativeNotStarted=true,FinancialPermission=false});
   var output=Path.Combine(control.ProtocolRoot,"native-output");var begin=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);var actual=RunNativeAsync(begin.Task,profile.Presentation,output,owner,control,token);try{owner.TrackEstablishedEffect(actual);begin.SetResult();}catch(Exception e){begin.TrySetException(e);throw;}
   nativeReceipt=await actual;nativeExit=true;
  }
  catch(Exception e){failure=e.ToString();}
  finally
  {
   actualStartup=root?.CaptureActualStartupEvidence();
   if(root is not null){try{await root.DisposeAsync();stopped=true;}catch(Exception e){failure??="PRESENTATION.ROOT.STOP_FAILED:"+e.GetType().Name;}}
   if(root is not null)try{await owner.RunCleanupAsync(ct=>{ct.ThrowIfCancellationRequested();WorkerV2Files.WriteImmutable(Path.Combine(control.ProtocolRoot,"presentation-query-primary-diagnostics.json"),new{Contract="PresentationActualStartupDiagnostics.v1",BeforeActualShutdown=actualStartup,AfterActualShutdown=root.CaptureActualStartupEvidence(),ActorReadinessInferred=false,OriginalFailure=failure});return Task.FromResult(true);});}catch(Exception e){failure=(failure??"")+"\nPRESENTATION.ROOT.STARTUP_DIAGNOSTICS_RETENTION_FAILED:"+e.GetType().Name;}
   joined=await owner.JoinAsync(CancellationToken.None);
  }
  return new("NormalPresentationInvocationEvidence.v1",failure is null?"PresentationComplete":"PresentationFailed",owner.Snapshot(),joined,failure,started,stopped,pg?.ReadOnlyRole.ReadOnlyCalls??0,pg?.ReadOnlyRole.DeniedWriteAttempts??0,nativeReceipt,nativeExit,false,false){ActualStartupEvidence=actualStartup};
 }
 static async Task<WorkerPinnedFile> RunNativeAsync(Task admitted,PresentationProfileManifest profile,string output,AttemptSupervisor owner,PresentationControl control,CancellationToken token)
 {
  await admitted;control.Require();WorkerV2Files.Verify(profile.NativeExecutable);WorkerV2Files.Verify(profile.NativeInput);
  using var imageLease=new FileStream(profile.NativeExecutable.Path,FileMode.Open,FileAccess.Read,FileShare.Read);if(imageLease.Length!=profile.NativeExecutable.Bytes||Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(imageLease))!=profile.NativeExecutable.Sha256)throw new InvalidDataException("PRESENTATION.NATIVE.HELD_IMAGE_PIN");
  var start=new ProcessStartInfo(profile.NativeExecutable.Path){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true,WorkingDirectory=Path.GetDirectoryName(profile.NativeExecutable.Path)!};
  start.ArgumentList.Add(profile.NativeInput.Path);start.ArgumentList.Add(profile.NativeInput.Sha256);start.ArgumentList.Add(output);
  var temp=WorkerProcessEnvironment.Configure(start,control.ProtocolRoot);Directory.CreateDirectory(temp);
  PresentationNativeEnvironment.ConfigureOwnedProfile(start,control.ProtocolRoot);
  using(var secret=JsonDocument.Parse(Environment.GetEnvironmentVariable("NATS_FINANCIAL_OWNED_KEY")??throw new InvalidDataException("PRESENTATION.NATIVE.SCOPED_NATS_SECRET_REQUIRED"))){start.Environment["IFM_SP17_NATS_USER"]=secret.RootElement.GetProperty("userid").GetString()!;start.Environment["IFM_SP17_NATS_PASSWORD"]=secret.RootElement.GetProperty("password").GetString()!;}
  control.Require();WorkerV2Files.WriteImmutable(Path.Combine(control.ProtocolRoot,"native-launch-intent.json"),new{ExpectedImage=profile.NativeExecutable,Input=profile.NativeInput,ImageObserved=false});
  using var child=Process.Start(start)??throw new IOException("PRESENTATION.NATIVE.PROCESS_CREATE_FAILED");WorkerProcessIdentity? actual=null;
  using var logs=new CancellationTokenSource();Task stdout=Task.CompletedTask,stderr=Task.CompletedTask;bool drainsStarted=false;
  void StartDrains(){if(drainsStarted)return;stdout=PresentationConsoleCapture.DrainAsync(child.StandardOutput,Path.Combine(control.ProtocolRoot,"native-stdout.log"),owner,logs.Token);stderr=PresentationConsoleCapture.DrainAsync(child.StandardError,Path.Combine(control.ProtocolRoot,"native-stderr.log"),owner,logs.Token);drainsStarted=true;}
  try{var captured=PresentationProcessIdentityCapture.Capture(child,profile.NativeExecutable.Path,profile.NativeExecutable.Sha256,Math.Min(5000,owner.Profile.IoSeconds*1000),token);actual=new(captured.ProcessId,captured.StartedUtcTicks,captured.Image,captured.ImageSha256);WorkerV2Files.WriteImmutable(Path.Combine(control.ProtocolRoot,"native-kernel-identity.json"),captured);WorkerV2Files.WriteImmutable(Path.Combine(control.ProtocolRoot,"native-actual-launch.json"),actual);StartDrains();await child.WaitForExitAsync(token);await Task.WhenAll(stdout,stderr).WaitAsync(token);}
  catch(Exception primary){StartDrains();if(!child.HasExited){
    // Stop only this retained CreateProcess object, never a reopened PID or guessed image.
    child.Kill(false);await child.WaitForExitAsync(CancellationToken.None);
   }await Task.WhenAll(stdout,stderr).WaitAsync(owner.CleanupToken);WorkerV2Files.WriteImmutable(Path.Combine(control.ProtocolRoot,"native-actual-exit.json"),new{Actual=actual,ActualCreatedProcessId=child.Id,ImageObserved=actual is not null,child.ExitCode,Joined=child.HasExited,PrimaryFailure=primary.ToString()});throw;}
  WorkerV2Files.WriteImmutable(Path.Combine(control.ProtocolRoot,"native-actual-exit.json"),new{Actual=actual,child.ExitCode,Joined=child.HasExited});if(child.ExitCode!=0)throw new InvalidOperationException("PRESENTATION.NATIVE.ACTUAL_NONZERO_EXIT");
  var path=Path.Combine(output,"native-stream-receipt.json");var bytes=WorkerV2Files.Read(path,1048576);using var receipt=JsonDocument.Parse(bytes);var r=receipt.RootElement;if(r.GetProperty("Contract").GetString()!="ActualRecordedNormalStreamReceipt.v1"||!r.GetProperty("Accepted").GetBoolean()||r.GetProperty("FinancialCommands").GetInt32()!=0||r.GetProperty("StrategyEvaluated").GetBoolean()||!r.GetProperty("ActualStreamJoined").GetBoolean()||r.GetProperty("ActualNativeFrames").GetInt32()<1||r.GetProperty("OriginalPhysicalPollSeconds").GetInt32()!=30||!r.GetProperty("ActualPartialSummary").GetBoolean()||!r.GetProperty("ActualCompletedSummary").GetBoolean()||!r.GetProperty("ActualPartialDetail").GetBoolean()||!r.GetProperty("ActualCompletedDetail").GetBoolean()||r.GetProperty("Errors").GetArrayLength()!=0)throw new InvalidDataException("PRESENTATION.STREAM.ACTUAL_PARTIAL_TO_COMPLETE_REQUIRED");return new(path,bytes.Length,WorkerV2Files.Hash(bytes));
 }
 sealed class OwnedEnvironment:IHostEnvironment{public string EnvironmentName{get;set;}="Backtesting";public string ApplicationName{get;set;}="SnapshotPresentationInvocation";public string ContentRootPath{get;set;}="";public IFileProvider ContentRootFileProvider{get;set;}=new NullFileProvider();}
}
