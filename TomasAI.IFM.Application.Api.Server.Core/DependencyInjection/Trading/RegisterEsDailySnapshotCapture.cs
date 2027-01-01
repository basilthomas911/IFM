using System.Collections.Immutable;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Capture;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Entry;
namespace TomasAI.IFM.Application.Api.Server.Core.DependencyInjection;
public static class EsDailySnapshotCaptureRegistration
{
    /// <summary>Technical capture composition. No broker/account/parameter/history dependency is resolved.</summary>
    public static IServiceCollection AddEsDailySnapshotCapture(this IServiceCollection services, IConfiguration configuration, string environmentName)
    {
        services.TryAddSingleton<TimeProvider>(TimeProvider.System);
        // Freeze this registration episode's identity; configuration reload requires a new role.
        services.TryAddSingleton(EsDailyConfiguredAccountScope.FromConfiguration(configuration));
        services.TryAddSingleton(_ => new EsDailySourceFactStore(configuration.GetValue("AppSettings:EsDailySnapshot:RetainedSourceViews", 4096)));
        services.TryAddSingleton(_ => new EsDailyCanonicalLimits(configuration.GetValue("AppSettings:EsDailySnapshot:MaximumDepth", 128), configuration.GetValue("AppSettings:EsDailySnapshot:MaximumBytes", 4 * 1024 * 1024), configuration.GetValue("AppSettings:EsDailySnapshot:MaximumCollectionCount", 100000)));
        services.TryAddSingleton<TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.MarketCondition.Model.MarketConditionCalendarFactsCache>();
        services.TryAddSingleton<EsDailyRetainedSnapshotSourceReader>();
        services.TryAddSingleton<EsDailySnapshotPreparationMemory>();
        services.TryAddSingleton<EsDailySnapshotFinancialMemory>();
        services.TryAddSingleton(_=>new EsDailySnapshotMarketMemory(configuration.GetValue("AppSettings:EsDailySnapshot:RetainedMarketPublications",4096)));
        services.TryAddSingleton<TomasAI.IFM.Application.MarketData.Contracts.IFuturesMarketSourceObserver>(p=>p.GetRequiredService<EsDailySnapshotMarketMemory>());
        services.TryAddSingleton<TomasAI.IFM.Domain.MarketData.Analytics.Shared.Common.IFuturesAtrSourceObserver>(p=>p.GetRequiredService<EsDailySnapshotMarketMemory>());
        services.TryAddSingleton(_=>new EsDailyEmaProvenanceMemory(configuration.GetValue("AppSettings:EsDailySnapshot:RetainedEmaProvenance",4096)));
        services.TryAddSingleton<TomasAI.IFM.Domain.MarketData.Analytics.Shared.Common.IFuturesEmaSourceObserver>(p=>p.GetRequiredService<EsDailyEmaProvenanceMemory>());
        services.TryAddSingleton<IEsDailySnapshotSourceViewReader, EsDailyPreparedSnapshotSourceReader>();
        services.TryAddSingleton<IEsDailySnapshotCommandDispatcher, EsDailySnapshotWorkflowDispatcher>();
        services.TryAddSingleton<IEsDailySnapshotPhysicalClock>(provider => new EsDailySnapshotPhysicalClock(provider.GetRequiredService<TimeProvider>()));
        services.TryAddSingleton<IEsDailyPreparedSnapshotIngress>(provider => new EsDailySnapshotIngress(provider.GetRequiredService<IEsDailySnapshotSourceViewReader>(), provider.GetRequiredService<IEsDailySnapshotCommandDispatcher>(), _ => provider.GetRequiredService<IEsDailySnapshotPhysicalClock>().Mapping, provider.GetRequiredService<EsDailyCanonicalLimits>(), configuration.GetValue("AppSettings:EsDailySnapshot:RetainedTriggers", 4096)));
        services.TryAddSingleton(provider=>new EsDailySerializedSnapshotIngress(provider.GetRequiredService<IEsDailyPreparedSnapshotIngress>(),new EsDailySnapshotSerialOptions(
            configuration.GetValue("AppSettings:EsDailySnapshot:EntryQueueMaximumBatches",8),configuration.GetValue("AppSettings:EsDailySnapshot:EntryQueueMaximumDeclaredBytes",256L*1024*1024),
            TimeSpan.FromMilliseconds(configuration.GetValue("AppSettings:EsDailySnapshot:EntryQueueMaximumAgeMs",1000)),TimeSpan.FromMilliseconds(configuration.GetValue("AppSettings:EsDailySnapshot:EntryExecutionCancellationMs",5000)),
            TimeSpan.FromMilliseconds(configuration.GetValue("AppSettings:EsDailySnapshot:EntryShutdownJoinMs",5000))),provider.GetRequiredService<TimeProvider>()));
        // Normal live ITIs and price milestones share the typed single-strategy route. Legacy canonical
        // capture remains explicitly resolvable for historical compatibility, never a live fallback.
        services.TryAddSingleton<IEsDailyTypedLiveRuntimeProvider,EsDailyUnavailableTypedLiveRuntimeProvider>();
        services.TryAddSingleton<EsDailyTypedLiveOutcomeMemory>();
        services.TryAddSingleton<IEsDailyTypedLiveOutcomePublisher>(p=>p.GetRequiredService<EsDailyTypedLiveOutcomeMemory>());
        services.TryAddSingleton(p=>new EsDailyTypedLiveSnapshotIngress(p.GetRequiredService<IEsDailySnapshotSourceViewReader>(),p.GetRequiredService<IEsDailyTypedLiveRuntimeProvider>(),p.GetRequiredService<IEsDailyTypedLiveOutcomePublisher>(),p.GetRequiredService<TimeProvider>(),TimeSpan.FromMilliseconds(configuration.GetValue("AppSettings:EsDailySnapshot:EntryQueueMaximumAgeMs",1000))));
        services.TryAddSingleton<IEsDailyRealtimeSnapshotIngress>(p=>p.GetRequiredService<EsDailyTypedLiveSnapshotIngress>());
        services.TryAddSingleton<IEsDailySnapshotIngress>(p=>p.GetRequiredService<EsDailyTypedLiveSnapshotIngress>());
        services.AddHostedService(p=>p.GetRequiredService<EsDailyTypedLiveSnapshotIngress>());
        services.TryAddSingleton<IEsDailyLiveCompletionIngress>(provider => new EsDailyLiveSnapshotIngress(provider.GetRequiredService<IEsDailySnapshotIngress>(), provider.GetRequiredService<TimeProvider>(), configuration["AppSettings:EsDailySnapshot:Namespace"] ?? "IFM." + environmentName, configuration["AppSettings:EsDailySnapshot:EvaluationScopeId"] ?? "ES.Daily.StrategyWorkflow.v1",provider.GetService<EsDailyFactOnlyNativeMemory>()));
        services.TryAddSingleton<IEsDailyNativePriceObservationIngress>(provider=>new EsDailyLivePriceObservationIngress(provider.GetRequiredService<IEsDailyRealtimeSnapshotIngress>(),provider.GetRequiredService<TimeProvider>(),configuration["AppSettings:EsDailySnapshot:Namespace"]??"IFM."+environmentName,configuration["AppSettings:EsDailySnapshot:EvaluationScopeId"]??"ES.Daily.StrategyWorkflow.v1"));
        return services;
    }
    public static IServiceCollection AddEsDailySnapshotPreparation(this IServiceCollection services)
    {
        services.TryAddSingleton<EsDailySnapshotPreparationMemory>();
        services.TryAddSingleton<EsDailySnapshotFinancialMemory>();
        services.TryAddSingleton<EsDailySnapshotPreparationOwner>();
        services.TryAddSingleton<EsDailySnapshotFinancialOwner>();
        services.TryAddSingleton<EsDailyEmaProvenanceOwner>();
        services.AddHostedService(p=>p.GetRequiredService<EsDailyEmaProvenanceOwner>());
        services.AddHostedService(provider=>provider.GetRequiredService<EsDailySnapshotFinancialOwner>());
        services.AddHostedService(provider=>provider.GetRequiredService<EsDailySnapshotPreparationOwner>());
        return services;
    }
}
public sealed class EsDailyRetainedSnapshotSourceReader(EsDailySourceFactStore facts, EsDailyCanonicalLimits limits,EsDailyEmaProvenanceMemory? provenance=null,EsDailyFactOnlyNativeMemory? factOnly=null,EsDailySnapshotMarketMemory? marketSources=null) : IEsDailySnapshotSourceViewReader
{
    public EsDailySnapshotSourceView? Read(EsDailySnapshotCaptureTrigger trigger)
    {
        // Normal composition has a dedicated assignment-independent fact owner. Never fall back to a financial owner's head.
        if(factOnly is not null)return factOnly.Read(trigger,limits,provenance,marketSources);
        if (!Guid.TryParse(trigger.SourceEpoch, out var epoch) || trigger.SourceOrdinal is not { } ordinal || !facts.TryGet(epoch, ordinal, out var original) || original is null) return null;
        var view=EsDailyRetainedFactsSnapshotAdapter.TryCreate(original, trigger, limits);
        if(view is null||provenance is null||trigger.KnowledgeCutNs is not {} cut)return view;
        var targets=view.Targets.ToImmutableDictionary(p=>p.Key,p=>p.Value with{DcIndicators=provenance.Enrich(p.Value.DcIndicators,cut)});
        var available=targets.Values.Select(s=>long.TryParse(s.DcIndicators.Value?.AvailableNs.Value?.ExactText,System.Globalization.CultureInfo.InvariantCulture,out var value)?value:0).Append(view.AvailableNs).Max();
        return view with{AvailableNs=available,Targets=targets};
    }
}
public sealed class EsDailySnapshotWorkflowDispatcher(IServiceProvider services, ILogger<EsDailySnapshotWorkflowDispatcher> logger) : IEsDailySnapshotCommandDispatcher
{
    public async ValueTask DispatchAsync(EvaluateEsDailyStrategySnapshotCommand command, CancellationToken cancellationToken)
    {
        var consumer = services.GetService<IEsDailySnapshotCommandConsumer>();
        if (consumer is null)
        {
            logger.LogWarning("ES/Daily evaluation {EvaluationId}: snapshot captured; workflow consumer is not installed. No strategy decision or financial submission occurred.", command.Snapshot.Identity.EvaluationId);
            throw new NotSupportedException("ES_DAILY.SNAPSHOT_WORKFLOW_CONSUMER_NOT_INSTALLED");
        }
        await consumer.EvaluateAsync(command, cancellationToken).ConfigureAwait(false);
    }
}

