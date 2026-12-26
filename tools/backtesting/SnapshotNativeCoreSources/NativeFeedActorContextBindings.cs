using Microsoft.Extensions.DependencyInjection;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Domain.MarketData.Analytics.FuturesItiSignal.Event.Actor;
using TomasAI.IFM.Domain.MarketData.Analytics.FuturesItiSignal.Realtime.Actor;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Capture;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Entry;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Evaluation;
namespace Ifm.SnapshotNativeCoreSources;

public sealed record NativeFeedActorContextInspection(string RealtimeContext,string CompletionContext,
 string SourceOwner,string CompletionIngress,string WorkflowConsumer,bool ActorsStarted=false,bool SourceDelivered=false);

/// <summary>Pre-start inspection of the real normal contexts. A registered leaf alone does not prove that
/// SimpleInjector-created actors receive it. This guard never starts an actor or admits a source frame.</summary>
public static class NativeFeedActorContextBindings
{
 public static NativeFeedActorContextInspection Require(IServiceProvider services,FuturesItiSignalRealtimeContext realtime,
  FuturesItiSignalEventContext completion,ReplayTimeProvider originalClock)
 {
  ArgumentNullException.ThrowIfNull(services);ArgumentNullException.ThrowIfNull(realtime);ArgumentNullException.ThrowIfNull(completion);
  var intake=services.GetRequiredService<EsDailyFactOnlyNativeIntake>();
  var ingress=services.GetRequiredService<IEsDailyLiveCompletionIngress>();
  var workflow=services.GetRequiredService<TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Entry.IEsDailySnapshotCommandConsumer>();
  if(!ReferenceEquals(services.GetRequiredService<TimeProvider>(),originalClock)||!ReferenceEquals(realtime.BusinessClock,originalClock)||
   !ReferenceEquals(realtime.EsDailySourceConsumer,intake)||!ReferenceEquals(services.GetRequiredService<IEsDailyOrderedSourceConsumer>(),intake))
   throw new InvalidOperationException("FEED.ACTOR.REALTIME_CLOCK_OR_FACT_OWNER_MISMATCH");
  if(ingress is not EsDailyLiveSnapshotIngress||workflow is not EsDailySnapshotWorkflow||
   !ReferenceEquals(completion.Container.Resolve<IEsDailyLiveCompletionIngress>(),ingress))
   throw new InvalidOperationException("FEED.ACTOR.COMPLETION_INGRESS_OR_WORKFLOW_MISMATCH");
  return new(realtime.GetType().FullName!,completion.GetType().FullName!,intake.GetType().FullName!,ingress.GetType().FullName!,workflow.GetType().FullName!);
 }
}
