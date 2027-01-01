using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.MarketData.Contracts.Historical;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Entry;

namespace TomasAI.IFM.Application.Api.Server.Core.DependencyInjection;

/// <summary>Explicit isolated IN04 role, never a fallback for financial composition.
/// Supply the actual calendar and cold prepared sessions before admitting observations.
/// Registers no broker, financial owner, SQL/NATS client or legacy native intake.</summary>
public static class EsDailyNonfinancialLiveSourceRegistration
{
    public static IServiceCollection AddEsDailyNonfinancialLiveSource(
        this IServiceCollection services, IConfiguration configuration, string environmentName)
    {
        if (configuration.GetValue("AppSettings:EsDailySnapshot:FinancialExecutionEnabled", false) ||
            configuration.GetValue("AppSettings:IntrinsicTimeStrategyWorkflow:ExecuteDevelopmentOpenings", false))
            throw new InvalidOperationException("ES_DAILY.IN04.FINANCIAL_EXECUTION_MUST_BE_DISABLED");
        var environmentNamespace = configuration["AppSettings:EsDailySnapshot:Namespace"];
        var evaluationScopeId = configuration["AppSettings:EsDailySnapshot:EvaluationScopeId"];
        if (string.IsNullOrWhiteSpace(environmentNamespace) || string.IsNullOrWhiteSpace(evaluationScopeId))
            throw new InvalidOperationException("ES_DAILY.IN04.EXPLICIT_SOURCE_SCOPE_REQUIRED");

        EsDailyNonfinancialLiveCompositionGuard.RequireSourceOnly(services);
        // Checks the completed graph before starting the entry worker as well.
        services.AddSingleton<IHostedService>(_ => new EsDailyNonfinancialLiveCompositionGuard(services));
        services.AddEsDailySnapshotCapture(configuration, environmentName);
        services.TryAddSingleton<EsDailyLiveAuxiliaryMemory>();
        services.TryAddSingleton(p => new EsDailyFactOnlyNativeMemory(
            configuration.GetValue("AppSettings:EsDailySnapshot:RetainedSourceViews", 4096)));
        services.TryAddSingleton(p => new EsDailyFactOnlyNativeIntake(
            p.GetRequiredService<EsDailyFactOnlyNativeMemory>(), p.GetRequiredService<IMarketSessionCalendar>(),
            p.GetRequiredService<TimeProvider>(),
            configuration.GetValue("AppSettings:EsDailySnapshot:RetainedFactSessions", 8), typedRuntime: true));
        services.TryAddSingleton(p => new EsDailyNonfinancialLiveRuntimeProvider(
            p.GetRequiredService<EsDailyCanonicalLimits>(), environmentNamespace, evaluationScopeId));
        services.Replace(ServiceDescriptor.Singleton<IEsDailyTypedLiveRuntimeProvider>(
            p => p.GetRequiredService<EsDailyNonfinancialLiveRuntimeProvider>()));
        services.TryAddSingleton<EsDailyTypedLiveSourceReader>();
        services.Replace(ServiceDescriptor.Singleton<IEsDailySnapshotSourceViewReader>(
            p => p.GetRequiredService<EsDailyTypedLiveSourceReader>()));
        services.TryAddSingleton<EsDailyNonfinancialOrderedSourceConsumer>();
        services.Replace(ServiceDescriptor.Singleton<IEsDailyOrderedSourceConsumer>(
            p => p.GetRequiredService<EsDailyNonfinancialOrderedSourceConsumer>()));
        return services;
    }
}

/// <summary>Cold composition check; never resolves a financial service to inspect it.</summary>
public sealed class EsDailyNonfinancialLiveCompositionGuard(IServiceCollection services) : IHostedService
{
    static readonly Type[] FinancialOwners = [typeof(EsDailyNativeIntake), typeof(EsDailyPaperOwner),
        typeof(EsDailyExecutionStage), typeof(EsDailyNativeInputQueue), typeof(EsDailyTypedFinancialBinding),
        typeof(EsDailySnapshotFinancialOwner)];
    public static void RequireSourceOnly(IEnumerable<ServiceDescriptor> services)
    {
        foreach (var descriptor in services)
            if (FinancialOwners.Contains(descriptor.ServiceType) ||
                descriptor.ImplementationType is { } implementation && FinancialOwners.Contains(implementation))
                throw new InvalidOperationException("ES_DAILY.IN04.FINANCIAL_OWNER_REGISTERED");
    }
    public Task StartAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        RequireSourceOnly(services);
        return Task.CompletedTask;
    }
    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
