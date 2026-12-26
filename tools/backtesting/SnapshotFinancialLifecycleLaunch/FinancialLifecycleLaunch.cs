using System.Reflection;
using System.Collections.Immutable;
using System.Text.Json;
using Ifm.InMemoryCSharp;
using Ifm.SnapshotFinancialAggregateAdapter;
using Ifm.SnapshotFinancialOwnedInvocation;
using TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
namespace Ifm.SnapshotFinancialLifecycleLaunch;

// This is an immutable input association, not a financial authority or new worker protocol.
public sealed record FinancialLifecycleLaunchInput(int Version,string Contract,WorkerPinnedFile ChildInput,WorkerPinnedFile Envelope);
public static class FinancialLifecycleLaunchRules
{
 public static T Read<T>(WorkerPinnedFile pin,long maximum=33554432){WorkerV2Files.Verify(pin);var bytes=WorkerV2Files.Read(pin.Path,maximum);WorkerV2Files.RejectDuplicateProperties(bytes);return JsonSerializer.Deserialize<T>(bytes,WorkerV2Files.Json)??throw new InvalidDataException("FINANCIAL.LIFECYCLE.NULL");}
 public static SnapshotRuntimeProfileBinding Profile(FinancialOwnedInvocationEnvelope e)
 {var options=EsDailySnapshotJson.CreateOptions();var m=JsonSerializer.Deserialize<SnapshotRuntimeProfileManifest>(WorkerV2Files.Read(e.Worker.ProfileManifest.Path,1048576),options)!;var p=JsonSerializer.Deserialize<EsDailyEffectPolicy>(WorkerV2Files.Read(e.Worker.EffectPolicy.Path,1048576),options)!;var t=m.TransportLimits??throw new InvalidDataException("FINANCIAL.LIFECYCLE.BOUNDS_REQUIRED");return SnapshotRuntimeProfiles.Resolve(e.Worker.ProfileManifest,e.Worker.Profile,p,new(t.MaximumDepth,t.MaximumSnapshotBytes,t.MaximumCollectionCount));}
 public static (FinancialPretradeChildInput Input,FinancialOwnedInvocationEnvelope Envelope,SnapshotRuntimeProfileBinding Profile) Require(WorkerPinnedFile launchPin)
 {
  var launch=Read<FinancialLifecycleLaunchInput>(launchPin,1048576);if(launch.Version!=1||launch.Contract!="FinancialLifecycleLaunchInput.v1")throw new InvalidDataException("FINANCIAL.LIFECYCLE.LAUNCH_SCHEMA");
  var input=Read<FinancialPretradeChildInput>(launch.ChildInput,1048576);if(input.Version!=1||input.Contract!="FinancialPretradeChild.v1"||input.Envelope!=launch.Envelope)throw new InvalidDataException("FINANCIAL.LIFECYCLE.EXACT_CHILD_INPUT_REQUIRED");
  var e=Read<FinancialOwnedInvocationEnvelope>(launch.Envelope,1048576);FinancialOwnedEnvelope.Validate(e);
  WorkerV2Files.Within(e.Worker.MutableDirectory,launchPin.Path);WorkerV2Files.Within(e.Worker.MutableDirectory,launch.ChildInput.Path);
  foreach(var p in new[]{input.Composition,input.PreparationRecipe,input.NativeRequest,input.StartupInput,input.Control})WorkerV2Files.Verify(p);
  if(input.Composition!=e.CompositionRecipe)throw new InvalidDataException("FINANCIAL.LIFECYCLE.EXACT_COMPOSITION_REQUIRED");
  var profile=Profile(e);var intent=FinancialStartupIntentRules.Require(e,profile);FinancialStartupIntentRules.RequirePromotion(intent.Kind,true);
  return(input,e,profile);
 }
 public static void RequirePolicy(FinancialLifecycleExecutionPolicy p,FinancialOwnedInvocationEnvelope e)
 {if(p.Version!=1||p.Contract!="FinancialLifecycleExecutionPolicy.v1"||p.Subject!=e.Subject||p.Package!=e.AdapterPackage||p.Profile!=e.Worker.ProfileManifest||p.Case!=e.Worker.Case||p.EffectPolicy!=e.Worker.EffectPolicy||p.ControllerId!=e.Worker.ControllerId||p.ControllerEpoch!=e.Worker.ControllerEpoch||p.StartOperationId!=e.Worker.Subject.StartOperationId)throw new InvalidDataException("FINANCIAL.LIFECYCLE.EXACT_REVIEWED_POLICY_REQUIRED");}
}
public static class FinancialLifecycleInvocationAuthor
{
 // The caller must supply separately reviewed explicit authority. Never derive it from an oracle,
 // retained old startup receipt, successful result, or PretradeOnly permission.
 public static WorkerPinnedFile Author(WorkerPinnedFile preparedInput,WorkerPinnedFile reviewedPolicy,string freshDirectory)
 {
  var input=FinancialLifecycleLaunchRules.Read<FinancialPretradeChildInput>(preparedInput,1048576);var e=FinancialLifecycleLaunchRules.Read<FinancialOwnedInvocationEnvelope>(input.Envelope,1048576);FinancialOwnedEnvelope.Validate(e);
  var policy=FinancialLifecycleLaunchRules.Read<FinancialLifecycleExecutionPolicy>(reviewedPolicy,65536);FinancialLifecycleLaunchRules.RequirePolicy(policy,e);WorkerV2Files.Within(e.Worker.MutableDirectory,reviewedPolicy.Path);WorkerV2Files.Within(e.Worker.MutableDirectory,freshDirectory);
  if(Directory.Exists(freshDirectory))throw new IOException("FINANCIAL.LIFECYCLE.FRESH_AUTHOR_DIRECTORY_REQUIRED");Directory.CreateDirectory(freshDirectory);
  WorkerPinnedFile Write(string name,object value){var path=Path.Combine(freshDirectory,name);WorkerV2Files.WriteImmutable(path,value);return new(path,new FileInfo(path).Length,WorkerV2Files.Hash(File.ReadAllBytes(path)));}
  var intent=Write("startup-intent.json",new FinancialStartupIntent(1,"FinancialStartupIntent.v1",e.Subject,FinancialStartupIntentKind.PrepareThenActivate,e.AdapterPackage,e.Worker.ProfileManifest,e.Worker.Case,e.Worker.EffectPolicy,reviewedPolicy));
  var ep=Write("envelope.json",e with{StartupIntent=intent});var child=Write("child-input.json",input with{Envelope=ep});var launch=Write("launch.json",new FinancialLifecycleLaunchInput(1,"FinancialLifecycleLaunchInput.v1",child,ep));FinancialLifecycleLaunchRules.Require(launch);return launch;
 }
}
public static class FinancialLifecycleWorkerDispatch
{
 public static Task<int> RunAsync(string[] args)=>RunCoreAsync(args,null);
 /// <summary>Explicit isolated prepared-wave composition. Original invocation and financial gates remain unchanged.</summary>
 public static Task<int> RunPreparedInMemoryAsync(string[] args,
  Func<FinancialPretradeChildInput,FinancialOwnedInvocationEnvelope,Func<FinancialPreparedWaveScope,ImmutableArray<FinancialPreparedWaveItem>>> prepare)
 {ArgumentNullException.ThrowIfNull(prepare);return RunCoreAsync(args,prepare);}
 static async Task<int> RunCoreAsync(string[] args,
  Func<FinancialPretradeChildInput,FinancialOwnedInvocationEnvelope,Func<FinancialPreparedWaveScope,ImmutableArray<FinancialPreparedWaveItem>>>? prepare)
 {
  if(args.Length!=4||args[0]!="--run"||!Path.IsPathFullyQualified(args[1])||!Path.IsPathFullyQualified(args[3])||File.Exists(args[3]))throw new ArgumentException("--run lifecycle-launch.json exactSHA NEW-absolute-evidence.json");
  var bytes=WorkerV2Files.Read(args[1],1048576);if(WorkerV2Files.Hash(bytes)!=args[2])throw new InvalidDataException("FINANCIAL.LIFECYCLE.LAUNCH_PIN");var pin=new WorkerPinnedFile(args[1],bytes.Length,args[2]);
  var (input,e,profile)=FinancialLifecycleLaunchRules.Require(pin);WorkerV2Files.Within(e.Worker.ProtocolDirectory,args[3]);
  // Reject before composition/factory effects. Existing library independently rechecks package,
  // current parent/epoch/profile, and actual same-run qualification before any business admission.
  using(var package=new SnapshotConsumedPackage(e.AdapterPackage,profile.Manifest.ProfileId,"BootstrapReady")){package.RequireLoadedOwner(Assembly.GetEntryAssembly()!);package.RequireLoadedOwner(typeof(FinancialLifecycleWorkerDispatch).Assembly);}
  var startup=FinancialLifecycleLaunchRules.Read<FinancialAggregateStartupInput>(input.StartupInput,1048576);
  if(startup.InMemoryPreparedReplay!=(prepare is not null))throw new InvalidDataException("FINANCIAL.MEMORY.EXPLICIT_MATCHING_SOURCE_FACTORY_REQUIRED");
  if(prepare is not null&&(profile.Resources.TotalSeconds!=120||profile.Resources.FixturePreparationSeconds>profile.Resources.TotalSeconds-profile.Resources.CleanupReserveSeconds))
   throw new InvalidDataException("FINANCIAL.MEMORY.WHOLE_CASE_120_SECOND_BUDGET_REQUIRED");
  // Prepared input loading occurs once, after package admission and before any factory effects.
  var wave=prepare?.Invoke(input,e);
  var progress=new FinancialLifecyclePreparedProgress(e);
  var lifetime=new RetainedOriginalLifetime(e);
  var factory=wave is null?new FinancialAggregateFactory(input,lifetime,progress.Report):new FinancialAggregateFactory(input,lifetime,progress.Report,wave);
  if(startup.InMemoryPreparedReplay)lifetime.BindOriginalUnadmittedCleanup(factory.TryCleanupOriginalUnadmittedAsync);
  return await FinancialOwnedWorkerEntry.RunAsync(["--run",input.Envelope.Path,input.Envelope.Sha256,args[3]],new FinancialLifecycleRunningFactory(factory));
 }
 sealed class RetainedOriginalLifetime(FinancialOwnedInvocationEnvelope envelope):IFinancialWorkerLifetimeBoundary
 {
  FinancialWorkerLifetimeLease? original;
  Func<FinancialOwnedSubject,Task<bool>>? originalUnadmittedCleanup;
  public void BindOriginalUnadmittedCleanup(Func<FinancialOwnedSubject,Task<bool>> callback)
  {ArgumentNullException.ThrowIfNull(callback);if(original is not null||originalUnadmittedCleanup is not null)throw new InvalidOperationException("FINANCIAL.LIFECYCLE.ONE_ORIGINAL_CLEANUP_BINDING_REQUIRED");originalUnadmittedCleanup=callback;}
  public async Task RetainOriginalWorkerAsync(FinancialWorkerLifetimeLease lease)
  {
   if(lease.Subject!=envelope.Subject||Interlocked.CompareExchange(ref original,lease,null) is not null)throw new InvalidDataException("FINANCIAL.LIFECYCLE.ORIGINAL_LIFETIME_REQUIRED");
   var path=Path.Combine(envelope.Worker.ProtocolDirectory,"financial-retained-original-lifetime.json");WorkerV2Files.WriteImmutable(path,new{Contract="FinancialRetainedOriginalLifetime.v1",Subject=envelope.Subject,Actual=WorkerV2Files.CurrentProcess(),Supervision=lease.OriginalSupervision,FinancialReadiness=false});
   // This boundary runs outside the tracked preparation task and cannot construct replacement owners.
   if(originalUnadmittedCleanup is{} cleanup)
   {
    try
    {
     var cleaned=await cleanup(lease.Subject).ConfigureAwait(false);
     if(cleaned&&await lease.ReleaseAfterActualJoinAsync().ConfigureAwait(false))
     {
      WorkerV2Files.WriteImmutable(Path.Combine(envelope.Worker.ProtocolDirectory,"financial-unadmitted-original-release.json"),
       new{Contract="FinancialUnadmittedOriginalRelease.v1",Subject=envelope.Subject,OriginalLeaseReleased=true,FailedAttemptPreserved=true,FinancialReconciliationClaimed=false});
      return;
     }
    }
    catch(Exception error)
    {
     var message=error.ToString();WorkerV2Files.WriteImmutable(Path.Combine(envelope.Worker.ProtocolDirectory,"financial-unadmitted-original-cleanup-failed.json"),
      new{Contract="FinancialUnadmittedOriginalCleanupFailed.v1",Subject=envelope.Subject,OriginalsRetained=true,FailedAttemptPreserved=true,Failure=message[..Math.Min(message.Length,4096)]});
    }
   }
   await lease.WaitForActualReleaseAsync().ConfigureAwait(false);
  }
 }
}


