using System.Diagnostics;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
using System.Security.Cryptography;
using System.Text.Json;
using Ifm.SnapshotNativeMappingProbe;
using Ifm.SnapshotNativeFeedOwner;
using TomasAI.IFM.Application.Backtesting.CaseAccess;
using TomasAI.IFM.Application.Backtesting.CaseSupervision;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
if(args.Length==4&&args[0]=="--file-preflight"){Console.WriteLine(await NativeMappingFilePreparation.RunComponentAsync(args[1],args[2],args[3]=="MissingProvision"));return 0;}
if(args.Length==2&&args[0]=="--author"){Console.WriteLine(NativeMappingRecipeAuthor.Write(args[1]));return 0;}
if(args.Length!=4)throw new ArgumentException("<request.json> <request raw sha256> <root-admission.json> <NEW result.json>");
var requestPath=Path.GetFullPath(args[0]);var requestBytes=await File.ReadAllBytesAsync(requestPath);
if(requestBytes.Length>1048576||Hash(requestBytes)!=args[1])throw new InvalidDataException("MAPPING.REQUEST_EXACT_PIN");
var packet=JsonSerializer.Deserialize<NativeMappingInvocation>(requestBytes,new JsonSerializerOptions{RespectRequiredConstructorParameters=true,UnmappedMemberHandling=System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow})??throw new InvalidDataException("MAPPING.REQUEST_NULL");
if(packet.Schema!="IFM.SP16.NativeMappingInvocation.v1"||packet.StrategyEvaluationAllowed||packet.FinancialExecutionAllowed||packet.NativeHistoryInitialization!=OwnedNativeMappingSession.EmptyHistoryMode)throw new InvalidDataException("MAPPING.NONFINANCIAL_EXPLICIT_INVOCATION");
var request=packet.Request;var profile=SupervisionProfile.Read(await File.ReadAllBytesAsync(packet.PhysicalProfile.Path),packet.PhysicalProfile.Sha256);
var admissionPath=Path.GetFullPath(args[2]);var admissionBytes=await File.ReadAllBytesAsync(admissionPath);if(admissionBytes.Length>65536)throw new InvalidDataException("MAPPING.ADMISSION_BOUND");
var admission=new WorkerPinnedFile(admissionPath,admissionBytes.Length,Hash(admissionBytes));
var output=Path.GetFullPath(args[3]);if(File.Exists(output)||!output.StartsWith(Path.GetFullPath(request.MutableDirectory)+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("MAPPING.FRESH_OWNED_OUTPUT");
var held=new List<FileStream>();CaseAccessSession? access=null;OwnedNativeMappingSession? session=null;Task? invocation=null;Exception? failure=null;object? result=null;object? cleanupFailure=null;Exception? watchdogFailure=null;object? diagnosticsBeforeCleanup=null;bool joined=false;var nativePins=new List<object>();long peakMemory=0;
using var owner=new AttemptSupervisor(profile,AttemptBudgetIdentity.Create(Guid.NewGuid(),request.SubmittedRequestSha256,DateTimeOffset.UtcNow,profile).BindRun(request.RunId,request.Generation),_=>{});
try{
 if(packet.Pins.Length is <1 or >4096||packet.Pins.Sum(p=>p.Bytes)>1073741824)throw new InvalidDataException("MAPPING.PIN_BOUNDS");
 foreach(var pin in packet.Pins.Append(packet.PhysicalProfile).Append(admission)){
  if(!Path.IsPathFullyQualified(pin.Path)||pin.Bytes is <1 or >268435456||pin.Sha256.Length!=64)throw new InvalidDataException("MAPPING.EXACT_PIN_SHAPE");foreach(var part in Parents(pin.Path))if((File.Exists(part)||Directory.Exists(part))&&(File.GetAttributes(part)&FileAttributes.ReparsePoint)!=0)throw new InvalidDataException("MAPPING.LINKED_PIN_FORBIDDEN");var f=new FileStream(pin.Path,FileMode.Open,FileAccess.Read,FileShare.Read);held.Add(f);
  if(f.Length!=pin.Bytes||HashStream(f)!=pin.Sha256)throw new InvalidDataException("MAPPING.PIN_CHANGED");
 }
 var ownAssembly=Path.GetFullPath(typeof(NativeMappingEpoch).Assembly.Location);var ownExe=Path.GetFullPath(Environment.ProcessPath!);
 if(!packet.Pins.Any(p=>Path.GetFullPath(p.Path)==ownAssembly)||!packet.Pins.Any(p=>Path.GetFullPath(p.Path)==ownExe))throw new InvalidDataException("MAPPING.ACTUAL_TOOL_UNPINNED");
 var clock=new ReplayTimeProvider(request.InitialUtc,new(request.RunId,request.Generation),64);var barrier=new ReplayCausalBarrier(clock.Identity,4096);var causal=new ReplayCausalWorkRegistry(clock,barrier);
 access=new CaseAccessSession(NativeMappingAccess.Policy(request,admission),()=>owner.RequireAdmission());
 session=new(request,owner,access,clock,barrier,causal,packet.Effects,new(128,1048576,100000),()=>owner.RequireAdmission(),identity=>nativePins.Add(identity));
 var run=session.RunAsync(admission,owner.AdmissionToken);invocation=run;
 try{result=await NativeMappingObservation.AwaitSourceAsync(run,()=>{
  owner.RequireAdmission();using var self=Process.GetCurrentProcess();long memory=self.PrivateMemorySize64;
  if(session.NativeProcessIdentity is{} id){using var child=Process.GetProcessById(id.ProcessId);if(child.StartTime.ToUniversalTime().Ticks!=id.StartedUtcTicks||Path.GetFullPath(child.MainModule!.FileName)!=Path.GetFullPath(request.Executable.Path))throw new InvalidDataException("MAPPING.NATIVE_PROCESS_REUSED");memory=checked(memory+child.PrivateMemorySize64);}
  peakMemory=Math.Max(peakMemory,memory);if(memory>profile.ProcessMemoryBytes)throw new InvalidDataException("MAPPING.PROCESS_MEMORY_BOUND");
 },owner.AdmissionToken,task=>task.WaitAsync(TimeSpan.FromSeconds(owner.Profile.JoinSeconds),owner.PhysicalTime,owner.CleanupToken));}finally{joined=run.IsCompleted;}

}catch(Exception error){watchdogFailure=error;failure=session?.OriginalSourceFailure??NativeMappingObservation.OriginalFault(invocation)??error;}
finally{
 diagnosticsBeforeCleanup=session?.NativeDiagnostics;
 if(session is not null)try{await session.DisposeAsync();if(invocation is{} work&&work.IsCompleted)joined=true;}catch(Exception error){cleanupFailure=new{Category=error.GetType().Name,Code=error.Message};}
 failure=session?.OriginalSourceFailure??NativeMappingObservation.OriginalFault(invocation)??failure;
 access?.Dispose();foreach(var pin in held)pin.Dispose();
}
var passed=failure is null&&cleanupFailure is null&&joined;
await using(var file=new FileStream(output,FileMode.CreateNew,FileAccess.Write,FileShare.None)){await JsonSerializer.SerializeAsync(file,new{Schema="IFM.SP16.NativeMappingOwnedResult.v1",Passed=passed,RequestSha256=args[1],Admission=admission,ActualNativeProcesses=nativePins,NativeProcessStartObservations=session?.ObservedProcessStarts,Result=result,SourceTaskJoined=joined,PeakPrivateBytes=peakMemory,FailureCategory=failure?.GetType().Name,FailureMessage=failure?.Message,FailureStack=failure?.StackTrace,PrimaryReadLeaseCleanup=failure?.Data["BACKTEST.CONSTRUCTOR.READ_LEASE_CLEANUP"],FailedOperation=failure?.Data["BACKTEST.PROCESS.OPERATION_KIND"],ConstructorDiagnostics=failure?.Data["BACKTEST.CONSTRUCTOR.PROCESS_DIAGNOSTICS"],RemoteErrorPrefix=failure?.Data["BACKTEST.PROCESS.REMOTE_ERROR_PREFIX"],RemoteErrorSha256=failure?.Data["BACKTEST.PROCESS.REMOTE_ERROR_SHA256"],OperationBeforeTermination=failure?.Data["BACKTEST.PROCESS.BEFORE_TERMINATION"],OperationAfterTermination=failure?.Data["BACKTEST.PROCESS.AFTER_TERMINATION"],NativeDiagnosticsBeforeCleanup=diagnosticsBeforeCleanup,FinalNativeDiagnostics=session?.NativeDiagnostics,SourceStage=session?.CurrentStage,PendingRawInput=session?.PendingRawInput,PendingAppliedWire=session?.PendingAppliedWire,LastSuccessfulNativeClockUtc=session?.LastSuccessfulNativeClockUtc,CleanupFailure=cleanupFailure,Supervision=owner.Snapshot(),Access=access?.Snapshot(),WatchdogFailureCategory=watchdogFailure?.GetType().Name,WatchdogFailureMessage=watchdogFailure?.Message,StrategyEvaluated=false,FinancialLifecycleExecuted=false,FullFeedIntegrationQualified=false},new JsonSerializerOptions{WriteIndented=true});await file.FlushAsync();file.Flush(true);}
return passed?0:2;
static IEnumerable<string> Parents(string path){for(var p=Path.GetFullPath(path);!string.IsNullOrEmpty(p);p=Path.GetDirectoryName(p)!)yield return p;}
static string Hash(byte[] b)=>Convert.ToHexStringLower(SHA256.HashData(b));static string HashStream(Stream s)=>Convert.ToHexStringLower(SHA256.HashData(s));
public sealed record NativeMappingInvocation(string Schema,NativeFeedOwnedRequest Request,WorkerPinnedFile PhysicalProfile,WorkerPinnedFile[] Pins,EsDailyEffectPolicy Effects,bool StrategyEvaluationAllowed,bool FinancialExecutionAllowed,string NativeHistoryInitialization="Unspecified");




