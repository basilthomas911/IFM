using System.Globalization;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Ifm.SnapshotNativeFeedOwner;
using TomasAI.IFM.Application.Api.Server.Core.DependencyInjection;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.Backtesting.CaseSupervision;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.MarketData.Contracts.Historical;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Financial;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
namespace Ifm.SnapshotNativeCoreSources;

/// <summary>Normal fact/capture/operator leaf bindings only. Does not start actors/hosted services, import data or resolve a broker.</summary>
public static class NativeFeedCoreSourceBindings
{
 public const string RoleId="FeedIntegration.NormalSources.v1";
 public static IServiceCollection AddOwnedNativeCoreSources(this IServiceCollection services,IConfiguration configuration,
  NativeFeedOwnedRequest request,ReplayTimeProvider businessClock,ReplayCausalBarrier barrier,ReplayCausalWorkRegistry causal,BoundedNativeBusinessSchedules businessSchedules,
  IMarketSessionCalendar calendar,AttemptSupervisor originalOwner,EsDailySnapshotNonfinancialRoleOptions role,
  Action<EsDailySnapshotOpeningReceipt> observePreparedIntent)
 {
  originalOwner.RequireAdmission();causal.RequireBinding(businessClock,barrier);
  if(!ReferenceEquals(businessSchedules.BusinessClock,businessClock)||businessSchedules.MaximumCallbacks!=request.Source.MaximumTimerCallbacks)throw new InvalidDataException("FEED.CORE.SCHEDULER_CLOCK_OR_BOUND_REQUIRED");
  var id=originalOwner.Identity;
  if(id.RunId!=request.RunId||id.Generation!=request.Generation||id.SubmittedRequestSha256!=request.SubmittedRequestSha256||
   businessClock.Identity.RunId!=request.RunId||businessClock.Identity.Generation!=request.Generation||businessClock.WorkerGenerationId!=request.NativeEpoch||
   role.RoleId!=RoleId||role.Contract!=request.Source.Contract||role.ValueDate!=request.Source.ValueDate||
   role.Namespace!=configuration["AppSettings:EsDailySnapshot:Namespace"]||role.EvaluationScopeId!=configuration["AppSettings:EsDailySnapshot:EvaluationScopeId"]||
   role.AdmissionExpiresUtc>id.HardDeadlineUtc-TimeSpan.FromSeconds(originalOwner.Profile.CleanupReserveSeconds))
   throw new InvalidDataException("FEED.CORE.ORIGINAL_ROLE_CLOCK_SCOPE_REQUIRED");
  int Positive(string name,int maximum)
  {var value=configuration["AppSettings:EsDailySnapshot:"+name];return int.TryParse(value,NumberStyles.None,CultureInfo.InvariantCulture,out var n)&&n>0&&n<=maximum?n:throw new InvalidDataException("FEED.CORE.EXPLICIT_LIMIT_REQUIRED:"+name);}
  var retained=Positive("RetainedSourceViews",65536);var market=Positive("RetainedMarketPublications",65536);var ema=Positive("RetainedEmaProvenance",65536);
  var sessions=Positive("RetainedFactSessions",64);_=Positive("RetainedTriggers",65536);_=Positive("MaximumDepth",128);_=Positive("MaximumBytes",1048576);_=Positive("MaximumCollectionCount",100000);
  var exclusive=new[]{typeof(NativeFeedCoreSourceCycles),typeof(EsDailyFactOnlyNativeMemory),typeof(EsDailySnapshotMarketMemory),typeof(EsDailyEmaProvenanceMemory),typeof(IEsDailyOrderedSourceConsumer),typeof(ReplayCausalWorkRegistry),typeof(IReplayBusinessScheduler)};
  if(services.Any(s=>exclusive.Contains(s.ServiceType)))throw new InvalidOperationException("FEED.CORE.CONFLICTING_SOURCE_OWNER");
  if(services.Any(s=>s.ServiceType==typeof(TimeProvider)&&!ReferenceEquals(s.ImplementationInstance,businessClock)))
   throw new InvalidOperationException("FEED.CORE.FOREIGN_BUSINESS_CLOCK");
  services.Replace(ServiceDescriptor.Singleton<TimeProvider>(businessClock));services.AddSingleton<IConfiguration>(configuration);
  services.AddSingleton(calendar);services.AddSingleton(causal);
  services.AddSingleton<IActorMessageOriginScope>(causal);services.AddSingleton<IActorMessageCompletionObserver>(causal);
  services.AddSingleton<IReplayCausalMessageTracker>(causal);services.AddSingleton<IReplayDurableEffectTracker>(causal);
  services.AddSingleton<IReplayDeferredWorkTracker>(causal);services.AddSingleton<IReplayClockBinding>(causal);services.AddSingleton<IReplayPendingWorkDiagnostics>(causal);
  services.AddSingleton<IReplayBusinessScheduler>(businessSchedules);
  services.AddSingleton(new EsDailyFactOnlyNativeMemory(retained));services.AddSingleton(new EsDailySnapshotMarketMemory(market));services.AddSingleton(new EsDailyEmaProvenanceMemory(ema));
  services.AddSingleton(p=>new EsDailyFactOnlyNativeIntake(p.GetRequiredService<EsDailyFactOnlyNativeMemory>(),calendar,businessClock,sessions));
  // This profile has no financial/exit mutation authority. Legacy research/financial recovery routes are untouched.
  services.AddSingleton<IEsDailyOrderedSourceConsumer>(p=>p.GetRequiredService<EsDailyFactOnlyNativeIntake>());
  services.AddEsDailySnapshotNonfinancialRole(role,originalOwner.PhysicalTime,observePreparedIntent);
  services.AddEsDailySnapshotCapture(configuration,"BacktestingFeed");
  services.AddEsDailySnapshotAudit();services.AddEsDailySnapshotWorkflow();
  // Real preparation/cold receipt owners are explicitly scheduled, never physical background polling or per-signal reads.
  services.TryAddSingleton<EsDailySnapshotPreparationOwner>();services.TryAddSingleton<EsDailyEmaProvenanceOwner>();
  services.AddSingleton(p=>new NativeFeedCoreSourceCycles(p.GetRequiredService<EsDailySnapshotPreparationOwner>(),p.GetRequiredService<EsDailySnapshotPreparationMemory>(),p.GetRequiredService<EsDailyEmaProvenanceOwner>(),originalOwner,request));
  return services;
 }
}

