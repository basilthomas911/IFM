using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using TomasAI.IFM.Application.EventProjector;
using TomasAI.IFM.Application.EventProjector.Contracts;
using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Application.Storage.EsDailySnapshot;
using TomasAI.IFM.Application.Storage.EsDailySnapshot.Binary;
using TomasAI.IFM.Application.Storage.EventSourceDb;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Events;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Command.Actor;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Evaluation;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
namespace TomasAI.IFM.Application.Api.Server.Core.DependencyInjection;
public static class EsDailySnapshotAuditRegistration
{
    /// <summary>Normal application binding to the existing workflow projector lifecycle. Isolated profiles may supply their own enforcing audit-only delivery owner.</summary>
    public static IServiceCollection AddEsDailySnapshotAudit(this IServiceCollection services)
    {
        services.TryAddSingleton<IEsDailyCommittedAuditDelivery>(provider=>new EsDailyAuditProjectorDelivery(provider.GetRequiredService<TomasAI.IFM.Shared.EventModelActor.Contracts.IContainerInstance>().Resolve<IEventProjector<IntrinsicTimeStrategyWorkflowCommandActor>>()));
        services.TryAddSingleton(provider=>new EsDailySnapshotAuditAppender(provider.GetRequiredService<IEventSourceActorDbContext>().DbWriter,provider.GetRequiredService<IEsDailyCommittedAuditDelivery>()));
        services.TryAddSingleton<EsDailySnapshotQueries>();
        services.TryAddSingleton<EsDailySourceOwnedAuditReader>();
        services.TryAddSingleton<IEsDailySnapshotDecisionSink>(provider=>
        {
            var config=provider.GetService<IConfiguration>()??new ConfigurationBuilder().Build();
            var section=config.GetSection("AppSettings:EsDailySnapshot:Audit");
            string[] keys=["MaximumItems","MaximumBytes","MaximumEvaluations","MaximumTrackingBytes","MaximumDiagnostics","AppendTimeoutMilliseconds","AppendJoinTimeoutMilliseconds","ShutdownTimeoutMilliseconds"];
            if(keys.Any(key=>section[key] is null))return new EsDailyUnavailableAuditSink("Audit recording is disabled: explicit audit count/byte/tracking/deadline limits are not configured. Strategy evaluation remains independent.");
            try
            {
                var options=new EsDailyAuditSinkOptions(section.GetValue<int>("MaximumItems"),section.GetValue<long>("MaximumBytes"),section.GetValue<int>("MaximumEvaluations"),section.GetValue<long>("MaximumTrackingBytes"),section.GetValue<int>("MaximumDiagnostics"),TimeSpan.FromMilliseconds(section.GetValue<double>("AppendTimeoutMilliseconds")),TimeSpan.FromMilliseconds(section.GetValue<double>("AppendJoinTimeoutMilliseconds")),TimeSpan.FromMilliseconds(section.GetValue<double>("ShutdownTimeoutMilliseconds")));
                options.Validate();
                var limits=provider.GetService<EsDailyCanonicalLimits>();
                if(limits is null)return new EsDailyUnavailableAuditSink("Audit recording requires explicit technical payload limits. Strategy evaluation remains independent.");
                var sink=new EsDailyBoundedAuditSink((source,token)=>provider.GetRequiredService<EsDailySnapshotAuditAppender>().TryAppendAsync(source,token),options,limits);
                var binary=new EsDailyBinaryAuditWriter(provider.GetRequiredService<IPostgresEventTransaction>());
                sink.BindBinaryRuntimeAppend((evaluations,token)=>{
                    return binary.AppendAsync(evaluations,EsDailyBinaryAuditWriter.ScopeOf(evaluations[0]),token);
                });
                return sink;
            }
            catch(Exception error){return new EsDailyUnavailableAuditSink("Audit limits are invalid: "+error.GetType().Name+". Strategy evaluation remains independent.");}
        });
        services.TryAddSingleton<IEsDailyAuditRecordingDiagnostics>(provider=>provider.GetRequiredService<IEsDailySnapshotDecisionSink>() as IEsDailyAuditRecordingDiagnostics??new EsDailyUnavailableAuditSink("The selected profile supplies its own recording sink and has not installed this diagnostic interface."));
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IHostedService,EsDailyAuditSinkLifecycle>());
        return services;
    }
}
