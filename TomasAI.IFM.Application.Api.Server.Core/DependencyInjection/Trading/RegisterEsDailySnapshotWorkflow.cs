using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Entry;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Evaluation;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Financial;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
namespace TomasAI.IFM.Application.Api.Server.Core.DependencyInjection;
/// <summary>Shared actual operator construction. Profiles own audit, selection lease/clock and financial bindings.</summary>
public static class EsDailySnapshotWorkflowRegistration
{
 public static IServiceCollection AddEsDailySnapshotWorkflow(this IServiceCollection services)
  =>AddEsDailySnapshotWorkflow(services,false);
 public static IServiceCollection AddEsDailySnapshotWorkflow(this IServiceCollection services,bool publishDevelopmentStatus)
 {
  if(publishDevelopmentStatus)
  {
   services.TryAddSingleton<EsDailyWorkflowConsoleObserver>();
   services.AddHostedService(p=>p.GetRequiredService<EsDailyWorkflowConsoleObserver>());
  }
  services.TryAddSingleton<IEsDailySnapshotPhysicalClock>(p=>new EsDailySnapshotPhysicalClock(p.GetService<TimeProvider>()??TimeProvider.System));
  services.TryAddSingleton<IEsDailySnapshotCommandConsumer>(p=>{
   var clock=p.GetRequiredService<IEsDailySnapshotPhysicalClock>();
   return Create(p.GetRequiredService<IEsDailySnapshotDecisionSink>(),p.GetRequiredService<EsDailyCanonicalLimits>(),clock.PhysicalNowNs,
    clock.PhysicalClockDomain,p.GetService<IEsDailySnapshotSelectionBinding>(),p.GetService<IEsDailySnapshotPostDecisionHandoff>(),publishDevelopmentStatus?p.GetRequiredService<EsDailyWorkflowConsoleObserver>():null);
  });
  return services;
 }
 public static EsDailySnapshotWorkflow Create(IEsDailySnapshotDecisionSink audit,EsDailyCanonicalLimits limits,Func<long> physicalClockNs,string physicalClockDomain,IEsDailySnapshotSelectionBinding? selection,IEsDailySnapshotPostDecisionHandoff? financialHandoff)
  =>Create(audit,limits,physicalClockNs,physicalClockDomain,selection,financialHandoff,null);
 public static EsDailySnapshotWorkflow Create(IEsDailySnapshotDecisionSink audit,EsDailyCanonicalLimits limits,Func<long> physicalClockNs,string physicalClockDomain,IEsDailySnapshotSelectionBinding? selection,IEsDailySnapshotPostDecisionHandoff? financialHandoff,IEsDailySnapshotWorkflowObserver? observer)
 {
  ArgumentNullException.ThrowIfNull(audit);ArgumentNullException.ThrowIfNull(limits);ArgumentNullException.ThrowIfNull(physicalClockNs);ArgumentException.ThrowIfNullOrWhiteSpace(physicalClockDomain);
  return new(audit,physicalClockNs,limits,physicalClockDomain,new EsDailySnapshotMarketPolicy(),selection,new EsDailySnapshotCompositionPolicy(),new EsDailySnapshotRiskPolicy(limits),financialHandoff,observer);
 }
}