public sealed class NativeFeedCoreSourceCycles(EsDailySnapshotPreparationOwner preparation,EsDailySnapshotPreparationMemory memory,EsDailyEmaProvenanceOwner ema,
 AttemptSupervisor originalOwner,NativeFeedOwnedRequest request)
{
 readonly object gate=new();readonly Queue<string> diagnostics=[];
 bool schedulesRegistered;
 /// <summary>Call only from the closed source owner after quiet initialization. Uses the normal owning
 /// cycles and their existing 15-second/250-ms periods, dispatched by the actual awaited frame scheduler.
 /// This is not a native initialization receipt or an actor startup operation.</summary>
 public IDisposable RegisterAtBusinessStart(BoundedNativeBusinessSchedules schedules,ReplayTimeProvider clock)
 {
  lock(gate)
  {
   originalOwner.RequireAdmission();
   if(schedulesRegistered||!ReferenceEquals(schedules.BusinessClock,clock)||clock.GetUtcNow()!=request.BusinessStartUtc||
    clock.Identity.RunId!=request.RunId||clock.Identity.Generation!=request.Generation||clock.WorkerGenerationId!=request.NativeEpoch)
    throw new InvalidOperationException("FEED.CORE.SOURCE_CYCLE_PHASE_OR_OWNER");
   schedulesRegistered=true;
   IDisposable? first=null;
   try
   {
    first=schedules.Schedule("EsDailySnapshotPreparationOwner",TimeSpan.Zero,TimeSpan.FromSeconds(15),ct=>new ValueTask(RefreshPreparationAsync(ct)));
    var second=schedules.Schedule("EsDailyEmaProvenanceOwner",TimeSpan.Zero,TimeSpan.FromMilliseconds(250),ct=>new ValueTask(RefreshColdReceiptsAsync(ct)));
    return new CycleRegistrations(first,second);
   }
   catch{first?.Dispose();throw;} // Failed partial registration cannot reopen/reset the owning attempt.
  }
 }
 sealed class CycleRegistrations(IDisposable preparationCycle,IDisposable emaCycle):IDisposable
 {public void Dispose(){emaCycle.Dispose();preparationCycle.Dispose();}}
 public string[] Diagnostics{get{lock(gate)return diagnostics.ToArray();}}
 void Missing(Exception error){lock(gate){if(diagnostics.Count==64)diagnostics.Dequeue();diagnostics.Enqueue("FEED.CORE.SOURCE_CYCLE_UNAVAILABLE:"+error.GetType().Name);}}
 /// <summary>Runs genuine published configuration/reference/calendar/Guard/H2 owning reads outside capture. Missing families remain explicit.</summary>
 public Task RefreshPreparationAsync(CancellationToken token)=>originalOwner.RunIoAsync(ct=>Task.Run(async()=>
 {memory.Schedule(request.Source.Contract,request.Source.ValueDate);await preparation.RefreshScheduledAsync(ct);return true;},CancellationToken.None),token);
 /// <summary>Reads only actual requested original EMA event/log receipts from the owned event source.</summary>
 public Task RefreshColdReceiptsAsync(CancellationToken token)=>originalOwner.RunIoAsync(ct=>Task.Run(async()=>
 {try{await ema.RefreshRequestedAsync(ct);}catch(OperationCanceledException)when(ct.IsCancellationRequested){throw;}catch(Exception error){Missing(error);}return true;},CancellationToken.None),token);
}
